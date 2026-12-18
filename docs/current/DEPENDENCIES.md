# Dependencies

`ValeronVibeLab/Dependencies/BrainBox` contains staged runtime components for local builds. `llama/` has the GGUF engine binaries. `VoiceRuntime/` contains the bundled Python runtime, Piper adapter and Lira model. `WhisperRuntime/` contains whisper.cpp and its base model. The files came from the published 0.4.2-beta folder. Their hashes are recorded in `MANIFEST.sha256`; representative files were compared against the published folder after copying.

The repository includes `LICENSE`, third-party notices, `MODEL_CARD.md`, voice licenses and native license texts under `LunaLocalLlm/Packaging`. `Releases/BrainBox-ThirdParty-Sources-0.4.0-beta.zip` retains the Piper and pinned eSpeak source archive. The current local dependency bundle does not yet include complete, pinned source archives and build recipes for llama.cpp and whisper.cpp. Rebuilding every native binary from source is therefore not verified. The BrainBox packaging build is reproducible with the prepared binaries.

Keep the dependency bundle private to the development machine until source and redistribution checks are completed. Do not put user profiles, GGUF models, keys or diagnostic logs in it.
