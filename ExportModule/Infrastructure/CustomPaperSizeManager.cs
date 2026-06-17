using ExportModule.Infrastructure.Native;
using Microsoft.Extensions.Logging;
using System.Globalization;
using SysPaperSize = System.Drawing.Printing.PaperSize;
using SysPrinterSettings = System.Drawing.Printing.PrinterSettings;
using SysPrinterUnit = System.Drawing.Printing.PrinterUnit;

namespace ExportModule.Infrastructure;

/// <summary>
/// Управление нестандартными (custom) форматами бумаги на уровне драйвера принтера.
/// <para>
/// Алгоритм (как в референсе <c>PrinterApiUtility.cs</c>):
/// </para>
/// <list type="number">
///   <item>Нормализовать размеры (округление вверх до ближайших <c>5 мм</c>).</item>
///   <item>Найти существующий PaperSize с допуском.</item>
///   <item>Если не найден — создать custom формат через WinSpool <c>AddForm</c>.</item>
/// </list>
/// <para>
/// Все вызовы <c>AddForm</c> защищены <see cref="Mutex"/> с именем
/// <c>Global\\{{{AddPrinterFormat}}}</c>, чтобы параллельные процессы Revit
/// не создали дубликаты.
/// </para>
/// </summary>
public sealed class CustomPaperSizeManager(ILogger<CustomPaperSizeManager> logger)
{
    private const string GlobalMutexName = "Global\\{{{AddPrinterFormat}}}";

    /// <summary>
    /// Нормализует размеры: округляет вверх до ближайших <paramref name="threshold"/> мм.
    /// Возвращает пару <c>(minSide, maxSide)</c> — ширина и высота не зависят от ориентации.
    /// </summary>
    private static (double MinSide, double MaxSide) NormalizeDimensions(double widthMm, double heightMm, int threshold = 5)
    {
        double minSide = Math.Ceiling(Math.Min(widthMm, heightMm) / threshold) * threshold;
        double maxSide = Math.Ceiling(Math.Max(widthMm, heightMm) / threshold) * threshold;
        return (minSide, maxSide);
    }

