namespace RespectUI.Abstractions;

public interface INavigationViewPageProvider
{
    object? GetPage(Type pageType);
}
