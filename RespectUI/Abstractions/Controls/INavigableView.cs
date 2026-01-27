namespace RespectUI.Abstractions.Controls;

public interface INavigableView<out T>
{
    T? ViewModel { get; }
}
