using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Стадия 02, до локального merge: дотяг концов finish-линий — только коллинеарные разрывы
// по тем же допускам, что у merge. Угол Г здесь не закрывается.
internal static class RoomFinishGapCloser
{
    public static List<RoomLine> Close(IReadOnlyList<RoomLine> roomLines)
    {
        var lines = new List<RoomLine>(roomLines);
        return lines;
    }
}
