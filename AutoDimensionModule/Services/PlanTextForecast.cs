using System.Globalization;
using AutoDimensionModule.Core;
using AutoDimensionModule.Services.TextLayout;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Подписи цепочки до NewDimension — по граням ChainFact и метрике типа, без Revit. Шаг 0 планировочного прохода.
internal static class PlanTextForecast
{
    // Доля высоты рамки: подпись совпала с фактом, если расхождения точек и ширины меньше.
    internal const double ToleranceHeightFactor = 0.1;

    private const int WorstCount = 5;

    // Точки — фт в плане; Width/Height — как у LayoutLabel.
    internal readonly record struct Label(LabelPoint Origin, LabelPoint DefaultPosition, int CharCount, double Width, double Height, double Length);

    // Сегмент — между соседними гранями вдоль; нулевое значение в мм подписи не даёт (как ReferenceLedger.Labels).
    // Штатный текст — над серединой сегмента на TEXT_DIST_TO_LINE по Perp канонической оси.
    internal static List<Label> Labels(ChainFact chain, LabelMetrics glyph)
    {
        double[] along = [.. chain.Witnesses.Select(static witness => witness.AlongMm).OrderBy(static value => value)];
        var normal = new LabelPoint(-chain.Dy, chain.Dx);
        var labels = new List<Label>(Math.Max(0, along.Length - 1));
        for (int k = 1; k < along.Length; k++)
        {
            long value = (long)Math.Round(along[k] - along[k - 1]);
            if (value <= 0)
            {
                continue;
            }

            double midMm = (along[k] + along[k - 1]) / 2;
            LabelPoint origin = new LabelPoint(chain.Dx, chain.Dy) * UnitManager.MmToFoot(midMm) + normal * UnitManager.MmToFoot(chain.PerpMm);
            int chars = value.ToString(CultureInfo.InvariantCulture).Length;
            LabelMetrics text = glyph.ForText(new VisibleText(chars, Overridden: false));
            labels.Add(new Label(origin, origin + (normal * glyph.TextToLineDistance), chars, text.Width, text.Height, UnitManager.MmToFoot(along[k] - along[k - 1])));
        }

        return labels;
    }

    // Сводка по виду: прогноз против LayoutLabel из Snapshot. Цепочки с другим числом подписей не сравниваются.
    internal sealed class Calibration
    {
        private readonly List<(double DefaultMm, string Text)> _worst = [];
        private double _biasAlongMm;
        private double _biasNormalMm;
        private double _maxOriginMm;
        private double _maxDefaultMm;
        private double _maxWidthMm;

        internal int Chains { get; private set; }

        internal int CountMismatches { get; private set; }

        internal int Compared { get; private set; }

        internal int Matched { get; private set; }

        internal int CharMismatches { get; private set; }

        // Средний сдвиг штатного текста от середины сегмента: факт минус прогноз, мм.
        internal double BiasAlongMm => Compared == 0 ? 0 : _biasAlongMm / Compared;

        internal double BiasNormalMm => Compared == 0 ? 0 : _biasNormalMm / Compared;

        internal void Add(int traceId, IReadOnlyList<Label> forecast, IReadOnlyList<LayoutLabel> fact)
        {
            Chains++;
            if (forecast.Count != fact.Count)
            {
                CountMismatches++;
                _worst.Add((double.PositiveInfinity, $"#{traceId} подписей {forecast.Count}→{fact.Count}"));
                return;
            }

            for (int i = 0; i < fact.Count; i++)
            {
                Label predicted = forecast[i];
                LayoutLabel actual = fact[i];
                double originMm = UnitManager.FootToMm((actual.Origin - predicted.Origin).Length);
                double defaultMm = UnitManager.FootToMm((actual.DefaultPosition - predicted.DefaultPosition).Length);
                double widthMm = UnitManager.FootToMm(Math.Abs(actual.Width - predicted.Width));
                LabelPoint offset = (actual.DefaultPosition - actual.Origin) - (predicted.DefaultPosition - predicted.Origin);
                _biasAlongMm += UnitManager.FootToMm(offset.Dot(actual.Along));
                _biasNormalMm += UnitManager.FootToMm(offset.Dot(actual.Along.Perp));
                _maxOriginMm = Math.Max(_maxOriginMm, originMm);
                _maxDefaultMm = Math.Max(_maxDefaultMm, defaultMm);
                _maxWidthMm = Math.Max(_maxWidthMm, widthMm);
                Compared++;
                CharMismatches += actual.CharCount == predicted.CharCount ? 0 : 1;
                double toleranceMm = UnitManager.FootToMm(actual.Height * ToleranceHeightFactor);
                if (originMm < toleranceMm && defaultMm < toleranceMm && widthMm < toleranceMm)
                {
                    Matched++;
                }
                else
                {
                    _worst.Add((Math.Max(defaultMm, Math.Max(originMm, widthMm)),
                        $"#{traceId}[{i}] origin={Format(originMm)} text={Format(defaultMm)} width={Format(widthMm)} chars={predicted.CharCount}→{actual.CharCount}"));
                }
            }
        }

        internal string Summary()
        {
            string share = Compared == 0 ? "—" : Format(100.0 * Matched / Compared) + " %";
            string worst = string.Join("; ", _worst.OrderByDescending(static item => item.DefaultMm).Take(WorstCount).Select(static item => item.Text));
            return $"Прогноз подписей (шаг 0): цепочек {Chains}, другое число подписей {CountMismatches}, подписей {Compared}, в допуске {Matched} ({share}), " +
                $"символов не совпало {CharMismatches}; макс., мм: origin {Format(_maxOriginMm)}, текст {Format(_maxDefaultMm)}, ширина {Format(_maxWidthMm)}; " +
                $"смещение текста факт−прогноз, мм: вдоль {Format(BiasAlongMm)}, поперёк {Format(BiasNormalMm)}" +
                (worst.Length == 0 ? string.Empty : "; худшие: " + worst);
        }

        private static string Format(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);
    }
}
