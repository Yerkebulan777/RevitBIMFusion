# AIAssistant Algorithm

## Command flow
- Create MainWindow with IModelManagerService from DI.
- On send/Enter, validate input and fetch selected model.
- Call ModelManagerService.GetResponseAsync and handle the response in UI.
- Provide conversation actions (new conversation, selection).
- TokenUsageWindow reads token stats from service and allows reset.
