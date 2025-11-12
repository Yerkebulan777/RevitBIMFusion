using Autodesk.Revit.DB.Architecture;
using CommonUtils.Helpers;
using System.Globalization;
using System.IO;
using System.Xml.Linq;

namespace ApartmentCalculator
{
    public sealed class RoomAssigner
    {
        private static readonly HashSet<char> Vowels = ['а', 'е', 'ё', 'и', 'о', 'у', 'ы', 'э', 'ю', 'я'];
        private static Dictionary<string, RoomMapItem>? RoomMappingData;

        /// <summary>
        /// Загружает маппинги помещений из XML файла
        /// </summary>
        public static void LoadMappingsFromXml()
        {
            if (RoomMappingData is null || RoomMappingData.Count == 0)
            {
                try
                {
                    string xmlFilePath = GetXmlMappingPath();

                    XElement root = XDocument.Load(xmlFilePath).Root!;

                    RoomMappingData = new Dictionary<string, RoomMapItem>(StringComparer.OrdinalIgnoreCase);

                    IEnumerable<XElement> categories = root.Elements().Where(e => e.Name.LocalName == "RoomCategory");

                    foreach (XElement? category in categories)
                    {
                        string? index = category.Attribute("index")?.Value;
                        string? designation = category.Attribute("designation")?.Value;

                        if (!string.IsNullOrEmpty(index) && !string.IsNullOrEmpty(designation))
                        {
                            foreach (XElement? roomElement in category.Elements())
                            {
                                string? roomName = roomElement.Attribute("name")?.Value;
                                string? keyName = roomElement.Attribute("key_name")?.Value;
                                string? coeffStr = roomElement.Attribute("coefficient")?.Value;

                                if (string.IsNullOrEmpty(roomName))
                                {
                                    continue;
                                }

                                if (string.IsNullOrEmpty(keyName))
                                {
                                    continue;
                                }

                                if (string.IsNullOrEmpty(coeffStr))
                                {
                                    continue;
                                }

                                if (double.TryParse(coeffStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double coefficient))
                                {
                                    RoomMapItem mapItem = new(index!, designation!, keyName!, coefficient!);
                                    string normalizedName = roomName!.ToLower();
                                    RoomMappingData[normalizedName] = mapItem;
                                }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    throw new Exception($"Ошибка при загрузке XML: {ex.Message}", ex);
                }
            }
        }

        /// <summary>
        /// Пытается получить маппинг для помещения
        /// </summary>
        public static bool TryGetMapping(Room room, out RoomMapItem? mapping)
        {
            mapping = null;
            double threshold = 0.75;
            double bestSimilarity = 0;

            if (RoomMappingData?.Count > 0)
            {
                string roomName = room.Name.Trim();

                if (RoomMappingData.TryGetValue(roomName, out mapping))
                {
                    return true;
                }

                string shortenedName = TrimTrailingVowels(roomName.ToLower());

                foreach (KeyValuePair<string, RoomMapItem> kvp in RoomMappingData)
                {
                    string keyNormalized = TrimTrailingVowels(kvp.Key.ToLower());

                    double similarity = StingSimilarityHelper.ComputeSimilarity(shortenedName, keyNormalized);

                    if (keyNormalized.Contains(shortenedName) && similarity > bestSimilarity)
                    {
                        bestSimilarity = similarity + 0.3;
                        mapping = kvp.Value;
                    }

                    if (similarity > bestSimilarity)
                    {
                        bestSimilarity = similarity;
                        mapping = kvp.Value;
                    }

                    if (bestSimilarity >= 1)
                    {
                        break;
                    }

                }
            }

            return bestSimilarity > threshold;
        }

        private static string GetXmlMappingPath()
        {
            string assemblyDirectory = AppDomain.CurrentDomain.BaseDirectory;
            return Path.Combine(assemblyDirectory, "Data", "RoomMappings.xml");
        }


        private static string TrimTrailingVowels(string text)
        {
            string normalizedString = text.Normalize();

            if (!string.IsNullOrWhiteSpace(normalizedString))
            {
                int remove = 0;
                int characters = 3;
                int idx = normalizedString.Length;

                while (idx > characters && remove < characters)
                {
                    if (Vowels.Contains(normalizedString[idx]))
                    {
                        idx--;
                        remove++;
                        continue;
                    }
                    return normalizedString.Substring(0, idx);
                }
            }

            return normalizedString;
        }


        public static void ClearCache()
        {
            RoomMappingData?.Clear();
            RoomMappingData = null;
        }


    }
}
