namespace RespectUI;

public static class UiApplication
{
    public static Application Current =>
        Application.Current ?? throw new InvalidOperationException("No active WPF Application instance.");
}

