namespace CommonUtils.Commands;

/// <summary>
/// Маркер: после успешного выполнения команды диспетчер
/// копирует результирующее сообщение в системный буфер обмена.
/// Применяется на dispatched-классе.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public sealed class CopyResultToClipboardAttribute : Attribute;
