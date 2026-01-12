#nullable enable

using ApartmentCalculator.Model;
using Microsoft.Extensions.Logging;

namespace ApartmentCalculator.Pipeline;

public sealed class ResultProcessingStage : IAnalysisStage
{
    public AnalysisContext Execute(AnalysisContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(context.Logger);

        context.Logger.LogDebug("Starting result processing stage");

        context.FinalResults = ProcessGroups(context.AllGroups);
        
        int apartmentCount = CalculateApartmentCount(context.FinalResults);
        
        context.Logger.LogInformation("Analysis complete: {ApartmentCount} apartments, {RoomCount} rooms",
            apartmentCount, context.FinalResults.Count);

        return context;
    }

    private List<RoomInfo> ProcessGroups(List<RoomGroup> groups)
    {
        ArgumentNullException.ThrowIfNull(groups);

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
        ArgumentNullException.ThrowIfNull(rooms);
        
        return rooms
            .Select(r => r.ApartmentNumber)
            .Distinct()
            .Count();
    }
}
