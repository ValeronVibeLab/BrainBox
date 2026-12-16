# Context Inspector

Experimental, local-only diagnostics for laboratory model calls. Enable **Context Inspector** in the Development panel before starting a task. It is off on every application start. Clear snapshots deletes the local inspector directory. Snapshots can contain private conversation and file content. Enable only when needed and review before sharing.

Files are under `%LOCALAPPDATA%\LunaLocalLlm\Diagnostics\ContextInspector\<run-session>\<request>\<step>-<turn>\`.
`history.json` contains source history, built context, accumulated agent messages, active messages and recorded removals. IDs track object identity within a run. `request.json` and `response.json` contain JSON and, when unmasked, the original UTF-8 body. SHA-256 and byte length refer to the original body. `transport.json` contains HTTP status, elapsed time and server-reported usage/timings when present. Headers are never captured. Common credential fields and patterns are masked; masking is best effort. Non-JSON bodies are omitted. Inspect files before sharing.

## Context flow

MainWindow calls BuildContextAsync with stored chat messages and global/chat instructions. Local mode counts message content with /tokenize, adding an estimated 16 tokens per message and reserving output plus 256 tokens. Cloud mode uses a 240,000-character limit. Both select recent history. Laboratory.RunAsync takes the first system message and last eight non-system messages, adds its existing safety/environment text, and drains queued user supplements before each step. Tool results and assistant calls are appended. After four tool turns older messages are removed and their bounded outcomes are included in a factual user-role summary (up to 40 entries of 500 characters). Existing recovery requests append an instruction to a temporary context. No compaction or prompt behavior is changed by the inspector.

The transport serializes each inspected request once and sends those same bytes. Responses are captured before tool argument parsing. Local server and OpenAI tool requests are covered; ordinary non-laboratory chat is outside this inspector. Session IDs identify an inspector run rather than a persistent chat ID. Diagnostic character counts are estimates, not model token counts. Server usage and timings are exact only as reported by the server.

The bundled llama-server build 12211 (7d7f02875) advertises --log-prompts-dir and --metrics. /apply-template and /tokenize respond on the running server; /slots is available, while /metrics returned 501 without --metrics. No server flags are changed. /apply-template output is a reconstruction unless captured directly from server prompt logging; it is not used as the actual prompt here. KV-cache reuse is only available when explicitly returned by the server; no inference is made from missing fields.

## Verification

The ContextInspector test runs the real laboratory loop against a scripted HTTP handler. It checks byte-equivalent request snapshots, response capture, tool failure, user supplement and compaction. Run `dotnet run --project LunaLocalLlm/Tests/ContextInspector/BrainBox.ContextInspector.Tests.csproj -c Release`. This is a deterministic integration test, not a live model quality test.
