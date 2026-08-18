namespace RevitUtils.Helpers;

internal static class LinkCleanupPolicy
{
    internal static bool ShouldDelete(bool isLoaded) => !isLoaded;
}
