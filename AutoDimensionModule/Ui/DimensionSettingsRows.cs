using AutoDimensionModule.Core;
using System.ComponentModel;

namespace AutoDimensionModule.Ui;

public sealed class StepRow : INotifyPropertyChanged
{
    private DimensionVisibility _visibility;
    private bool _hasModified;
    private bool _executionEnabled = true;

    internal StepRow(DimStep step, string section)
    {
        Step = step;
        Section = section;
        _visibility = new DimensionVisibility(step);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    internal DimStep Step { get; }

    public string Section { get; }

    public string Order => DimensionSettingsCatalog.GetStageNumber(Step);

    public string Name => DimensionSettingsCatalog.GetStage(Step).Title;

    public string DebugTip => Step switch
    {
        _ when DimensionSettingsCatalog.GetStage(Step).JournalOnly => "Режим отладки этапа: вести подробный журнал. Диагностические линии не рисуются",
        DimStep.SmallRoom => "Записывать подобранные пары, перенос привязок и причины удаления повторяющихся линий. Снимок показывает результат отбора.",
        _ => "Режим отладки этапа: рисовать диагностические линии и вести подробный журнал независимо от видимости",
    };

    public string ShownTip => Step switch
    {
        _ when DimensionSettingsCatalog.GetStage(Step).JournalOnly => "Недоступно: этап пишет только журнал, диагностические линии не рисуются",
        DimStep.SmallRoom => "Показывать оставшиеся линии после подбора пар, переноса привязок и удаления повторяющихся линий",
        DimStep.Dimensions => "Показывать оставшиеся линии после отбора граней и склейки",
        DimStep.Planning => "Показывать изменённые линии после подбора положения для текста",
        DimStep.Creation => "Показывать голубые рамки текста в фактических позициях после применения раскладки",
        _ => "Показывать слой после прогона",
    };

    public string Description => DimensionSettingsCatalog.GetStage(Step).Description;

    public bool CanToggleExecution => DimensionSettingsCatalog.GetStage(Step).Optional;

    public string ExecutionTip => Step == DimStep.SmallRoom
        ? "Удалять повторяющиеся линии по общим граням. Подбор пар, соединение концов и перенос привязок входят в группу «Помещения»."
        : CanToggleExecution ? "Выполнять этап" : "Выполнение управляется группой этапов";

    public bool CanShow => _visibility.CanShow;

    public bool ExecutionEnabled
    {
        get => _executionEnabled;
        set
        {
            _executionEnabled = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ExecutionEnabled)));
        }
    }

    public bool DebugEnabled
    {
        get => _visibility.DebugEnabled;
        set
        {
            _visibility = _visibility.WithDebug(value);
            if (!CanShow)
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Shown)));
            }

            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DebugEnabled)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanShow)));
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

}

public sealed class ThresholdRow : INotifyPropertyChanged
{
    private string _text;

    internal ThresholdRow(ThresholdInfo info, double value)
    {
        Info = info;
        Default = DimensionAlgorithmSettings.GetDefaultValue(info.Name);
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
            int nearest = Default <= Info.Min ? 0 : 2;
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

    public string StepsText => "Шаги: " + string.Join(" · ", Info.Steps.Select(static step => DimensionSettingsCatalog.GetStageNumber(step) + " " + DimensionSettingsCatalog.GetStage(step).Title));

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

            NotifyPropertyChanged(nameof(Text));
            NotifyPropertyChanged(nameof(IsValid));
            NotifyPropertyChanged(nameof(IsModified));
            NotifyPropertyChanged(nameof(SliderPosition));
        }
    }

    public void RestoreDefaultValue() => Text = DefaultText;

    private double[] CreateSliderValues()
    {
        if (Default <= Info.Min)
        {
            double span = Info.Max - Info.Min;
            double minLimit = double.IsPositiveInfinity(span) ? Math.Max(1, Math.Abs(Default)) / 3 : span / 5;
            double minRounding = GetSliderRounding(minLimit);
            double minIntervals = minLimit / minRounding;
            double minWholeIntervals = Math.Max(1, Math.Floor(minIntervals));
            double minStep = minWholeIntervals * minRounding;
            return [Default, Default + minStep, Default + 2 * minStep, Default + 3 * minStep, Default + 4 * minStep];
        }

        double lowerDistance = Default - Info.Min;
        double upperDistance = Info.Max - Default;
        double boundaryDistance = Math.Min(lowerDistance, upperDistance);
        double scaleDistance = Math.Min(Default, boundaryDistance);
        double limit = scaleDistance / 3;
        double rounding = GetSliderRounding(limit);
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

    private static double GetSliderRounding(double limit)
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

    private void NotifyPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
