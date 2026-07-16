namespace RevitUtils.Helpers;

/// <summary>Результат подрезки viewport'ов: флаг успеха и причина неудачи.</summary>
public sealed record CropResult(bool Success, string? FailureReason)
{
    public static CropResult Ok() => new(true, null);

    public static CropResult Failed(string reason) => new(false, reason);
}
