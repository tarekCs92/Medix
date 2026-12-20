using System.Runtime.InteropServices;

namespace Medix.PrintAgent;

/// <summary>Sends raw ESC/POS bytes (e.g., cash drawer pulse) via Windows winspool.</summary>
public static class RawPrinterHelper
{
    // Standard ESC p 0 25 250 pulse for RJ-11 cash drawers connected to thermal printers.
    private static readonly byte[] CashDrawerPulse = [0x1B, 0x70, 0x00, 0x19, 0xFA];

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DocInfoW
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string pDocName;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pOutputFile;
        [MarshalAs(UnmanagedType.LPWStr)] public string pDataType;
    }

    [DllImport("winspool.Drv", EntryPoint = "OpenPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool OpenPrinter(string szPrinter, out IntPtr hPrinter, IntPtr pd);

    [DllImport("winspool.Drv", EntryPoint = "ClosePrinter", SetLastError = true)]
    private static extern bool ClosePrinter(IntPtr hPrinter);

    [DllImport("winspool.Drv", EntryPoint = "StartDocPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool StartDocPrinter(IntPtr hPrinter, int level, ref DocInfoW di);

    [DllImport("winspool.Drv", EntryPoint = "EndDocPrinter", SetLastError = true)]
    private static extern bool EndDocPrinter(IntPtr hPrinter);

    [DllImport("winspool.Drv", EntryPoint = "StartPagePrinter", SetLastError = true)]
    private static extern bool StartPagePrinter(IntPtr hPrinter);

    [DllImport("winspool.Drv", EntryPoint = "EndPagePrinter", SetLastError = true)]
    private static extern bool EndPagePrinter(IntPtr hPrinter);

    [DllImport("winspool.Drv", EntryPoint = "WritePrinter", SetLastError = true)]
    private static extern bool WritePrinter(IntPtr hPrinter, byte[] pBytes, int dwCount, out int dwWritten);

    public static bool OpenCashDrawer(string printerName) => SendRawBytes(printerName, CashDrawerPulse);

    public static bool SendRawBytes(string printerName, byte[] data)
    {
        if (string.IsNullOrWhiteSpace(printerName) || data.Length == 0)
        {
            return false;
        }

        if (!OpenPrinter(printerName, out var hPrinter, IntPtr.Zero))
        {
            return false;
        }

        try
        {
            var di = new DocInfoW
            {
                pDocName = "Medix Raw ESC/POS",
                pDataType = "RAW",
            };

            if (!StartDocPrinter(hPrinter, 1, ref di))
            {
                return false;
            }

            try
            {
                if (!StartPagePrinter(hPrinter))
                {
                    return false;
                }

                try
                {
                    return WritePrinter(hPrinter, data, data.Length, out int written) && written == data.Length;
                }
                finally
                {
                    EndPagePrinter(hPrinter);
                }
            }
            finally
            {
                EndDocPrinter(hPrinter);
            }
        }
        finally
        {
            ClosePrinter(hPrinter);
        }
    }
}
