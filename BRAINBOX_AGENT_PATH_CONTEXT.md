# Laboratory path contract

- File tool paths and public `run_process.working_directory` are relative to the immutable workspace root. Absolute paths are allowed subject to workspace restrictions and reparse-point checks. `.` means workspace root.
- `python_environment.project_path` is relative to workspace root. `environment_path` (or legacy `path`) and its `working_directory` are relative to that explicit project root; the default environment is `.venv` and default cwd is the project root.
- Selecting a Python project updates its displayed execution coordinates, but never changes the base of file tools or public process paths. A child process cannot change subsequent resolution.
- Missing cwd diagnostics include the input, base, resolved path and reason. No path is silently rewritten.

## Context and diagnostics

The agent retains the most recent four tool turns. Older assistant messages and tool results are removed together; up to 40 compact outcome records retain status, target, resolved path, cwd and exit code. This bounded summary does not preserve file contents or full output. The JSONL retains the detailed trace separately. Context composition records serialized JSON character counts by component, not exact model tokens: chat templates and special tokens are applied by the server. Server-reported prompt/completion usage remains the authoritative total.
