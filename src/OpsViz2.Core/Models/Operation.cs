using System.ComponentModel;

namespace OpsViz2.Core.Models;

/// <summary>
/// Одна операция перекачки из I-OMS (oms.Transfer) или из Excel-выгрузки.
/// Массы: ручной ввод (> 0) имеет приоритет над приборным; отрицательная
/// приборная масса = «нет данных» (как в VBA-выгрузке Excel).
/// </summary>
public sealed class Operation : INotifyPropertyChanged
{
    public string SourceName { get; init; } = "";
    public string ReceiverName { get; init; } = "";
    public DateTime Start { get; init; }
    public DateTime? End { get; init; }
    public string? SourceProduct { get; init; }
    public string? ReceiverProduct { get; init; }
    public double? SourceMass { get; init; }
    public double? ReceiverMass { get; init; }
    public double? ManualSourceMass { get; init; }
    public double? ManualReceiverMass { get; init; }
    public string? SourceTag { get; init; }
    public string? ReceiverTag { get; init; }
    public string? Uid { get; init; }
    public string? ShiftMasses { get; init; }

    /// <summary>Разница приёмник − источник, т.</summary>
    public double? Delta => SourceMass.HasValue && ReceiverMass.HasValue
        ? ReceiverMass.Value - SourceMass.Value
        : null;

    /// <summary>Расхождение измерения по операции, % от максимума.</summary>
    public double? DeltaPct
    {
        get
        {
            if (!SourceMass.HasValue || !ReceiverMass.HasValue) return null;
            var b = Math.Max(Math.Abs(SourceMass.Value), Math.Abs(ReceiverMass.Value));
            if (b <= 0) return null;
            return Math.Abs(ReceiverMass.Value - SourceMass.Value) / b * 100.0;
        }
    }

    /// <summary>Нет массы хотя бы с одной стороны — такую операцию разбирают отдельно.</summary>
    public bool NoData => !SourceMass.HasValue || !ReceiverMass.HasValue;

    /// <summary>Есть расхождение измерения (обе массы известны).</summary>
    public bool HasDeltaPct => DeltaPct.HasValue;

    /// <summary>Есть пометка пользователя.</summary>
    public bool HasManualMark => IsMarked;

    /// <summary>Масса для схемы: максимум из сторон (0, если данных нет).</summary>
    public double Mass => Math.Max(SourceMass ?? 0, ReceiverMass ?? 0);

    /// <summary>Отметка пользователя: индекс цвета из палитры, -1 — без отметки.</summary>
    public int Mark
    {
        get => _mark;
        set
        {
            if (_mark == value) return;
            _mark = value;
            Raise(nameof(Mark));
            Raise(nameof(IsMarked));
        }
    }
    private int _mark = -1;

    public bool IsMarked => _mark >= 0;

    /// <summary>Выставляется расчётом допуска: расхождение выше порога.</summary>
    public bool Diverged
    {
        get => _diverged;
        set
        {
            if (_diverged == value) return;
            _diverged = value;
            Raise(nameof(Diverged));
        }
    }
    private bool _diverged;

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    /// <summary>Заголовок для поиска: имена, продукты, теги, UID.</summary>
    public string SearchText =>
        $"{SourceName}\u0001{ReceiverName}\u0001{SourceProduct}\u0001{ReceiverProduct}\u0001{SourceTag}\u0001{ReceiverTag}\u0001{Uid}";
}
