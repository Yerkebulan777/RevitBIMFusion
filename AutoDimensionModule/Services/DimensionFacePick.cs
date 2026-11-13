using AutoDimensionModule.Core;
using AutoDimensionModule.Models;

namespace AutoDimensionModule.Services;

internal readonly record struct DimensionFacePick(
    double Thickness,
    double FaceLength,
    double Along,
    long HostId = 0,
    bool IsGrid = false,
    BoundaryWeight Weight = BoundaryWeight.Auxiliary,
    double LineDistance = double.MaxValue)
{
    internal static IReadOnlyList<int> SelectUsableFaces(IReadOnlyList<DimensionFacePick> faces, double maxGap, string?[]? dropped = null, bool[]? excluded = null, bool[]? protectedFaces = null)
    {
        if (faces.Count == 0)
        {
            return [];
        }

        var order = new List<int>(faces.Count);
        for (int index = 0; index < faces.Count; index++)
        {
            if (excluded?[index] == true)
            {
                if (dropped is not null)
                {
                    dropped[index] = "crossing";
                }
            }
            else
            {
                order.Add(index);
            }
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
            double gap = second.Along - first.Along;
            bool sameHost = first.HostId != 0 && first.HostId == second.HostId;
            // Выемка в толщине одной стены и торцы считаются по FaceMatchMm, а не по maxGap.
            bool close = gap <= maxGap
                || (sameHost && gap + DimensionThresholds.FaceMatchMm < Math.Max(first.Thickness, second.Thickness));
            if (!close)
            {
                i++;
                continue;
            }

            bool firstProtected = protectedFaces?[order[i]] == true;
            bool secondProtected = protectedFaces?[order[i + 1]] == true;
            // Две защищённые грани остаются обе, только если между ними сегмент длиннее maxGap.
            if (firstProtected && secondProtected && gap > maxGap)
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

    private static bool IsEndFace(DimensionFacePick face) =>
        face.FaceLength <= face.Thickness + DimensionThresholds.FaceMatchMm;

    // Грань весом выше Auxiliary побеждает (ось — Auxiliary); из двух таких — та, чья стена ближе к линии размера; затем вес; затем длиннее грань.
    private static bool HasHigherPriority(DimensionFacePick left, DimensionFacePick right)
    {
        bool leftMain = left.Weight < BoundaryWeight.Auxiliary;
        bool rightMain = right.Weight < BoundaryWeight.Auxiliary;
        if (leftMain != rightMain)
        {
            return leftMain;
        }

        if (leftMain && left.LineDistance != right.LineDistance)
        {
            return left.LineDistance < right.LineDistance;
        }

        return left.Weight != right.Weight ? left.Weight < right.Weight : left.FaceLength >= right.FaceLength;
    }
}
