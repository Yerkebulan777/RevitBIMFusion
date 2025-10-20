using Autodesk.Revit.DB;
using Microsoft.Win32;
using System.Diagnostics;
using System.IO;

namespace CommonUtils.FileSystem
{
    public static class PathHelper
    {
        private static readonly string[] SectionAcronyms = { "AR", "AS", "APT", "KJ", "KR", "KG", "OV", "VK", "EOM", "EM", "PS", "SS", "OViK", "APT", "BIM" };

        public static string GetProjectDirectory(Document doc, out string revitFilePath)
        {
            revitFilePath = GetRevitFilePath(doc);
            return LocateDirectory(revitFilePath, "*PROJECT*");
        }


        public static string GetExportDirectory(Document doc, out string revitFilePath, string folderName)
        {
            revitFilePath = GetRevitFilePath(doc);
            return DetermineDirectory(revitFilePath, folderName);
        }

        public static string GetRevitFilePath(Document document)
        {
            if (document.IsWorkshared && !document.IsDetached)
            {
                ModelPath modelPath = document.GetWorksharingCentralModelPath();
                return ModelPathUtils.ConvertModelPathToUserVisiblePath(modelPath);
            }
            return document.PathName;
        }

        /// <summary>
        /// Finds the parent project folder by the given path
        /// </summary>
        public static string LocateDirectory(string filePath, string pattern)
        {
            SearchOption opt = SearchOption.TopDirectoryOnly;
            DirectoryInfo dirInfo = Directory.GetParent(filePath);
            return dirInfo.FindFolder(pattern, opt) ?? dirInfo.FullName;
        }

        /// <summary>
        /// Find folder by mask pattern
        /// </summary>
        private static string FindFolder(this DirectoryInfo dirInfo, string pattern, SearchOption opt)
        {
            return Directory.GetDirectories(dirInfo.FullName, pattern, opt).FirstOrDefault();
        }

        /// <summary>
        /// Gets section name by file path
        /// </summary>
        public static string GetSectionName(string filePath)
        {
            foreach (string section in SectionAcronyms)
            {
                string tempPath = LocateDirectory(filePath, section);

                if (!string.IsNullOrEmpty(tempPath))
                {
                    return section;
                }
            }

            throw new InvalidOperationException("Section not found!");
        }

        /// <summary>
        /// Determines the directory for saving files in the section
        /// </summary>
        public static string DetermineDirectory(string filePath, string folderName)
        {
            string sectionPath = LocateSectionDirectory(filePath);
            string targetDirectory = Path.Combine(sectionPath, folderName);
            EnsureDirectory(Path.Combine(targetDirectory, folderName));
            return targetDirectory;
        }

        /// <summary>
        /// Determines the section directory by file path
        /// </summary>
        private static string LocateSectionDirectory(string filePath)
        {
            foreach (string section in SectionAcronyms)
            {
                string tempPath = LocateDirectory(filePath, section);

                if (!string.IsNullOrEmpty(tempPath))
                {
                    return tempPath;
                }
            }

            DirectoryInfo dirInfo = Directory.GetParent(filePath);
            return Path.GetDirectoryName(dirInfo.Parent.FullName);
        }

        /// <summary>
        /// Gets UNC path for network resource
        /// </summary>
        public static string GetUNCPath(string inputPath)
        {
            inputPath = Path.GetFullPath(inputPath);

            // Registry.CurrentUser and OpenSubKey are available only on Windows
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey("Network\\" + inputPath[0]))
            {
                if (key != null)
                {
                    inputPath = key.GetValue("RemotePath").ToString() + inputPath[2..].ToString();
                }
            }

            return inputPath;
        }

        /// <summary>
        /// Creates directory if it doesn't exist
        /// </summary>
        public static void EnsureDirectory(string path)
        {
            if (!string.IsNullOrWhiteSpace(path))
            {
                try
                {
                    if (Path.IsPathRooted(path))
                    {
                        string directoryPath = path;

                        if (Path.HasExtension(path))
                        {
                            directoryPath = Path.GetDirectoryName(path);
                        }

                        if (!Directory.Exists(directoryPath))
                        {
                            _ = Directory.CreateDirectory(directoryPath);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Debug.Fail($"Error creating directory: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// Deletes existing file at the specified path
        /// </summary>
        public static void DeleteExistsFile(string filePath)
        {
            if (File.Exists(filePath))
            {
                try
                {
                    File.Delete(filePath);
                }
                catch (Exception ex)
                {
                    Debug.Fail($"Error deleting file: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// Ensures uniqueness of file path
        /// </summary>
        public static string EnsureUniquePath(string path, int max = 3)
        {
            if (File.Exists(path))
            {
                int counter = 1;
                string candidate;
                List<string> existingFiles = [];
                string ext = Path.GetExtension(path);
                string dir = Path.GetDirectoryName(path);
                string name = Path.GetFileNameWithoutExtension(path);

                while (true)
                {
                    candidate = Path.Combine(dir, $"{name}({counter++}){ext}");

                    if (File.Exists(candidate))
                    {
                        existingFiles.Add(candidate);

                        if (counter > max)
                        {
                            foreach (string filePath in existingFiles)
                            {
                                DeleteExistsFile(filePath);
                                DeleteExistsFile(path);
                            }

                            return path;
                        }
                    }

                    return candidate;
                }
            }

            return path;
        }

        /// <summary>
        /// Moves all files from one directory to another
        /// </summary>
        public static void MoveAllFiles(string source, string destination)
        {
            EnsureDirectory(destination);
            DirectoryInfo directory = new(source);

            foreach (FileInfo info in directory.EnumerateFiles())
            {
                string path = Path.Combine(destination, info.Name);
                File.Move(info.FullName, path);
                DeleteExistsFile(path);
            }
        }

        /// <summary>
        /// Waits for file existence within the specified duration
        /// </summary>
        public static bool AwaitExistsFile(string filePath, int duration = 300)
        {
            int counter = 0;

            while (counter < duration)
            {
                    counter++;

                    Thread.Sleep(1000);

                    if (File.Exists(filePath))
                    {
                        Debug.Print($"Waiting: {counter} seconds");
                        return true;
                    }
            }

            return false;
        }



    }
}
