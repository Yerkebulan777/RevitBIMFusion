using AutoDimensionModule.Core;
using System.ComponentModel;

namespace AutoDimensionModule.Ui;

/// <summary>Строка шага в списке окна настроек.</summary>
public sealed class StepRow : INotifyPropertyChanged
{
    private bool _enabled = true;
    private DimensionVisibility _visibility;
    private bool _hasModified;

    internal StepRow(DimStep step, string section)
    {
        Step = step;
        Section = section;
        _visibility = new DimensionVisibility(step);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    internal DimStep Step { get; }

    public string Section { get; }

    public string Order => DimensionSettingsCatalog.Number(Step);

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
        DimStep.Analysis => "Показывать рассчитанную занятую зону текста по адаптированному эталону и итоговым позициям солвера, а также прогноз текста склейки 11",
        _ => "Показывать слой после прогона",
    };

    public string Description => DimensionSettingsCatalog.Description(Step);

    public bool IsMovable => DimensionSettingsCatalog.IsMovable(Step);

    // Отбор, итоговые линии и анализ выключаются без перестановки; этапы комнаты выполняются всегда.
    public bool CanToggle => (IsMovable || Step is DimStep.DupRef or DimStep.Lines or DimStep.Analysis) && !DimensionSettingsCatalog.IsRoomStep(Step);

    public bool CanShow => _visibility.CanShow;

    public bool DebugEnabled
    {
        get => _visibility.DebugEnabled;
        set
        {
            _visibility = _visibility.WithDebug(value && Enabled);
            if (!CanShow)
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Shown)));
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
            if (!value && DebugEnabled)
            {
                DebugEnabled = false;
            }
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Enabled)));
        }
    }

    public bool Shown
    {
        get => _visibility.Shown;
        set
        {
            _visibility = _visibility.WithShown(value);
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

    internal static void RestoreDefaultOrder(IList<StepRow> rows)
    {
        DimensionAlgorithmSettings defaults = DimensionAlgorithmSettings.CreateDefault();
        var movable = rows.Where(static row => row.IsMovable).ToDictionary(static row => row.Step);
        int next = 0;
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].IsMovable)
            {
                StepRow row = movable[defaults.Steps[next++].Step];
                row.Enabled = true;
                rows[i] = row;
            }
            else if (rows[i].CanToggle)
            {
                rows[i].Enabled = defaults.IsEnabled(rows[i].Step);
            }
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
        SliderValues = CreateSliderValues();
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

    public string Hint => Info.Summary;

    // WHY: публичный источник WPF-привязки к внутреннему каталогу.
    public string DetailedHint => Info.Hint;

    public string DefaultText => ThresholdInfo.Format(Default);

    public IReadOnlyList<double> SliderValues { get; }

    public string SliderTip
    {
        get
        {
            IEnumerable<string> positions = SliderValues.Select(ThresholdInfo.Format);
            string scale = string.Join(" · ", positions);
            string tip = scale + " " + Unit + "\nПо умолчанию: " + DefaultText;
            return tip;
        }
    }

    public double SliderPosition
    {
        get
        {
            int nearest = 2;
            double differenceFromDefault = Value - Default;
            double nearestDistance = Math.Abs(differenceFromDefault);
            for (int i = 0; i < SliderValues.Count; i++)
            {
                double difference = Value - SliderValues[i];
                double distance = Math.Abs(difference);
                if (distance < nearestDistance)
                {
                    nearest = i;
                    nearestDistance = distance;
                }
            }

            return nearest;
        }
        set
        {
            int index = (int)Math.Round(value);
            index = Math.Min(4, index);
            index = Math.Max(0, index);
            double selected = SliderValues[index];
            if (!IsValid || Value != selected)
            {
                Text = ThresholdInfo.Format(selected);
            }
        }
    }

    public string StepsText => "Шаги: " + string.Join(" · ", Info.Steps.Select(static step => DimensionSettingsCatalog.Number(step) + " " + DimensionSettingsCatalog.Title(step)));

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
            Raise(nameof(SliderPosition));
        }
    }

    public void Reset() => Text = DefaultText;

    private double[] CreateSliderValues()
    {
        double lowerDistance = Default - Info.Min;
        double upperDistance = Info.Max - Default;
        double boundaryDistance = Math.Min(lowerDistance, upperDistance);
        double scaleDistance = Math.Min(Default, boundaryDistance);
        // Края шкалы оставляют не меньше трети расстояния от стандарта до допустимых границ.
        double limit = scaleDistance / 3;
        double rounding = SliderRounding(limit);
        double intervals = limit / rounding;
        double wholeIntervals = Math.Floor(intervals);
        double step = wholeIntervals * rounding;
        double minimum = Default - 2 * step;
        double lower = Default - step;
        double upper = Default + step;
        double maximum = Default + 2 * step;
        double[] values = [minimum, lower, Default, upper, maximum];
        return values;
    }

    private static double SliderRounding(double limit)
    {
        double logarithm = Math.Log10(limit);
        double exponent = Math.Floor(logarithm);
        double fraction = Math.Pow(10, exponent);
        double rounding = limit switch
        {
            >= 1000 => 1000,
            >= 500 => 500,
            >= 100 => 100,
            >= 10 => 10,
            >= 5 => 5,
            >= 1 => 1,
            >= 0.5 => 0.5,
            >= 0.1 => 0.1,
            _ => fraction,
        };
        return rounding;
    }

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
