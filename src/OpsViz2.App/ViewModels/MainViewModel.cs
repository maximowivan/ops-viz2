using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using OpsViz2.Core.Analytics;
using OpsViz2.Core.Config;
using OpsViz2.Core.Export;
using OpsViz2.Core.Graph;
using OpsViz2.Core.Import;
using OpsViz2.Core.Models;

namespace OpsViz2.ViewModels;

/// <summary>
/// Состояние главного окна: данные, период, фильтры, схема, выбранный объект/связь.
/// Тяжелые операции (файл, SQL) — в фоне; схема перестраивается с задержкой,
/// чтобы ввод времени не перестраивал ее на каждую клавишу.
/// </summary>
public partial class MainViewModel : ObservableObject
{
    public const string AllProducts = "Все продукты";

    private readonly AppSettings _settings;
    private readonly HashSet<string> _hidden;
    private readonly DispatcherTimer _rebuildTimer;
    private FlowGraph? _graph;
    private string _sourceLabel = "—";
    private FlowNode? _selectedNode;
    private FlowEdge? _selectedEdge;

    public MainViewModel()
    {
        _settings = AppSettings.Load();
        _hidden = new HashSet<string>(_settings.HiddenObjects, StringComparer.OrdinalIgnoreCase);
        _groupParallel = _settings.GroupParallel;
        _showLabels = _settings.ShowLabels;
        _chainHighlight = _settings.ChainHighlight;

        _rebuildTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _rebuildTimer.Tick += (_, _) =>
        {
            _rebuildTimer.Stop();
            Rebuild();
        };

        SetPeriod(OperationalDay.Current(DateTime.Now));
    }

    // ---------- данные ----------

    public ObservableCollection<Operation> Operations { get; } = new();
    public ObservableCollection<string> Products { get; } = new() { AllProducts };
    public ObservableCollection<Operation> IncomingOperations { get; } = new();
    public ObservableCollection<Operation> OutgoingOperations { get; } = new();
    public ObservableCollection<Operation> EdgeOperations { get; } = new();

    public FlowGraph? Graph => _graph;

    public event Action? GraphChanged;
    public event Action? SelectionChanged;
    public event Action? OptionsChanged;
    public event Action? MarksChanged;
    /// <summary>Ошибка подключения к базе с подробным текстом (показывается в окне).</summary>
    public event Action<string>? DatabaseError;

    [ObservableProperty] private string _statusText = "Готово. Загрузите операции из базы или из Excel-выгрузки.";
    [ObservableProperty] private string _periodText = "";
    [ObservableProperty] private string _sourceText = "источник: —";
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private int _searchCount;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private int _hiddenCount;
    partial void OnHiddenCountChanged(int value)
    {
        OnPropertyChanged(nameof(HasHidden));
        OnPropertyChanged(nameof(HiddenText));
    }

    /// <summary>Подпись кнопки возврата скрытых объектов.</summary>
    public string HiddenText => $"Показать скрытые ({HiddenCount})";
    [ObservableProperty] private int _markedCount;
    [ObservableProperty] private string _detailsTitle = "";
    [ObservableProperty] private string _detailsStats = "";
    [ObservableProperty] private bool _isNodeDetails;
    [ObservableProperty] private bool _isEdgeDetails;
    partial void OnIsNodeDetailsChanged(bool value) => OnPropertyChanged(nameof(NoSelection));
    partial void OnIsEdgeDetailsChanged(bool value) => OnPropertyChanged(nameof(NoSelection));

    public bool NoSelection => !IsNodeDetails && !IsEdgeDetails;
    [ObservableProperty] private int _markColorIndex;

    public bool HasData => Operations.Count > 0;
    public bool HasHidden => HiddenCount > 0;

    // ---------- фильтры / вид ----------

    private string _selectedProduct = AllProducts;
    public string SelectedProduct
    {
        get => _selectedProduct;
        set
        {
            if (SetProperty(ref _selectedProduct, value)) ScheduleRebuild();
        }
    }

    [ObservableProperty] private DateTime? _dateFrom;
    [ObservableProperty] private DateTime? _dateTo;
    [ObservableProperty] private string _timeFrom = "12:00";
    [ObservableProperty] private string _timeTo = "12:00";

    partial void OnDateFromChanged(DateTime? value) => ScheduleRebuild();
    partial void OnDateToChanged(DateTime? value) => ScheduleRebuild();
    partial void OnTimeFromChanged(string value) => ScheduleRebuild();
    partial void OnTimeToChanged(string value) => ScheduleRebuild();


