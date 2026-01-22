// This Source Code Form is subject to the terms of the MIT License.
// If a copy of the MIT was not distributed with this file, You can obtain one at https://opensource.org/licenses/MIT.
// Copyright (C) Leszek Pomianowski and WPF UI Contributors.
// All Rights Reserved.

using System.Runtime.InteropServices;

namespace RespectUI.Interop;

/// <summary>
/// Provides utility methods for OS version detection and DWM composition status.
/// </summary>
public static class Utilities
{
    private static readonly Version _osVersion = Environment.OSVersion.Version;

    /// <summary>
    /// Gets a value indicating whether the operating system is Windows NT or newer.
    /// </summary>
    public static bool IsNt => Environment.OSVersion.Platform == PlatformID.Win32NT;

    /// <summary>
    /// Gets a value indicating whether the current OS is Windows 7 or newer.
    /// </summary>
    public static bool IsOSWindows7OrNewer => IsNt && _osVersion >= new Version(6, 1);

    /// <summary>
    /// Gets a value indicating whether the current OS is Windows 8 or newer.
    /// </summary>
    public static bool IsOSWindows8OrNewer => IsNt && _osVersion >= new Version(6, 2);

    /// <summary>
    /// Gets a value indicating whether the current OS is Windows 10 or newer.
    /// </summary>
    public static bool IsOSWindows10OrNewer => IsNt && _osVersion >= new Version(10, 0);

    /// <summary>
    /// Gets a value indicating whether the current OS is Windows 11 or newer.
    /// Windows 11 starts at build 22000.
    /// </summary>
    public static bool IsOSWindows11OrNewer => IsNt && _osVersion >= new Version(10, 0, 22000);

    /// <summary>
    /// Gets a value indicating whether the current OS is Windows 11 Insider 1 (22523) or newer.
    /// This build introduced DWM_SYSTEMBACKDROP_TYPE support.
    /// </summary>
    public static bool IsOSWindows11Insider1OrNewer => IsNt && _osVersion >= new Version(10, 0, 22523);

    /// <summary>
    /// Gets a value indicating whether DWM composition is enabled.
    /// </summary>
    public static bool IsCompositionEnabled
    {
        get
        {
            if (!IsOSWindows7OrNewer)
            {
                return false;
            }

            try
            {
                int result = DwmIsCompositionEnabled(out bool isEnabled);
                return result == 0 && isEnabled;
            }
            catch
            {
                return false;
            }
        }
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmIsCompositionEnabled(out bool pfEnabled);
}

/// <summary>
/// Provides utility methods for OS version detection (Win32 namespace alias).
/// </summary>
public static class Win32Utilities
{
    /// <summary>
    /// Gets a value indicating whether the current OS is Windows 10 or newer.
    /// </summary>
    public static bool IsOSWindows10OrNewer => Utilities.IsOSWindows10OrNewer;

    /// <summary>
    /// Gets a value indicating whether the current OS is Windows 11 or newer.
    /// </summary>
    public static bool IsOSWindows11OrNewer => Utilities.IsOSWindows11OrNewer;

    /// <summary>
    /// Gets a value indicating whether the current OS is Windows 11 Insider 1 (22523) or newer.
    /// </summary>
    public static bool IsOSWindows11Insider1OrNewer => Utilities.IsOSWindows11Insider1OrNewer;
}