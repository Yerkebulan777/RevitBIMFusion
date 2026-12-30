using System.Globalization;

namespace AutoDimensionModule.Planning;

// Числа в журнале планирования: не зависят от культуры системы.
internal static class PlanFormat
{
    internal static string Number(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);

    internal static string Shift(double value) => value.ToString("+0.#;-0.#;0", CultureInfo.InvariantCulture);
}