    [ObservableProperty] private bool _groupParallel;
    partial void OnGroupParallelChanged(bool value)
    {
        _settings.GroupParallel = value;
        SaveSettings();
        Rebuild();
    }

    [ObservableProperty] private bool _showLabels = true;
    partial void OnShowLabelsChanged(bool value)
    {
        _settings.ShowLabels = value;
        SaveSettings();
        OptionsChanged?.Invoke();
    }

    [ObservableProperty] private bool _chainHighlight = true;
    partial void OnChainHighlightChanged(bool value)
    {
        _settings.ChainHighlight = value;
        SaveSettings();
        OptionsChanged?.Invoke();
    }

    public FlowNode? SelectedNode => _selectedNode;
    public FlowEdge? SelectedEdge => _selectedEdge;

    // ---------- период ----------

    public DateRange EffectiveRange()
    {
        if (DateFrom is { } from && DateTo is { } to)
            return new DateRange(from.Date + ParseTime(TimeFrom), to.Date + ParseTime(TimeTo));
        if (DateFrom is { } onlyFrom)
            return new DateRange(onlyFrom.Date + ParseTime(TimeFrom), onlyFrom.Date.AddDays(1) + ParseTime(TimeTo));
        if (DateTo is { } onlyTo)
            return new DateRange(onlyTo.Date.AddDays(-1) + ParseTime(TimeFrom), onlyTo.Date + ParseTime(TimeTo));
        return OperationalDay.Current(DateTime.Now);
    }

    public void SetPeriod(DateRange range)
    {
        // Через свойства (а не поля): каждый setter сам планирует перестройку,
        // а сама перестройка склеивается таймером в одну.
        DateFrom = range.From.Date;
        DateTo = range.To.Date;
        TimeFrom = range.From.ToString("HH:mm");
        TimeTo = range.To.ToString("HH:mm");
        ScheduleRebuild();
    }

    public void PreviousDay() => SetPeriod(OperationalDay.Shift(EffectiveRange(), -1));
    public void NextDay() => SetPeriod(OperationalDay.Shift(EffectiveRange(), 1));
    public void CurrentDay() => SetPeriod(OperationalDay.Current(DateTime.Now));

    private static TimeSpan ParseTime(string? text)
    {
        var value = (text ?? "").Trim().Replace('.', ':');
        if (value.Length == 0) return TimeSpan.Zero;
        if (value.Length <= 2 && int.TryParse(value, out var hour) && hour is >= 0 and <= 23)
            return TimeSpan.FromHours(hour);
        var parts = value.Split(':');
        if (parts.Length >= 2 &&
            int.TryParse(parts[0], out var h) && int.TryParse(parts[1], out var m) &&
            h is >= 0 and <= 23 && m is >= 0 and <= 59)
        {
            var seconds = 0;
            if (parts.Length >= 3) int.TryParse(parts[2], out seconds);
            return new TimeSpan(h, m, Math.Clamp(seconds, 0, 59));
        }
        return TimeSpan.Zero;
    }

    // ---------- загрузка ----------

