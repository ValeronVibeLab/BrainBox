# BrainBox Core 0.4.2-beta

Windows x64, portable. This release uses the modular agent with Full History, 26 development tools, Context Inspector, and independently configurable analysis and diagnostic modules.

The first-run Microsoft runtime terms window now keeps the application alive while the main window opens. This transition has been verified in code and by the Release build. Acceptance was not performed during the pre-release UI check, so the complete transition still needs an end-user check.

New installations start with initial and periodic analysis off, a periodic interval of 10 tool groups, task observation off, recovery from truncated tool calls off, evidence observation on, and Context Inspector on. The default local model settings are 32768 context tokens, 5280 maximum response tokens, temperature 0.7, Top P 0.95, Top K 40, Min P 0.05, repeat penalty 1.0, batch 2048, and microbatch 512. Full system access is off. Users select their model file and workspace after extracting the archive.

The ZIP contains no model, personal paths, chat history, API keys, working memory, or diagnostic logs. The Lira voice runtime is included. Automated regression and integration checks passed. A prior short real-model check confirmed one periodic plan revision, but the final release defaults have not been tested in a long autonomous run.

Redistribution rights for the included Lira Voice 70k model have not been independently confirmed. The project owner authorized publication with this uncertainty disclosed. The training corpus is not distributed.

The planned context optimizations are listed in BRAINBOX_NEXT_VERSION_RESEARCH.md. They are not part of this release.

Version 0.4.2-beta corrects the new-installation agent iteration limit to 0, matching the tested running configuration. Version 0.4.1-beta remains available for traceability.
