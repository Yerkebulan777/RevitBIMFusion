param(
    [string]$PrinterName = 'PDF24',
    [string]$NamePattern = '.'
)

Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

public static class RbfPrinterForms
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct FormInfo1 { public int Flags; public IntPtr Name; public int Width, Height, Left, Top, Right, Bottom; }

    [DllImport("winspool.drv", EntryPoint = "OpenPrinterW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool OpenPrinter(string name, out IntPtr handle, IntPtr defaults);

    [DllImport("winspool.drv", EntryPoint = "EnumFormsW", SetLastError = true)]
    static extern bool EnumForms(IntPtr handle, int level, IntPtr buffer, int size, out int needed, out int returned);

    [DllImport("winspool.drv")]
    static extern bool ClosePrinter(IntPtr handle);

    public static List<string> Dump(string printer)
    {
        IntPtr handle;
        if (!OpenPrinter(printer, out handle, IntPtr.Zero))
            throw new InvalidOperationException("OpenPrinter failed: " + Marshal.GetLastWin32Error());

        try
        {
            int needed, returned;
            EnumForms(handle, 1, IntPtr.Zero, 0, out needed, out returned);
            IntPtr buffer = Marshal.AllocHGlobal(needed);
            try
            {
                EnumForms(handle, 1, buffer, needed, out needed, out returned);
                var rows = new List<string>();
                int size = Marshal.SizeOf(typeof(FormInfo1));
                for (int i = 0; i < returned; i++)
                {
                    var f = (FormInfo1)Marshal.PtrToStructure(IntPtr.Add(buffer, i * size), typeof(FormInfo1));
                    rows.Add(string.Format("{0}|{1}x{2} mm|area L{3} T{4} R{5} B{6} um|flags {7}",
                        Marshal.PtrToStringUni(f.Name), f.Width / 1000.0, f.Height / 1000.0,
                        f.Left, f.Top, f.Right, f.Bottom, f.Flags));
                }
                return rows;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        finally { ClosePrinter(handle); }
    }
}
'@

[RbfPrinterForms]::Dump($PrinterName) | Where-Object { $_ -match $NamePattern }
