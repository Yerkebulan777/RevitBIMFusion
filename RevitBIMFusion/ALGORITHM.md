# RevitBIMFusion Algorithm

## Command flow
- On startup, build ServiceProviderHost and initialize ServiceProviderAccessor.
- Discover modules and register services into the DI container.
- Create ribbon panel and register dispatched commands with availability controllers.
- DispatchedRevitCommand resolves ICommandHandler and executes business logic.
- On shutdown, reset accessor and stop ServiceProviderHost.
