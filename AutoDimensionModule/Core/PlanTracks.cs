namespace AutoDimensionModule.Core;

internal sealed record PlanTrack(int Chain, double StartMm, double EndMm, double DesiredMm, double PitchMm, int Rows, double MinMm, double MaxMm);

internal static class PlanTracks
{
    internal static Dictionary<int, double> Propose(IReadOnlyList<PlanTrack> intervals, Func<int, double, bool> allowed)
    {
        var chosen = new Dictionary<int, double>();
        var placed = new List<(PlanTrack Interval, double Offset)>();
        // Length priority keeps nested short chains nearer the wall; plain left-edge coloring cannot guarantee it.
        foreach (PlanTrack line in intervals.OrderBy(static line => line.EndMm - line.StartMm).ThenBy(static line => line.StartMm))
        {
            // Equal intervals have no geometric priority; assigning them by their input order would be a hidden tie-break.
            if (intervals.Any(other => other.Chain != line.Chain && other.StartMm == line.StartMm && other.EndMm == line.EndMm
                && other.DesiredMm == line.DesiredMm && other.PitchMm == line.PitchMm && other.Rows == line.Rows))
            {
                continue;
            }

            if (line.PitchMm <= 0)
            {
                continue;
            }

            double height = Math.Max(1, line.Rows) * line.PitchMm;
            double afterShorter = placed.Where(other => line.StartMm < other.Interval.EndMm && other.Interval.StartMm < line.EndMm
                    && other.Interval.EndMm - other.Interval.StartMm < line.EndMm - line.StartMm)
                .Select(static other => other.Offset + Math.Max(1, other.Interval.Rows) * other.Interval.PitchMm).DefaultIfEmpty().Max();
            double first = Math.Max(Math.Max(line.DesiredMm, line.MinMm), afterShorter);
            for (double offset = first; offset <= line.MaxMm; offset += line.PitchMm)
            {
                bool occupied = placed.Any(other => line.StartMm < other.Interval.EndMm && other.Interval.StartMm < line.EndMm
                    && offset < other.Offset + Math.Max(1, other.Interval.Rows) * other.Interval.PitchMm && other.Offset < offset + height);
                if (!occupied && allowed(line.Chain, offset))
                {
                    chosen.Add(line.Chain, offset);
                    placed.Add((line, offset));
                    break;
                }
            }
        }

        return chosen;
    }
}
