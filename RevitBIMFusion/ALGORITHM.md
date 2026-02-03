# RevitBIMFusion Algorithm

## ⚠️ CRITICAL: Universal Code Requirement

**ALL code in this module MUST be compatible with BOTH .NET Framework 4.8 AND .NET 8.0-windows**

- ✅ Use conditional compilation (`#if NET5_0_OR_GREATER`) only when APIs differ
- ✅ Test on both `Debug.R23` (net48) and `Debug.R25` (net8.0-windows)
- ❌ Never use .NET 8.0-exclusive APIs without guards

---


## Command flow
- On startup, build ServiceProviderHost and initialize ServiceProviderAccessor.
- Discover modules and register services into the DI container.
- Create ribbon panel and register dispatched commands with availability controllers.
- DispatchedRevitCommand resolves ICommandHandler and executes business logic.
- On shutdown, reset accessor and stop ServiceProviderHost.

## Module Structure
The main application uses a modular architecture where:
- **Application.cs** - Entry point that initializes DI container and creates ribbon UI
- **Commands.Dispatched** - Contains dispatched commands that are resolved through DI
- **Infrastructure** - Contains DI configuration and hosting logic
- **Availability** - Command availability controllers
- **Modules** - Individual functionality modules (Apartography, SiteLayout, ExampleModule, etc.)