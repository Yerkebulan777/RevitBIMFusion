namespace FamilyAutoValidator.Core;

/// <summary>Сборка тела запроса на валидацию (порт WebCheckerModel.FormData; saveReport=false — черновая проверка).</summary>
public static class FmValidationRequestBuilder
{
    public static FmValidationRequest Build(string projectName, FmProject project, int packageNumber, IReadOnlyList<FmFamilyEntry> families, IReadOnlyList<string> allFamilies)
    {
        return new FmValidationRequest
        {
            Project = projectName,
            ProjectNameBi = project.ProjectName,
            Code = project.Code,
            ProjectId = project.ProjectId,
            CityId = project.CityId,
            BuildingClassId = project.BuildingClassId,
            AllFamilies = [.. allFamilies],
            PackageNumber = packageNumber,
            SaveReport = false,
            Families = [.. families],
        };
    }
}
