# Testing

Run the maintained regression suites:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\LunaLocalLlm\Packaging\Test-BrainBoxCore.ps1
```

The statistics suite checks process diagnostics and text handling. The Context Inspector suite checks GGUF planning, virtual-environment exclusions, 26 exposed tools, full history, analysis modules, cancellation and exact request snapshots. `BrainBox.Tests` covers 60 current process, file, tool, voice and access cases. `BrainBox.UiSmoke.Tests` constructs the current context and agent-limits windows on STA. Old task-guard and seven-mode UI checks are preserved in `docs/history/tests`.

For a packaging smoke check, start the new EXE from its own folder, confirm that a BrainBox window opens, then close only that process. Do not use the installed application on D: for this check. First-run acceptance and a real-model run require separate user testing.