    /// <summary>
    /// Проверяет, что принтер с указанным именем установлен в Windows.
    /// Используется в <c>CanExport</c> для отключения кнопки, если принтер недоступен.
    /// </summary>
    public static bool IsPrinterInstalled(string printerName)
    {
        if (string.IsNullOrWhiteSpace(printerName))
        {
            return false;
        }

        try
        {
            return SysPrinterSettings.InstalledPrinters
                .Cast<string>()
                .Any(p => p.Equals(printerName, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception)
        {
            // Если Spooler service недоступен — лучше разрешить попытку,
            // чем заблокировать кнопку. SubmitPrint даст конкретную ошибку.
            return true;
        }
    }

    /// <summary>
    /// Получает существующий формат бумаги или создаёт новый.
    /// </summary>
    /// <param name="printerName">Имя принтера в Windows.</param>
    /// <param name="widthInMm">Ширина листа в мм (из TitleBlock).</param>
    /// <param name="heightInMm">Высота листа в мм (из TitleBlock).</param>
    /// <param name="paperSize">Найденный/созданный <see cref="SysPaperSize"/>.</param>
    /// <param name="threshold">Допуск округления в мм (по умолчанию 5).</param>
    /// <returns><c>true</c> если формат доступен (найден или только что создан).</returns>
    public bool GetOrCreatePaperSize(
        string printerName,
        double widthInMm,
        double heightInMm,
        out SysPaperSize? paperSize,
        int threshold = 5)
    {
        if (string.IsNullOrWhiteSpace(printerName))
        {
            throw new ArgumentException("Printer name must be specified", nameof(printerName));
        }

        (double minSide, double maxSide) = NormalizeDimensions(widthInMm, heightInMm, threshold);
        paperSize = FindMatchingPaperSize(minSide, maxSide, threshold);

        if (paperSize != null)
        {
            return true;
        }

        string formatName = string.Format(CultureInfo.InvariantCulture, "Custom {0} x {1}", minSide, maxSide);

        if (CreatePaperFormat(printerName, formatName, minSide, maxSide))
        {
            paperSize = FindMatchingPaperSize(minSide, maxSide, threshold);
            if (paperSize != null)
            {
                logger.LogInformation("Added custom paper format: {FormatName}", formatName);
                return true;
            }
        }

        logger.LogWarning("Failed to obtain paper size {Width}x{Height}mm on {Printer}", minSide, maxSide, printerName);
        return false;
    }

    /// <summary>
    /// Ищет существующий формат бумаги в PrinterSettings, соответствующий заданным размерам.
    /// <para>
    /// Сравнение выполняется в <c>ThousandthsOfAnInch</c> — это единица, в которой
    /// <see cref="SysPaperSize.Width"/> и <see cref="SysPaperSize.Height"/> возвращаются
    /// у <c>System.Drawing.Printing.PrinterSettings.PaperSizes</c> (см. <c>PrinterUnit</c>).
    /// </para>
    /// </summary>
    public static SysPaperSize? FindMatchingPaperSize(double minSideInMm, double maxSideInMm, int threshold = 5)
    {
        // На net47/net48 PrinterSettings НЕ IDisposable — на net8.0-windows IDisposable.
        // Используем явный dispose-паттерн, чтобы покрыть обе ветки.
        SysPrinterSettings prntSettings = new();
        try
        {
            const SysPrinterUnit unitInMm = SysPrinterUnit.TenthsOfAMillimeter;
            const SysPrinterUnit unitInInch = SysPrinterUnit.ThousandthsOfAnInch;

            int toleranceInch = Convert.ToInt32(PrinterUnitConvert.Convert(threshold, unitInMm, unitInInch));
            int searchMinSide = Convert.ToInt32(PrinterUnitConvert.Convert(minSideInMm, unitInMm, unitInInch));
            int searchMaxSide = Convert.ToInt32(PrinterUnitConvert.Convert(maxSideInMm, unitInMm, unitInInch));

            foreach (SysPaperSize size in prntSettings.PaperSizes)
            {
                int currentMinSide = Math.Min(size.Width, size.Height);
                int currentMaxSide = Math.Max(size.Width, size.Height);

                int diffMinSide = Math.Abs(searchMinSide - currentMinSide);
                int diffMaxSide = Math.Abs(searchMaxSide - currentMaxSide);

                if (diffMinSide < toleranceInch && diffMaxSide < toleranceInch)
                {
                    return size;
                }
            }
        }
        finally
        {
            (prntSettings as IDisposable)?.Dispose();
        }

        return null;
    }

    /// <summary>
    /// Создаёт custom paper size на уровне драйвера принтера через WinSpool <c>AddForm</c>.
    /// Защищено глобальным mutex для защиты от гонок между параллельными процессами Revit.
    /// </summary>
    private bool CreatePaperFormat(string printerName, string formatName, double minSideInMm, double maxSideInMm)
    {
        IntPtr hPrinter = IntPtr.Zero;
        bool success = false;

        using Mutex mutex = new(false, GlobalMutexName);
        bool hasHandle = false;
        try
        {
            hasHandle = mutex.WaitOne(TimeSpan.FromSeconds(30));
            if (!hasHandle)
            {
                logger.LogWarning("Could not acquire mutex {Mutex} within 30s; skipping {Format}", GlobalMutexName, formatName);
                return false;
            }

            // WinSpool оперирует размерами в 0.001 мм (микрометры)
            int width = (int)(minSideInMm * 1000.0);
            int height = (int)(maxSideInMm * 1000.0);

            PrinterApiWrapper.PrinterDefaults defaults = new()
            {
                pDatatype = null,
                pDevMode = IntPtr.Zero,
                DesiredAccess = PrinterApiWrapper.PrinterAccessAdminister | PrinterApiWrapper.PrinterAccessUse,
            };

            if (!PrinterApiWrapper.OpenPrinter(printerName, out hPrinter, ref defaults))
            {
                logger.LogWarning("OpenPrinter failed for {Printer}", printerName);
                return false;
            }

            // Удаляем предыдущий формат с таким же именем, если он остался
            _ = PrinterApiWrapper.DeleteForm(hPrinter, formatName);

            PrinterApiWrapper.FormInfo1 formInfo = new()
            {
                Flags = 0,
                pName = formatName,
            };
            formInfo.Size.Width = width;
            formInfo.Size.Height = height;
            formInfo.ImageableArea.Left = 0;
            formInfo.ImageableArea.Top = 0;
            formInfo.ImageableArea.Right = width;
            formInfo.ImageableArea.Bottom = height;

            success = PrinterApiWrapper.AddForm(hPrinter, 1, ref formInfo);
            if (!success)
            {
                int error = PrinterApiWrapper.GetLastError();
                logger.LogWarning("AddForm failed for {Format}, Win32 error: {Error}", formatName, error);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "CreatePaperFormat failed: {Message}", ex.Message);
        }
        finally
        {
            if (hasHandle)
            {
                try
                { mutex.ReleaseMutex(); }
                catch (ApplicationException) { /* mutex wasn't owned */ }
            }

            if (hPrinter != IntPtr.Zero)
            {
                _ = PrinterApiWrapper.ClosePrinter(hPrinter);
                // Пауза чтобы spooler обработал изменения формы
                Thread.Sleep(500);
            }
        }

        return success;
    }
}

/// <summary>
/// Конвертер единиц для System.Drawing.Printing (т.к. этот API не предоставляет
/// встроенного конвертера в .NET 8). Реализован через коэффициенты.
/// </summary>
internal static class PrinterUnitConvert
{
    public static double Convert(double value, SysPrinterUnit from, SysPrinterUnit to)
    {
        if (from == to)
        {
            return value;
        }

        // Сначала в сотые доли мм (базовая единица)
        double hundredthsMm = from switch
        {
            SysPrinterUnit.Display => value / 100.0,
            SysPrinterUnit.TenthsOfAMillimeter => value / 10.0,
            SysPrinterUnit.ThousandthsOfAnInch => value * 25.4 / 1000.0,
            _ => throw new ArgumentOutOfRangeException(nameof(from), from, "Unsupported PrinterUnit"),
        };

        return to switch
        {
            SysPrinterUnit.Display => hundredthsMm * 100.0,
            SysPrinterUnit.TenthsOfAMillimeter => hundredthsMm * 10.0,
            SysPrinterUnit.ThousandthsOfAnInch => hundredthsMm * 1000.0 / 25.4,
            _ => throw new ArgumentOutOfRangeException(nameof(to), to, "Unsupported PrinterUnit"),
        };
    }
}
