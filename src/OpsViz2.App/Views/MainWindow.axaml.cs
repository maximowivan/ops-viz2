using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using OpsViz2.Services;
using OpsViz2.ViewModels;

namespace OpsViz2.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm = new();
    private AllOperationsWindow? _allOpsWindow;
    private TagsWindow? _tagsWindow;
    private HelpWindow? _helpWindow;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;

        var version = typeof(MainWindow).Assembly.GetName().Version?.ToString() ?? "?";
        Title = $"OpsViz 2 v{version} — схема потоков операций";
        _vm.DatabaseError += text => ShowError("Ошибка подключения к базе", text);

        _vm.GraphChanged += OnGraphChanged;
        _vm.SelectionChanged += () => Schema.SetSelection(_vm.SelectedNode, _vm.SelectedEdge);
        _vm.OptionsChanged += () => Schema.SetOptions(_vm.ShowLabels, _vm.ChainHighlight);

        Schema.NodeSelected += node => _vm.SelectNode(node);
        Schema.EdgeSelected += edge => _vm.SelectEdge(edge);
        Schema.SelectionCleared += () => _vm.ClearSelection();
        Schema.HideRequested += node => _vm.HideNode(node);
        Schema.ShowAllRequested += () => _vm.ShowAllHidden();
        Schema.OnlyRequested += (node, chain) => _vm.ShowOnlyNode(node, chain);
        Schema.FocusRequested += node =>
        {
            _vm.FocusNode(node);
            Dispatcher.UIThread.Post(() => Schema.Fit(), DispatcherPriority.Background);
        };

        Schema.SetOptions(_vm.ShowLabels, _vm.ChainHighlight);

        SearchBox.TextChanged += (_, _) =>
        {
            _vm.SearchText = SearchBox.Text ?? "";
            _vm.SearchCount = Schema.HighlightSearch(_vm.SearchText);
        };
        SearchBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Schema.SelectFirstMatch(); e.Handled = true; }
            else if (e.Key == Key.F3) { Schema.SelectNextMatch(); e.Handled = true; }
        };

        KeyDown += async (_, e) =>
        {
            if (e.Key == Key.F5 && !e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                e.Handled = true;
                await _vm.LoadFromDbAsync();
            }
            else if (e.Key == Key.O && e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                e.Handled = true;
                await OpenFileAsync();
            }
            else if (e.Key == Key.Escape)
            {
                _vm.ClearSelection();
            }
        };

        Opened += async (_, _) =>
        {
            await _vm.TryAutoLoadLastFileAsync();
            Dispatcher.UIThread.Post(() => Schema.Fit(), DispatcherPriority.Background);
        };
    }

    private void OnGraphChanged()
    {
        Schema.SetGraph(_vm.Graph);
        Dispatcher.UIThread.Post(() => Schema.Fit(), DispatcherPriority.Background);
        _allOpsWindow?.Refresh();
    }

    private async Task OpenFileAsync()
    {
        var path = await Dialogs.PickOperationsFileAsync(TopLevel.GetTopLevel(this));
        if (path is not null) await _vm.LoadFileAsync(path);
    }

    // ---------- обработчики кнопок ----------

    private async void LoadFromDb_Click(object? sender, RoutedEventArgs e) => await _vm.LoadFromDbAsync();

    private async void OpenFile_Click(object? sender, RoutedEventArgs e) => await OpenFileAsync();

    private void PrevDay_Click(object? sender, RoutedEventArgs e) => _vm.PreviousDay();

    private void NextDay_Click(object? sender, RoutedEventArgs e) => _vm.NextDay();

    private void CurrentDay_Click(object? sender, RoutedEventArgs e) => _vm.CurrentDay();

    private void Fit_Click(object? sender, RoutedEventArgs e) => Schema.Fit();

    private void ShowHidden_Click(object? sender, RoutedEventArgs e) => _vm.ShowAllHidden();

    private void Reset_Click(object? sender, RoutedEventArgs e)
    {
        SearchBox.Text = "";
        _vm.SelectedProduct = MainViewModel.AllProducts;
        _vm.SetPeriod(Core.Models.OperationalDay.Current(DateTime.Now));
    }

    private void AllOps_Click(object? sender, RoutedEventArgs e)
    {
        if (_allOpsWindow is null)
        {
            _allOpsWindow = new AllOperationsWindow(_vm, this);
            _allOpsWindow.Closed += (_, _) => _allOpsWindow = null;
        }
        _allOpsWindow.Show();
        _allOpsWindow.Activate();
    }

    public void ShowTagsWindow()
    {
        if (_vm.MarkedOperations().Count == 0)
        {
            _vm.StatusText = "Нет отмеченных операций: отметьте их в окне «Все операции».";
            return;
        }

        _tagsWindow?.Close();
        _tagsWindow = new TagsWindow(_vm.CollectTagSamples(), _vm.MarkedOperations(), _vm.PiServer);
        _tagsWindow.Closed += (_, _) => _tagsWindow = null;
        _tagsWindow.Show();
        _tagsWindow.Activate();
    }

    /// <summary>Свой тренд по тегам отмеченных операций.</summary>
    public void ShowTrendWindow()
    {
        if (_vm.MarkedOperations().Count == 0)
        {
            _vm.StatusText = "Нет отмеченных операций: отметьте их в окне «Все операции».";
            return;
        }
        var range = _vm.EffectiveRange();
        var tags = _vm.MarkedOperations()
            .SelectMany(o => new[] { o.SourceTag, o.ReceiverTag })
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var window = new TrendWindow(tags, range.From, range.To, _vm.PiServer);
        window.Show();
        window.Activate();
    }

    // ---------- мнемосхемы парков и шаблон тренда (ProcessBook PDI) ----------

    private void Parks_Click(object? sender, RoutedEventArgs e)
    {
        var flyout = new MenuFlyout();
        foreach (var park in Core.Pi.Parks.All)
        {
            var item = new MenuItem { Header = park.Name };
            var path = park.PdiPath;
            item.Click += (_, _) => OpenPdi(path);
            flyout.Items.Add(item);
        }
        var trend = new MenuItem { Header = "Универсальный тренд (ProcessBook)" };
        trend.Click += (_, _) => OpenPdi(Core.Pi.Parks.TrendTemplatePdi);
        flyout.Items.Add(trend);

        if (sender is Button button) flyout.ShowAt(button);
    }

    private void OpenPdi(string path)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
            _vm.StatusText = "Открываю: " + path;
        }
        catch (Exception ex)
        {
            ShowError("Не удалось открыть PDI", path + Environment.NewLine + Environment.NewLine + ex);
        }
    }

    public async Task ShowAuditWindowAsync()
    {
        if (_vm.MarkedOperations().Count == 0)
        {
            _vm.StatusText = "Нет отмеченных операций: отметьте их в окне «Все операции».";
            return;
        }

        var window = new AuditWindow();
        window.Show();
        window.SetLoading();
        try
        {
            var entries = await _vm.LoadAuditAsync();
            window.SetEntries(entries);
        }
        catch (Exception ex)
        {
            window.SetError(ex.Message);
        }
    }

    private void Help_Click(object? sender, RoutedEventArgs e)
    {
        if (_helpWindow is null)
        {
            _helpWindow = new HelpWindow();
            _helpWindow.Closed += (_, _) => _helpWindow = null;
        }
        _helpWindow.Show();
        _helpWindow.Activate();
    }

    // ---------- диагностика и подключение ----------

    private void DbSettings_Click(object? sender, RoutedEventArgs e)
    {
        var window = new DbSettingsWindow(_vm);
        window.Show();
        window.Activate();
    }

    private async void Diagnostics_Click(object? sender, RoutedEventArgs e)
    {
        var path = Path.Combine(Core.Config.AppSettings.DataDirectory, "diagnose.txt");
        await Task.Run(() => Diagnostics.Run(path));
        var text = File.Exists(path) ? File.ReadAllText(path) : "Отчёт не создан.";
        ShowError("Диагностика сохранена: " + path, text);
    }

    private void Logs_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start("explorer.exe", Core.Config.AppSettings.DataDirectory);
        }
        catch
        {
            // не критично
        }
    }

    private void ShowError(string title, string details)
    {
        var dialog = new ErrorDialog();
        dialog.SetContent(title, details);
        dialog.Show();
        dialog.Activate();
    }
}
