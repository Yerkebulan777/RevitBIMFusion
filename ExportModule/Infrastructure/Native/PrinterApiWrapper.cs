using System.Runtime.InteropServices;
using System.Security;

namespace ExportModule.Infrastructure.Native;

/// <summary>
/// P/Invoke-обёртки для Win32 Spool API. Используются для создания нестандартных
/// (custom) форматов бумаги на уровне драйвера принтера — это нужно, когда лист
/// имеет нестандартный размер (custom title block) и стандартные A0-A4 не подходят.
/// <para>
/// Источник: <c>RevitBIMTool/Utils/ExportPDF/PrinterApiWrapper.cs</c>.
/// Все вызовы Windows-only (winspool.drv) — допустимо, так как Revit сам Windows-only.
/// </para>
/// </summary>
internal static class PrinterApiWrapper
{
    private const string Winspool = "winspool.drv";

    public const int PrinterAccessUse = 0x00000008;
    public const int PrinterAccessAdminister = 0x00000004;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    internal struct PrinterDefaults
    {
        public IntPtr pDevMode;
        [MarshalAs(UnmanagedType.LPTStr)] public string? pDatatype;
        public int DesiredAccess;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    internal struct Size
    {
        public int Width;
        public int Height;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    internal struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    internal struct FormInfo1
    {
        public uint Flags;
        [MarshalAs(UnmanagedType.LPTStr)] public string pName;
        public Size Size;
        public Rect ImageableArea;
    }

    [DllImport(Winspool, EntryPoint = "SetDefaultPrinter", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = false, CallingConvention = CallingConvention.StdCall)]
    [SuppressUnmanagedCodeSecurity]
    public static extern bool SetDefaultPrinter([MarshalAs(UnmanagedType.LPTStr)] string printerName);

    [DllImport(Winspool, EntryPoint = "OpenPrinter", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = false, CallingConvention = CallingConvention.StdCall)]
    [SuppressUnmanagedCodeSecurity]
    internal static extern bool OpenPrinter([MarshalAs(UnmanagedType.LPTStr)] string printerName, out IntPtr phPrinter, ref PrinterDefaults pd);

    [DllImport(Winspool, EntryPoint = "ClosePrinter", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = false, CallingConvention = CallingConvention.StdCall)]
    [SuppressUnmanagedCodeSecurity]
    internal static extern bool ClosePrinter(IntPtr phPrinter);

    /// <summary>
    /// Создаёт новый формат бумаги на уровне драйвера принтера.
    /// Размеры в <c>0.001 мм</c> (т.е. микрометры × 1000) — это формат, который
    /// ожидает WinSpool. <paramref name="level"/> = 1 для <c>FORM_INFO_1</c>.
    /// </summary>
    [DllImport(Winspool, EntryPoint = "AddFormW", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true, CallingConvention = CallingConvention.StdCall)]
    [SuppressUnmanagedCodeSecurity]
    internal static extern bool AddForm(IntPtr phPrinter, int level, ref FormInfo1 form);

    [DllImport(Winspool, EntryPoint = "DeleteForm", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = false, CallingConvention = CallingConvention.StdCall)]
    [SuppressUnmanagedCodeSecurity]
    internal static extern bool DeleteForm(IntPtr hPrinter, [MarshalAs(UnmanagedType.LPTStr)] string pName);

    [DllImport("kernel32.dll", EntryPoint = "GetLastError", SetLastError = false, ExactSpelling = true, CallingConvention = CallingConvention.StdCall)]
    [SuppressUnmanagedCodeSecurity]
    internal static extern int GetLastError();
}