    public async Task LoadFromDbAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        var range = EffectiveRange();
        StatusText = "Загрузка из базы: " + range;
        try
        {
            var connectionString = _settings.ResolveConnectionString();
            var operations = await Task.Run(() => SqlTransferLoader.Load(range, connectionString));
            if (operations.Count == 0)
            {
                StatusText = $"В базе нет операций за период {range}. На схеме остались прежние данные.";
                return;
            }
            ApplyLoaded(operations, "база " + range);
        }
        catch (DatabaseLoadException ex)
        {
            LogDatabaseError(ex.Message);
            StatusText = "Не удалось подключиться к базе — подробности в окне ошибки.";
            DatabaseError?.Invoke(ex.Message);
        }
        catch (Exception ex)
        {
            LogDatabaseError(ex.ToString());
            StatusText = "Ошибка загрузки из базы: " + ex.Message;
            DatabaseError?.Invoke("Ошибка загрузки из базы:" + Environment.NewLine + ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task LoadFileAsync(string path)
    {
        if (IsBusy) return;
        IsBusy = true;
        StatusText = "Чтение файла " + Path.GetFileName(path) + "…";
        try
        {
            var operations = await Task.Run(() => LoadOperationsFromFile(path));
            if (operations.Count == 0)
            {
                StatusText = "В файле нет операций: " + Path.GetFileName(path);
                return;
            }
            _settings.LastFilePath = path;
            SaveSettings();
            ApplyLoaded(operations, "файл " + Path.GetFileName(path), adoptPeriod: true);
        }
        catch (Exception ex)
        {
            StatusText = "Ошибка чтения файла: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static List<Operation> LoadOperationsFromFile(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".csv" or ".txt"
            ? OperationsCsv.Read(path)
            : ExcelOperationsReader.Read(path);

    public async Task TryAutoLoadLastFileAsync()
    {
        var last = _settings.LastFilePath;
        if (string.IsNullOrWhiteSpace(last) || !File.Exists(last)) return;
        await LoadFileAsync(last);
    }

    private void ApplyLoaded(List<Operation> operations, string sourceLabel, bool adoptPeriod = false)
    {
        _sourceLabel = sourceLabel;
        Operations.Clear();
        foreach (var operation in operations.OrderBy(o => o.Start))
            Operations.Add(operation);

        Products.Clear();
        Products.Add(AllProducts);
        foreach (var product in Operations
                     .SelectMany(o => new[] { o.SourceProduct, o.ReceiverProduct })
                     .Where(p => !string.IsNullOrWhiteSpace(p))
                     .Select(p => p!)
                     .Distinct(StringComparer.OrdinalIgnoreCase)
                     .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            Products.Add(product);

        _selectedProduct = AllProducts;
        OnPropertyChanged(nameof(SelectedProduct));
        OnPropertyChanged(nameof(HasData));

        var starts = Operations.Select(o => o.Start).Where(d => d > DateTime.MinValue).ToList();
        if (starts.Count > 0)
        {
            var min = starts.Min();
            var max = Operations.Where(o => o.End.HasValue).Select(o => o.End!.Value).DefaultIfEmpty(starts.Max()).Max();
            PeriodText = min.ToString("dd.MM.yy HH:mm") + " — " + max.ToString("dd.MM.yy HH:mm");

            // Данные из файла могли быть за любые сутки: сразу ставим период
            // по данным (целые сутки, чтобы не потерять операции на границе),
            // иначе фильтр текущих суток спрячет всю схему.
            if (adoptPeriod)
                SetPeriod(new DateRange(min.Date, max.Date.AddDays(1)));
        }
        else
        {
            PeriodText = "";
        }

        Rebuild();
    }

    // ---------- схема ----------

    public void ScheduleRebuild()
    {
        _rebuildTimer.Stop();
        _rebuildTimer.Start();
    }

    public void Rebuild()
    {
        var usePeriod = DateFrom.HasValue || DateTo.HasValue;
        var range = EffectiveRange();
        try
        {
            _graph = FlowGraph.Build(Operations, new GraphOptions
            {
                GroupParallel = GroupParallel,
                ProductFilter = SelectedProduct == AllProducts ? null : SelectedProduct,
                Hidden = _hidden,
                DateFrom = usePeriod ? range.From : null,
                DateTo = usePeriod ? range.To : null
            });
        }
        catch (Exception ex)
        {
            StatusText = "Ошибка построения схемы: " + ex.Message;
            return;
        }

        _selectedNode = null;
        _selectedEdge = null;
        IncomingOperations.Clear();
        OutgoingOperations.Clear();
        EdgeOperations.Clear();
        IsNodeDetails = false;
        IsEdgeDetails = false;
        HiddenCount = _hidden.Count;
        UpdateStatus();
        GraphChanged?.Invoke();
        SelectionChanged?.Invoke();
    }

    private void UpdateStatus()
    {
        var hiddenText = _hidden.Count > 0 ? $"   Скрыто: {_hidden.Count}" : "";
        StatusText = $"{_sourceLabel}   Операций: {Operations.Count}   Объектов: {_graph?.Nodes.Count ?? 0}   " +
                     $"Связей: {_graph?.Edges.Count ?? 0}{hiddenText}";
    }

    // ---------- выбор / детали ----------

    public void SelectNode(FlowNode? node)
    {
        if (node is null) return;
        _selectedNode = node;
        _selectedEdge = null;
        FillNodeDetails(node);
        SelectionChanged?.Invoke();
    }

    public void SelectEdge(FlowEdge? edge)
    {
        if (edge is null) return;
        _selectedEdge = edge;
        _selectedNode = null;
        FillEdgeDetails(edge);
        SelectionChanged?.Invoke();
    }

    public void PreviewEdge(FlowEdge? edge)
    {
        if (edge is null) return;
        _selectedEdge = edge;
        _selectedNode = null;
        SelectionChanged?.Invoke();
    }

    public void ClearSelection()
    {
        if (_selectedNode is null && _selectedEdge is null) return;
        _selectedNode = null;
        _selectedEdge = null;
        IsNodeDetails = false;
        IsEdgeDetails = false;
        SelectionChanged?.Invoke();
    }

    private void RefreshDetails()
    {
        if (_selectedNode is not null) FillNodeDetails(_selectedNode);
        else if (_selectedEdge is not null) FillEdgeDetails(_selectedEdge);
    }

    private void FillNodeDetails(FlowNode node)
    {
        IsNodeDetails = true;
        IsEdgeDetails = false;
        DetailsTitle = node.Name;
        DetailsStats = $"Приход: {Fmt.Mass(node.InMass)} ({node.In.Count} связ.)    Расход: {Fmt.Mass(node.OutMass)} ({node.Out.Count} связ.)";
        if (_hidden.Count > 0) DetailsStats += $"\nВид сужен: скрыто объектов {_hidden.Count}";

        IncomingOperations.Clear();
        foreach (var op in node.In.SelectMany(e => e.Ops).OrderBy(o => o.Start)) IncomingOperations.Add(op);
        OutgoingOperations.Clear();
        foreach (var op in node.Out.SelectMany(e => e.Ops).OrderBy(o => o.Start)) OutgoingOperations.Add(op);
    }

    private void FillEdgeDetails(FlowEdge edge)
    {
        IsNodeDetails = false;
        IsEdgeDetails = true;
        DetailsTitle = edge.Src.Name + "  →  " + edge.Dst.Name;
        var products = string.Join(", ", edge.Products.OrderByDescending(p => p.Value).Select(p => p.Key + " " + Fmt.Mass(p.Value)));
        DetailsStats = $"Масса: {Fmt.Mass(edge.Mass)}    Операций: {edge.Count}\n{products}";
        EdgeOperations.Clear();
        foreach (var op in edge.Ops.OrderBy(o => o.Start)) EdgeOperations.Add(op);
    }

    // ---------- скрытие объектов ----------

    public void HideNode(FlowNode? node)
    {
        if (node is null) return;
        _hidden.Add(node.Name);
        PersistHidden();
        Rebuild();
    }

    public void HideAllNodes()
    {
        if (_graph is null) return;
        foreach (var node in _graph.Nodes) _hidden.Add(node.Name);
        PersistHidden();
        Rebuild();
    }

    public void ShowAllHidden()
    {
        if (_hidden.Count == 0) return;
        _hidden.Clear();
        PersistHidden();
        Rebuild();
    }

    public void ShowOnlyNode(FlowNode? node, bool withChain)
    {
        if (node is null) return;
        var full = FlowGraph.Build(Operations, new GraphOptions
        {
            GroupParallel = GroupParallel,
            ProductFilter = SelectedProduct == AllProducts ? null : SelectedProduct,
            DateFrom = DateFrom.HasValue ? EffectiveRange().From : null,
            DateTo = DateTo.HasValue ? EffectiveRange().To : null
        });
        var start = full.Nodes.FirstOrDefault(n => string.Equals(n.Name, node.Name, StringComparison.OrdinalIgnoreCase));
        if (start is null) return;

        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { start.Name };
        var edges = withChain
            ? full.ChainEdges(start, true, true)
            : new HashSet<FlowEdge>(start.In.Concat(start.Out));
        foreach (var edge in edges)
        {
            keep.Add(edge.Src.Name);
            keep.Add(edge.Dst.Name);
        }

        _hidden.Clear();
        foreach (var n in full.Nodes)
            if (!keep.Contains(n.Name)) _hidden.Add(n.Name);
        PersistHidden();
        Rebuild();
    }

    public void FocusNode(FlowNode? node)
    {
        if (node is null) return;
        var full = FlowGraph.Build(Operations, new GraphOptions
        {
            GroupParallel = GroupParallel,
            ProductFilter = SelectedProduct == AllProducts ? null : SelectedProduct,
            DateFrom = DateFrom.HasValue ? EffectiveRange().From : null,
            DateTo = DateTo.HasValue ? EffectiveRange().To : null
        });
        var start = full.Nodes.FirstOrDefault(n => string.Equals(n.Name, node.Name, StringComparison.OrdinalIgnoreCase));
        if (start is null) return;

        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { start.Name };
        foreach (var edge in start.In) keep.Add(edge.Src.Name);
        foreach (var edge in start.Out) keep.Add(edge.Dst.Name);

        _hidden.Clear();
        foreach (var n in full.Nodes)
            if (!keep.Contains(n.Name)) _hidden.Add(n.Name);
        PersistHidden();
        Rebuild();
    }

    private void PersistHidden()
    {
        _settings.HiddenObjects = _hidden.ToList();
        SaveSettings();
    }

    // ---------- отметки / выгрузки ----------

    public List<Operation> MarkedOperations() => Operations.Where(o => o.IsMarked).ToList();

    public void ApplyMark(IEnumerable<Operation> operations, int colorIndex)
    {
        foreach (var operation in operations) operation.Mark = colorIndex;
        MarkedCount = Operations.Count(o => o.IsMarked);
        MarksChanged?.Invoke();
    }

    public void ClearMarks()
    {
        foreach (var operation in Operations) operation.Mark = -1;
        MarkedCount = 0;
        MarksChanged?.Invoke();
    }

    public List<TagSample> CollectTagSamples()
    {
        var marked = MarkedOperations();
        if (marked.Count == 0) return new List<TagSample>();
        return TagCollector.Collect(marked, Operations, DateTime.Now);
    }

    public async Task<List<AuditEntry>> LoadAuditAsync()
    {
        var uids = MarkedOperations().Select(o => o.Uid).Where(u => !string.IsNullOrWhiteSpace(u)).Select(u => u!).ToList();
        if (uids.Count == 0) return new List<AuditEntry>();
        var connectionString = _settings.ResolveConnectionString();
        return await Task.Run(() => AuditLoader.Load(uids, connectionString));
    }

    public AppSettings Settings => _settings;

    /// <summary>Итоговая строка подключения (с учётом sql.txt и значений по умолчанию).</summary>
    public string EffectiveConnectionString => _settings.ResolveConnectionString();

    public string SettingsDirectory => AppSettings.DataDirectory;

    /// <summary>Сервер PI (значения тегов/тренд).</summary>
    public string PiServer => _settings.PiServer;

    /// <summary>Сохранить строку подключения (пустая — вернуть значение по умолчанию).</summary>
    public void SaveConnectionString(string? connectionString)
    {
        _settings.ConnectionString = string.IsNullOrWhiteSpace(connectionString)
            ? null
            : connectionString.Trim();
        _settings.Save();
    }

    /// <summary>Проверка подключения обоими провайдерами; возвращает текст отчёта.</summary>
    public async Task<string> TestConnectionsAsync(string connectionString)
    {
        var normalized = SqlTransferLoader.NormalizeConnectionString(connectionString);
        return await Task.Run(() =>
        {
            var report = new System.Text.StringBuilder();
            report.AppendLine("Строка: " + normalized);

            try
            {
                SqlTransferLoader.TestConnection(normalized);
                var version = SqlTransferLoader.QueryServerVersion(normalized);
                report.AppendLine("SqlClient: OK — " + version.Replace(Environment.NewLine, " ").Trim());
            }
            catch (Exception ex)
            {
                report.AppendLine("SqlClient: ОШИБКА — " + ex.GetBaseException().Message);
            }

            try
            {
                OleDbTransferLoader.TestConnection(normalized);
                var version = OleDbTransferLoader.QueryServerVersion(normalized);
                report.AppendLine("OLE DB (SQLOLEDB): OK — " + version.Replace(Environment.NewLine, " ").Trim());
            }
            catch (Exception ex)
            {
                report.AppendLine("OLE DB (SQLOLEDB): ОШИБКА — " + ex.GetBaseException().Message);
            }

            return report.ToString();
        });
    }

    /// <summary>Журнал ошибок подключения — чтобы можно было прислать текст.</summary>
    private static void LogDatabaseError(string text)
    {
        try
        {
            var path = Path.Combine(AppSettings.DataDirectory, "db-errors.log");
            var separator = new string('-', 60);
            File.AppendAllText(path,
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}{Environment.NewLine}{text}{Environment.NewLine}{separator}{Environment.NewLine}",
                new System.Text.UTF8Encoding(false));
        }
        catch
        {
            // журнал не критичен
        }
    }

    public void SaveSettings() => _settings.Save();

    public void NotifyMarksChanged()
    {
        MarkedCount = Operations.Count(o => o.IsMarked);
        MarksChanged?.Invoke();
    }
}
