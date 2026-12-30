using AutoDimensionModule.Lines;
using AutoDimensionModule.Planning;
using AutoDimensionModule.Selection;
using AutoDimensionModule.Settings;


namespace AutoDimensionModule.Dimensions;

internal readonly record struct DimensionFacePick(
    double Thickness,
    double FaceLength,
    double Along,
    long HostId = 0,
    bool IsGrid = false,
    BoundaryWeight Weight = BoundaryWeight.Auxiliary,
    double LineDistance = double.MaxValue,
    FaceKeepRules.FaceRank Rank = FaceKeepRules.FaceRank.Inner)
{
    internal static IReadOnlyList<int> SelectUsableFaces(IReadOnlyList<DimensionFacePick> faces, double maxGap, string?[]? dropped = null, bool[]? protectedFaces = null)
    {
        if (faces.Count == 0)
        {
            return [];
        }

        var order = new List<int>(faces.Count);
        for (int index = 0; index < faces.Count; index++)
        {
            order.Add(index);
        }

        order.Sort((left, right) =>
        {
            int along = faces[left].Along.CompareTo(faces[right].Along);
            return along != 0 ? along : left.CompareTo(right);
        });

        int i = 0;
        while (i < order.Count - 1)
        {
            DimensionFacePick first = faces[order[i]];
            DimensionFacePick second = faces[order[i + 1]];
            // Замеры Revit неточны: зазор сравниваем в целых мм.
            double gap = DimensionThresholds.RoundMm(second.Along - first.Along);
            bool sameHost = first.HostId != 0 && first.HostId == second.HostId;
            // Две стороны одной стены (зазор = толщина): толщина — измеряемый сегмент, тонкая стена сохраняет обе грани.
            // Выемка в толщине одной стены и торцы считаются по FaceMatchMm, а не по maxGap.
            bool wallSides = sameHost && IsWallSides(first, second, gap);
            // Строго меньше maxGap: зазор ровно maxGap — настоящий сегмент.
            bool close = !wallSides && (gap < maxGap || (sameHost && gap + DimensionThresholds.FaceMatchMm < DimensionThresholds.RoundMm(Math.Max(first.Thickness, second.Thickness))));
            if (!close)
            {
                i++;
                continue;
            }

            bool firstProtected = protectedFaces?[order[i]] == true;
            bool secondProtected = protectedFaces?[order[i + 1]] == true;
            // Две защищённые грани остаются обе, только если между ними сегмент длиннее maxGap.
            if (firstProtected && secondProtected && gap >= maxGap)
            {
                i++;
                continue;
            }

            if (!firstProtected && !secondProtected && sameHost && IsEndFace(first) && IsEndFace(second))
            {
                MarkRejectedFace(i, "ends");
                MarkRejectedFace(i + 1, "ends");
                order.RemoveAt(i + 1);
                order.RemoveAt(i);
                if (i > 0)
                {
                    i--;
                }

                continue;
            }

            bool keepFirst = firstProtected == secondProtected ? HasHigherPriority(first, second) : firstProtected;
            int drop = keepFirst ? i + 1 : i;
            MarkRejectedFace(drop, "near");
            order.RemoveAt(drop);
            if (i > 0)
            {
                i--;
            }
        }

        order.Sort();
        return order;

        void MarkRejectedFace(int orderIndex, string reason)
        {
            if (dropped is not null)
            {
                dropped[order[orderIndex]] = reason;
            }
        }
    }

    private static bool IsWallSides(DimensionFacePick first, DimensionFacePick second, double gap) =>
        DimensionThresholds.IsWallSideGap(gap, Math.Max(first.Thickness, second.Thickness)) && !(IsEndFace(first) && IsEndFace(second));

    private static bool IsEndFace(DimensionFacePick face) =>
        face.FaceLength <= face.Thickness + DimensionThresholds.FaceMatchMm;

    // Из двух близких граней остаётся с большей суммой: вес элемента (ось — Auxiliary, ниже стен) и близость стены к линии размера.
    // Счёты в пределах DimLineScoreTieShare равны, тогда остаётся длиннее грань.
    private static bool HasHigherPriority(DimensionFacePick left, DimensionFacePick right)
    {
        double diff = PickScore(left) - PickScore(right);
        return diff == 0 || Math.Abs(diff) < DimensionThresholds.DimLineScoreTieShare ? left.FaceLength >= right.FaceLength : diff > 0;
    }

    // Ранг по правилу DimStep.Dimensions (FaceKeepRules.RankOf), но без ранга End: из двух граней в пределах FacePickMm у края цепочки
    // крайняя иначе всегда проигрывала бы соседней и размер сжимался бы с края.
    internal static FaceKeepRules.FaceRank RankOf(WitnessHost host, bool isCorner, bool crossesInside)
        => FaceKeepRules.RankOf(isCorner, host, crossesInside, isEnd: false);

    // Тот же счёт, что у граней на DimStep.Dimensions. Расстояние оси неизвестно (double.MaxValue), FaceScore считает его худшим.
    private static double PickScore(DimensionFacePick face)
        => FaceKeepRules.FaceScore(face.Rank, face.LineDistance, face.Weight);
}
