# RespectUI Algorithm

## Command flow
- Ensure a WPF Application instance is available (UiApplication.Current).
- Load theme and accent resource dictionaries and apply to windows.
- Track system theme changes and update resources at runtime.
- Provide custom controls (FluentWindow, ContentDialog, etc.) that consume theme resources.
