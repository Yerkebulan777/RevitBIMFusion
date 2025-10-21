# RevitBIMFusion

## Nullable Reference Types Configuration

This project uses a unified approach for nullable reference types configuration:

- Nullable reference types are enabled globally via `Directory.Build.props`
- Individual project files and source code files no longer contain redundant nullable directives
- This ensures consistency across all modules in the solution
