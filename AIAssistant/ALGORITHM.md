# AIAssistant Algorithm

## ⚠️ CRITICAL: Universal Code Requirement

**ALL code in this module MUST be compatible with BOTH .NET Framework 4.8 AND .NET 8.0-windows**

- ✅ Use conditional compilation (`#if NET5_0_OR_GREATER`) only when APIs differ
- ✅ Test on both `Debug.R23` (net48) and `Debug.R25` (net8.0-windows)
- ❌ Never use .NET 8.0-exclusive APIs without guards

---

## Command flow
- Create MainWindow with IModelManagerService from DI.
- On send/Enter, validate input and fetch selected model.
- Call ModelManagerService.GetResponseAsync and handle the response in UI.
- Provide conversation actions (new conversation, selection).
- TokenUsageWindow reads token stats from service and allows reset.
