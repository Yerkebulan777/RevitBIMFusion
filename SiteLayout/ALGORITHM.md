# SiteLayout Algorithm

## Command flow
- Validate selection:
  - 1 mass instance -> apply parameters to existing mass.
  - 2+ boundary curves -> create new mass by boundaries.
  - otherwise -> cancel with a user message.
- Load last parameters -> let user adjust -> read final parameters.
- Ensure global parameter for land area (see SiteLayout code for exact name).
- Execute create/apply mass action.
- Save parameters.
- Post "Show Mass" command.
