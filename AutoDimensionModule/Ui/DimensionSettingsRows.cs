using AutoDimensionModule.Core;
using System.ComponentModel;

namespace AutoDimensionModule.Ui;

/// <summary>Строка шага в списке окна настроек.</summary>
public sealed class StepRow : INotifyPropertyChanged
{
    private bool _enabled = true;
    private bool _hasModified;

    internal StepRow(DimStep step, string section)
    {
        Step = step;
        Section = section;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    internal DimStep Step { get; }

    public string Section { get; }

    public string Number => ((int)Step).ToString("00");

    public string Name => Step.ToString();

    public string Title => DimensionSettingsCatalog.Title(Step);

    public string Description => DimensionSettingsCatalog.Description(Step);

    public bool IsMovable => DimensionSettingsCatalog.IsMovable(Step);

    public bool Enabled
    {
        get => _enabled;
        set
        {
            _enabled = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Enabled)));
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

    public string StepsText => "Шаги: " + string.Join(" · ", Info.Steps.Select(static step => ((int)step).ToString("00") + " " + step));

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
