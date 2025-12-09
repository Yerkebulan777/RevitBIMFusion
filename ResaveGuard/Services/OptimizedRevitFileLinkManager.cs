using Autodesk.Revit.DB;

namespace ResaveGuard.Services
{
    public class OptimizedRevitFileLinkManager(Document document, Action<string>? outputCallback = null)
    {
        private readonly Document _document = document ?? throw new ArgumentNullException(nameof(document));
        private readonly Action<string> _outputCallback = outputCallback ?? (_ => { });
        private readonly Dictionary<string, LinkInfo> _processedLinks = [];

        public string ProcessLinksAndSave(string revitFilePath)
        {
            _outputCallback("\n" + new string('*', 100) + "\n");

            string? directory = Path.GetDirectoryName(revitFilePath);

            if (string.IsNullOrEmpty(directory))
            {
                return "Invalid file path";
            }

            string projectPath = GetProjectPath(directory);

            revitFilePath = CleanFilePath(revitFilePath);

            _outputCallback($"Revit file path: {revitFilePath}");
            _outputCallback($"Revit directory path: {directory}");
            _outputCallback($"Project directory path: {projectPath}");

            // Кэш для оптимизации поиска
            Dictionary<string, string> searchCache = [];

            ProcessAllLinks(projectPath, searchCache);

            _outputCallback("\n" + new string('*', 100) + "\n");

            string result = OptimizedRevitFileHelper.ReSaveRevitFile(
                _document, directory, revitFilePath, _outputCallback);

            _outputCallback($"RESULT: {result}");
            _outputCallback("\n" + new string('*', 100) + "\n");

            return result;
        }

        private void ProcessAllLinks(string projectPath, Dictionary<string, string> searchCache)
        {
            IList<Element> allLinks = new FilteredElementCollector(_document).OfClass(typeof(RevitLinkType)).ToElements();

            foreach (RevitLinkType link in allLinks.Cast<RevitLinkType>())
            {
                Parameter? param = link.get_Parameter(BuiltInParameter.RVT_LINK_FILE_NAME_WITHOUT_EXT);

                if (param is not null)
                {
                    string linkName = param.AsString();

                    // Уникальный ключ: ElementId + Name
                    string uniqueKey = $"{link.Id.IntegerValue}_{linkName}";

                    // Проверка дублей
                    if (_processedLinks.ContainsKey(uniqueKey))
                    {
                        link.Unload(null);
                        _outputCallback($"Result: duplicate link unloaded - {linkName} (ID: {link.Id})");
                        continue;
                    }

                    // Проверка загруженности
                    if (RevitLinkType.IsLoaded(_document, link.Id))
                    {
                        _outputCallback("Result: link was loaded");
                        _processedLinks[uniqueKey] = new LinkInfo
                        {
                            ElementId = link.Id,
                            Name = linkName,
                            FoundPath = null,
                            IsLoaded = true
                        };
                        continue;
                    }

                    // Поиск пути в проектной папке
                    string? linkPath;
                    if (searchCache.ContainsKey(linkName))
                    {
                        linkPath = searchCache[linkName];
                        _outputCallback($"Cache HIT: {linkName} → {linkPath}");
                    }
                    else
                    {
                        linkPath = OptimizedRevitFileHelper.FindLinkedFilePath(projectPath, linkName, 0.7, _outputCallback);

                        if (!string.IsNullOrEmpty(linkPath))
                        {
                            searchCache[linkName] = linkPath;
                        }
                    }

                    _outputCallback($"Was found: {linkPath ?? "null"}");

                    // Загрузка ссылки
                    if (!string.IsNullOrEmpty(linkPath))
                    {
                        _ = TryLoadLink(link, linkPath, linkName, uniqueKey);
                    }
                    else
                    {
                        _processedLinks[uniqueKey] = new LinkInfo
                        {
                            ElementId = link.Id,
                            Name = linkName,
                            FoundPath = null,
                            IsLoaded = false
                        };
                    }
                }
            }
        }

        private bool TryLoadLink(RevitLinkType link, string linkPath, string linkName, string uniqueKey)
        {
            try
            {
                ModelPath linkModelPath = ModelPathUtils.ConvertUserVisiblePathToModelPath(linkPath);
                LinkLoadResult result = link.LoadFrom(linkModelPath, new WorksetConfiguration());

                _outputCallback($"Result: {result.LoadResult}");

                _processedLinks[uniqueKey] = new LinkInfo
                {
                    ElementId = link.Id,
                    Name = linkName,
                    FoundPath = linkPath,
                    IsLoaded = true
                };

                return true;
            }
            catch (Exception ex)
            {
                _outputCallback($"\tERROR: {ex.Message}");

                _processedLinks[uniqueKey] = new LinkInfo
                {
                    ElementId = link.Id,
                    Name = linkName,
                    FoundPath = linkPath,
                    IsLoaded = false
                };

                return false;
            }
        }

        private static string GetProjectPath(string directory)
        {
            string[] parts = directory.Split(new[] { Path.DirectorySeparatorChar },
                StringSplitOptions.RemoveEmptyEntries);

            if (parts.Length < 3)
            {
                return directory;
            }

            string[] projectParts = parts.Take(parts.Length - 2).ToArray();
            return string.Join(Path.DirectorySeparatorChar.ToString(), projectParts);
        }

        private static string CleanFilePath(string filePath)
        {
            return filePath
                .Replace("_detached", "")
                .Replace("_отсоединенный", "");
        }
    }
}
