namespace RevitUtils.Models;

public static class SheetOrganizationFolder
{
    public static bool RejectsExport(string folderName)
    {
        bool hasLetter = false;

        foreach (char ch in folderName)
        {
            if (ch == '#')
            {
                return true;
            }
            if (char.IsLetter(ch))
            {
                hasLetter = true;
            }
        }

        return !hasLetter;
    }
}
