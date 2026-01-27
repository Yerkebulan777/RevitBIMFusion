# CommonUtils Algorithm

## Command flow
- DispatchedRevitCommand builds CommandContext and resolves handler via DI.
- ServiceProviderAccessor exposes the global service provider for entry points.
- Provide file system, registry, printer, process, and string helper utilities.
- Shared module used by other features; no direct external commands.
