namespace RespectUI;

public static class UiApplication
{
    private static readonly Lazy<Application> _app = new(() => new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }, LazyThreadSafetyMode.ExecutionAndPublication);

    public static Application Current => Application.Current ?? _app.Value;
}



