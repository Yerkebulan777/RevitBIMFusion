namespace FamilyAutoValidator.Web;

/// <summary>Прод-адреса серверов Family Manager и BI Design (как в Settings/WebSettings.ini плагина 1.0.0.15).</summary>
public static class FmEndpoints
{
    public const string UserAgent = "BIDesignHzuvXhu5BSisMYhi08bs5JBT";

    public const string GetKcToken = "https://design.bi.group/api/User/GetKcToken";

    public const string CreateUserInternal = "https://design.bi.group/api/User/CreateUserInternal";

    public const string GetProjectsFilters = "https://design.bi.group/aroundapi/Tba/GetProjectsFilters";

    public const string PackageNumber = "https://apigw.bi.group/bim-family-manager-backend/api/Reports/PackageNumber";

    public const string ProjectValidation = "https://apigw.bi.group/bim-family-manager-backend/api/reports/tovalidate";
}
