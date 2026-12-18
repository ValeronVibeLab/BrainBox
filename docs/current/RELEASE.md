# Preparing a release

1. Start from a clean Git branch with a recorded commit. Verify the dependency manifest and all licenses.
2. Run `Test-BrainBoxCore.ps1`, then `Build-BrainBoxCore.ps1` to a new directory.
3. Inspect the built directory for `Profile`, model files, chat history, keys and logs. Verify `BUILD-INFO.txt`, `BRAINBOX_CORE_GUIDE.md`, `LICENSE`, `licenses`, `THIRD_PARTY_NOTICES.md`, `MODEL_CARD.md`, llama.cpp, VoiceRuntime and WhisperRuntime.
4. Package a verified folder with `Package-BrainBoxCore.ps1 -BuildPath <folder> -ArchivePath <new zip>`. It refuses an existing archive and writes a SHA-256 sidecar.
5. Test launch and compare the archive with the manifest. Publication and website updates are separate actions requiring explicit authorization.

The 0.4.2-beta release folder, ZIP and tag are immutable historical references. The included Lira model's redistribution rights remain an identified project issue in `MODEL_CARD.md`; this cleanup does not change that status.
