using Apartography.Model;
using Microsoft.Extensions.Logging;

namespace Apartography.Pipeline;

public sealed class ResultProcessingStage : IAnalysisStage
{
    public AnalysisContext Execute(AnalysisContext context)
    {
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(context, nameof(context));
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(context.Logger, nameof(context.Logger));

        context.Logger.LogDebug("Starting result processing stage");

        context.FinalResults = ProcessGroups(context.AllGroups);

        int apartmentCount = CalculateApartmentCount(context.FinalResults);

        context.Logger.LogInformation("Analysis complete: {ApartmentCount} apartments, {RoomCount} rooms", apartmentCount, context.FinalResults.Count);

        return context;
    }

    private List<RoomInfo> ProcessGroups(List<RoomGroup> groups)
    {
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(groups, nameof(groups));

        List<RoomInfo> allRoomInfos = [];

        foreach (RoomGroup group in groups.Where(grp => grp.Type == RoomCategoryType.Residential))
        {
            foreach (RoomInfo roomInfo in group.Rooms)
            {
                roomInfo.ApartmentNumber = group.ApartmentNumber;
                allRoomInfos.Add(roomInfo);
            }
        }

        return allRoomInfos;
    }

    private int CalculateApartmentCount(List<RoomInfo> rooms)
    {
        CommonUtils.Guards.ArgumentNullException.ThrowIfNull(rooms, nameof(rooms));

        return rooms.Select(r => r.ApartmentNumber).Distinct().Count();
    }
}
