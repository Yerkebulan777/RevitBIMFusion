using AutoDimensionModule.Core;
using System.ComponentModel;

namespace AutoDimensionModule.Ui;

/// <summary>Строка шага в списке окна настроек.</summary>
public sealed class StepRow : INotifyPropertyChanged
{
    private bool _enabled = true;
    private bool _shown;
    private bool _debugEnabled;
    private bool _hasModified;

    internal StepRow(DimStep step, string section)
    {
        Step = step;
        Section = section;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    internal DimStep Step { get; }

    public string Section { get; }

    // Номер слоя «NN DIM …». При перестановке строки не меняется.
    public string Order => ((int)Step).ToString("00");

    public string Name => DimensionSettingsCatalog.Title(Step);

    public string DebugTip => Step switch
    {
        _ when DimensionSettingsCatalog.IsJournalOnly(Step) => "Режим отладки этапа: писать подробный лог. Диагностические линии не рисуются",
        DimStep.DupRef => "Режим отладки этапа: рисовать линии, у которых все размерные грани повторяются у других линий, включая удаляемые, и писать причины удаления. Отбор работает и без отладки",
        _ => "Режим отладки этапа: рисовать диагностические линии и писать подробный лог независимо от видимости",
    };

    public string ShownTip => Step switch
    {
        _ when DimensionSettingsCatalog.IsJournalOnly(Step) => "Недоступно: этап пишет только журнал, диагностические линии не рисуются",
        DimStep.DupRef => "Показывать линии, у которых все размерные грани повторяются у других линий, включая удалённые",
        DimStep.Dimensions => "Показывать изменённые линии отбора общих граней после прогона",
        DimStep.Text => "Показывать зелёный контур выбранного эталона там, куда установлен текст",
        DimStep.Analysis => "Показывать рассчитанную занятую зону текста по адаптированному эталону и итоговым позициям солвера",
        _ => "Показывать слой после прогона",
    };

    public string Description => DimensionSettingsCatalog.Description(Step);

    public bool IsMovable => DimensionSettingsCatalog.IsMovable(Step);

    // Анализ не переставляется, но выключается. Этапы комнаты выполняются всегда: флажок заблокирован включённым.
    public bool CanToggle => (IsMovable || Step == DimStep.Analysis) && !DimensionSettingsCatalog.IsRoomStep(Step);

    public bool CanShow => DimensionAlgorithmSettings.CanShowLayer(Step, DebugEnabled);

    public bool DebugEnabled
    {
        get => _debugEnabled;
        set
        {
            _debugEnabled = value;
            if (!CanShow)
            {
                Shown = false;
            }

            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DebugEnabled)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanShow)));
        }
    }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (!CanToggle)
            {
                return;
            }

            _enabled = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Enabled)));
        }
    }

    public bool Shown
    {
        get => _shown;
        set
        {
            _shown = value && CanShow;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Shown)));
        }
    }

    public bool HasModified
    {
        get => _hasModified;
        set
        {
            _hasModified = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasModified)));
        }
    }
}

/// <summary>Строка параметра: текст поля, проверка диапазона, отличие от умолчания.</summary>
public sealed class ThresholdRow : INotifyPropertyChanged
{
    private string _text;

    internal ThresholdRow(ThresholdInfo info, double value)
    {
        Info = info;
        Default = DimensionAlgorithmSettings.DefaultOf(info.Name);
        _text = ThresholdInfo.Format(value);
        Value = value;
        IsValid = true;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    internal ThresholdInfo Info { get; }

    internal double Default { get; }

    internal double Value { get; private set; }

    public string Label => Info.Label;

    public string Unit => Info.Unit;

    public string Hint => Info.Hint;

    public string DefaultText => ThresholdInfo.Format(Default);

    public string StepsText => "Шаги: " + string.Join(" · ", Info.Steps.Select(static step => ((int)step).ToString("00") + " " + DimensionSettingsCatalog.Title(step)));

    public string RangeText
    {
        get
        {
            string kind = Info.Integer ? "целое, " : string.Empty;
            string range = double.IsPositiveInfinity(Info.Max)
                ? "≥ " + ThresholdInfo.Format(Info.Min)
                : ThresholdInfo.Format(Info.Min) + " … " + ThresholdInfo.Format(Info.Max);
            return "Допустимо: " + kind + range + " " + Info.Unit;
        }
    }

    public bool IsValid { get; private set; }

    public bool IsModified => !IsValid || Value != Default;

    public string Text
    {
        get => _text;
        set
        {
            _text = value;
            IsValid = Info.TryParse(value, out double parsed);
            if (IsValid)
            {
                Value = parsed;
            }

            Raise(nameof(Text));
            Raise(nameof(IsValid));
            Raise(nameof(IsModified));
        }
    }

    public void Reset() => Text = DefaultText;

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
