namespace RespectUI.Abstractions.Controls;

public interface INavigationAware
{
    Task OnNavigatedToAsync();

    Task OnNavigatedFromAsync();
}
