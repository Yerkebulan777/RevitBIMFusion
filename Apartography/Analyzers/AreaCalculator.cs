using Apartography.Model;
using Autodesk.Revit.DB.Architecture;
using Microsoft.Extensions.Logging;

namespace Apartography.Analyzers
{
    public class AreaCalculator
    {
        private readonly ILogger _logger;

        public AreaCalculator(ILogger logger)
        {
            CommonUtils.Guards.ArgumentNullException.ThrowIfNull(logger, nameof(logger));

            _logger = logger;
        }

        private const double SQFT_TO_SQM = 0.09290304; //
        private const double AREA_THRESHOLD = 0.5; //
        private const int ROUNDING_PRECISION = 2; //

        /// <summary>
        ///
        /// </summary>
        public Dictionary<string, ApartmentInfo> ProcessRooms(List<RoomInfo> roomInfos)
        {
            Dictionary<string, ApartmentInfo> apartments = [];

            for (int idx = 0; idx < roomInfos.Count; idx++)
            {
                RoomInfo roomInfo = roomInfos[idx];
                Room room = roomInfo.Instance;
                double area = room.Area;

                if (area > AREA_THRESHOLD)
                {
                    string roomNumber = GetRoomNumber(room);

                    ApartmentInfo apartment;
                    if (!apartments.TryGetValue(roomNumber, out ApartmentInfo? existing) || existing is null)
                    {
                        apartment = new ApartmentInfo(roomNumber);
                        apartments[roomNumber] = apartment;
                    }
                    else
                    {
                        apartment = existing;
                    }

                    AccumulateApartmentArea(roomInfo, area, ref apartment);

                    apartment.ApartmentRooms.Add(roomInfo);
                }
            }

            return apartments;
        }


        private void AccumulateApartmentArea(RoomInfo roomInfo, double area, ref ApartmentInfo apartment)
        {
            RoomCategoryType roomType = roomInfo.RoomCategory;

            double coefficient = roomInfo.RoomCoefficient;
            double roundAreaSqm = Math.Round(area * SQFT_TO_SQM, ROUNDING_PRECISION);
            double areaWithCoeff = Math.Round(coefficient * roundAreaSqm, ROUNDING_PRECISION);

            switch (roomType)
            {
                case RoomCategoryType.Residential:
                    apartment.LivingArea += roundAreaSqm;
                    apartment.TotalArea += roundAreaSqm;
                    apartment.RoomCount++;
                    break;

                case RoomCategoryType.Service:
                    apartment.TotalArea += roundAreaSqm;
                    break;
            }

            apartment.TotalAreaWithCoeff += areaWithCoeff;
            roomInfo.RoomAreaWithCoeff = areaWithCoeff;
            roomInfo.RoomCoefficient = coefficient;
            roomInfo.RoomArea = roundAreaSqm;
        }


        private string GetRoomNumber(Room room)
        {
            if (string.IsNullOrEmpty(room.Number))
            {
                _logger.LogDebug("  : {RoomName} ({LevelName})", room.Name, room.Level.Name);
                throw new InvalidOperationException($"  : {room.Name} ({room.Level.Name})");
            }

            return room.Number;
        }
    }
}
