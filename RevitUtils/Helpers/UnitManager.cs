using Autodesk.Revit.DB;

namespace RevitUtils.Helpers
{
    public static class UnitManager
    {
        private const double inchToMm = 25.4;
        private const double footToMm = 12 * inchToMm;
        private const double footToMeter = footToMm * 0.001;
        private const double sqfToSqm = footToMeter * footToMeter;
        private const double cubicFootToCubicMeter = footToMeter * sqfToSqm;

        public static bool IsAlmostEqual(double left, double right, double eps = 0.005)
        {
            return Math.Abs(left - right) <= eps;
        }

        public static XYZ MmToFoot(XYZ vector)
        {
            return vector.Divide(footToMm);
        }

        public static double MmToFoot(double length)
        {
            return length / footToMm;
        }

        public static double FootToMt(double length, int baseValue = 3)
        {
            return Math.Round(length * footToMm / 1000, baseValue);
        }

        public static double FootToMm(double length, int baseValue = 3)
        {
            return baseValue * Math.Round(length * footToMm / baseValue);
        }

        public static double CubicFootToCubicMeter(double volume)
        {
            return volume * cubicFootToCubicMeter;
        }

        public static double CubicMeterToCubicFoot(double volume)
        {
            return volume / cubicFootToCubicMeter;
        }

        public static double FootSqToMeterSq(double areaSqFt)
        {
            return areaSqFt * sqfToSqm;
        }

        public static double MeterSqToFootSq(double areaSqM)
        {
            return areaSqM / sqfToSqm;
        }

        public static string GetDysplayUnitType(Parameter param)
        {
#if REVIT2019
            // Parameter.GetUnitTypeId и LabelUtils.GetLabelForSpec появились в Revit 2022.
            // В R19 нет ни ForgeTypeId-юнитов, ни ForgeTypeId-меток. Возвращаем пустую строку
            // как безопасный fallback (этот метод используется только для отладочной диагностики).
            _ = param;
            return string.Empty;
#else
            return LabelUtils.GetLabelForSpec(param.GetUnitTypeId());
#endif
        }



    }
}
