using System.Globalization;
using System.Windows.Data;
using System.Windows.Markup;
using Visibility = System.Windows.Visibility;

namespace AIAssistant.Views.Converters
{
    /// <summary>
    /// Universal visibility converter with customizable parameters
    /// Supports various input data types and visibility modes
    /// </summary>
    public sealed class UniversalVisibilityConverter : MarkupExtension, IValueConverter
    {
        /// <summary>
        /// Invert logic (false -> Visible, true -> Hidden/Collapsed)
        /// </summary>
        public bool Invert { get; set; }

        /// <summary>
        /// Use Hidden instead of Collapsed for hidden elements
        /// </summary>
        public bool UseHidden { get; set; }

        /// <summary>
        /// For enum: value to check for equality (for visibility)
        /// </summary>
        public object? TargetValue { get; set; }

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            bool isVisible = DetermineVisibility(value);

            if (Invert)
            {
                isVisible = !isVisible;
            }

            return isVisible ? Visibility.Visible : UseHidden ? Visibility.Hidden : Visibility.Collapsed;
        }

        private bool DetermineVisibility(object value)
        {
            return value switch
            {
                bool boolValue => boolValue,
                string stringValue => !string.IsNullOrEmpty(stringValue),
                System.Collections.ICollection collection => collection.Count > 0,
                System.Collections.IEnumerable enumerable => enumerable.Cast<object>().Any(),
                null => false,
                _ when TargetValue != null => value.Equals(TargetValue),
                _ => true
            };
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            bool isVisible = (Visibility)value == Visibility.Visible;
            return Invert ? !isVisible : isVisible;
        }

        public override object ProvideValue(IServiceProvider serviceProvider)
        {
            return this;
        }
    }
}