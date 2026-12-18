# Testing

Run the maintained regression suites:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\LunaLocalLlm\Packaging\Test-BrainBoxCore.ps1
```

The statistics suite checks process diagnostics and text handling. The Context Inspector suite checks GGUF planning, virtual-environment exclusions, 26 exposed tools, full history, analysis modules, cancellation and exact request snapshots. The standalone `BrainBox.Tests` and `BrainBox.UiSmoke.Tests` source projects still reference types removed before 0.4.2-beta; they currently fail to compile and are retained as historical test material. They are not silently reported as passing.

For a packaging smoke check, start the new EXE from its own folder, confirm that a BrainBox window opens, then close only that process. Do not use the installed application on D: for this check. First-run acceptance and a real-model run require separate user testing.
