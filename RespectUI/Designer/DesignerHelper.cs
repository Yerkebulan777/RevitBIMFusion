// This Source Code Form is subject to the terms of the MIT License.
// If a copy of the MIT was not distributed with this file, You can obtain one at https://opensource.org/licenses/MIT.
// Copyright (C) Leszek Pomianowski and WPF UI Contributors.
// All Rights Reserved.

using System.ComponentModel;
using System.Windows;

namespace RespectUI.Designer;

/// <summary>
/// Provides helper methods for detecting design-time mode in WPF applications.
/// </summary>
public static class DesignerHelper
{
    private static bool? _isInDesignMode;

    /// <summary>
    /// Gets a value indicating whether the code is running in design mode (e.g., Visual Studio Designer, Blend).
    /// </summary>
    public static bool IsInDesignMode
    {
        get
        {
            if (_isInDesignMode.HasValue)
            {
                return _isInDesignMode.Value;
            }

            _isInDesignMode = (bool)DependencyPropertyDescriptor
                .FromProperty(DesignerProperties.IsInDesignModeProperty, typeof(FrameworkElement))
                .Metadata.DefaultValue;

            // Additional check using DesignerProperties
            if (!_isInDesignMode.Value)
            {
                _isInDesignMode = DesignerProperties.GetIsInDesignMode(new DependencyObject());
            }

            return _isInDesignMode.Value;
        }
    }
}