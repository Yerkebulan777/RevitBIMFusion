using Autodesk.Revit.DB;

namespace ExportModule.Infrastructure;

public static partial class SheetFormatGrouper
{
    /// <summary>Накапливает группы по ключу (формат, ориентация).</summary>
    private sealed class GroupRegistry
    {
        private readonly Dictionary<(string FormatName, PageOrientationType Orientation), SheetFormatGroup> _groups = [];

        public IReadOnlyCollection<SheetFormatGroup> Values => _groups.Values;

        public SheetFormatGroup GetOrCreate(SheetFormat format, PageOrientationType orientation)
        {
            (string formatName, PageOrientationType Orientation) key = (format.Name, orientation);

            if (_groups.TryGetValue(key, out SheetFormatGroup? existing))
            {
                return existing;
            }

            SheetFormatGroup created = new()
            {
                Orientation = orientation,
                Format = format,
            };

            _groups[key] = created;

            return created;
        }
    }
}
