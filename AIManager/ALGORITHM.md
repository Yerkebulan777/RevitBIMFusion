# AIManager Algorithm

## Command flow
- Load settings and model repository from AppData, create defaults if missing.
- Expose enabled models and a selected model (first enabled).
- For each request: validate model and API key for cloud providers.
- Build provider client (OpenAI or fallback), wrap call with cache and retry.
- Track token usage and expose statistics; show model management window.
