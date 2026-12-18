# Reproducible Core build

Requirements: Windows x64, .NET 10 SDK, PowerShell, and the prepared local dependency bundle at `ValeronVibeLab/Dependencies/BrainBox`. This dependency bundle is deliberately outside Git. It was copied from the published 0.4.2-beta folder and has `MANIFEST.sha256`. Do not substitute binaries from `bin`.

From the repository root:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\LunaLocalLlm\Packaging\Build-BrainBoxCore.ps1
```

The script reads the version from `LunaLocalLlm.csproj`, validates llama.cpp, VoiceRuntime, WhisperRuntime and required notices, and refuses an existing output path. The default output is `LunaLocalLlm/artifacts/BrainBox-Core-<version>-win-x64`. `-DependencyRoot` and `-OutputPath` allow an independent clone or a shorter output path. The source `bin` and `obj` directories may be absent before the build.

The script publishes the .NET application, copies the verified runtime components, validates NumPy and Whisper, checks for private data and legacy Silero payloads, and writes `BUILD-INFO.txt`. A successful clean build is required before packaging. The packaging script uses Windows `tar.exe` to handle long paths inside the Python runtime.
