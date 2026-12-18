# Architecture

`LunaLocalLlm` is the WPF application. `HybridModelEngine` and `LlamaServer` handle model requests. `LaboratoryAgent` executes development tool calls. `AgentModuleSettings` selects independent initial analysis, periodic analysis, task observation, truncated-call recovery and evidence observation. `ReflectivePlan` manages planning when enabled. `AgentHistoryArchive` preserves full task history. `ContextInspector` records actual requests and responses. `TtsService` uses the Piper-based `VoiceRuntime`; `WhisperService` uses `WhisperRuntime`.

The default 0.4.2-beta configuration uses Full History, with both analysis switches off, a stored analysis interval of 10 tool groups, task observation and truncated-call recovery off, evidence observation and Context Inspector on. The tool handlers, memory modes and modules remain in source even where a setting disables them. See `LunaLocalLlm/AgentModuleSettings.cs`, `Laboratory.cs`, `MemoryModuleOptions.cs` and `ReflectivePlan.cs` for the owning implementation.

No current C# path starts `TtsRuntime` or Silero. The old runtime is retained in Git history at `3e558fd3` and in older worktrees; it was removed from the active branch after the clean Core build passed.
