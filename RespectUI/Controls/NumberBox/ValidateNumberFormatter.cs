// Source: https://github.com/lepoco/wpfui
// Original file: src/Wpf.Ui/Controls/NumberBox/ValidateNumberFormatter.cs
// Copied to Framework project: 2026-01-20

// This Source Code Form is subject to the terms of the MIT License.
// If a copy of the MIT was not distributed with this file, You can obtain one at https://opensource.org/licenses/MIT.
// Copyright (C) Leszek Pomianowski and WPF UI Contributors.
// All Rights Reserved.

using System.Globalization;

namespace RespectUI.Controls.NumberBox;

/// <summary>
/// Base nubmer formatter that uses default format specifier and <see cref="CultureInfo"/> that represents the culture used by the current thread.
/// </summary>
public class ValidateNumberFormatter : INumberFormatter, INumberParser
{
    /// <inheritdoc />
    public string FormatDouble(double? value)
    {
        return value?.ToString(GetFormatSpecifier(), GetCurrentCultureConverter()) ?? string.Empty;
    }

    /// <inheritdoc />
    public string FormatInt(int? value)
    {
        return value?.ToString(GetFormatSpecifier(), GetCurrentCultureConverter()) ?? string.Empty;
    }

    /// <inheritdoc />
    public string FormatUInt(uint? value)
    {
        return value?.ToString(GetFormatSpecifier(), GetCurrentCultureConverter()) ?? string.Empty;
    }

    /// <inheritdoc />
    public double? ParseDouble(string? value)
    {
        if (double.TryParse(value, NumberStyles.Any, GetCurrentCultureConverter(), out double d))
            return d;
        
        return null;
    }

    /// <inheritdoc />
    public int? ParseInt(string? value)
    {
        if (int.TryParse(value, NumberStyles.Any, GetCurrentCultureConverter(), out int i))
            return i;
            
        return null;
    }

    /// <inheritdoc />
    public uint? ParseUInt(string? value)
    {
        if (uint.TryParse(value, NumberStyles.Any, GetCurrentCultureConverter(), out uint ui))
            return ui;
            
        return null;
    }

    private static string GetFormatSpecifier()
    {
        return "G";
    }

    private static CultureInfo GetCurrentCultureConverter()
    {
        return CultureInfo.CurrentCulture;
    }
}

