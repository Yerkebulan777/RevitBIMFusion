namespace ApartmentCalculator
{
    public sealed class RoomMapItem(string index, string type)
    {
        public string Index { get; set; } = index;
        public string RoomType { get; set; } = type;
    }
}