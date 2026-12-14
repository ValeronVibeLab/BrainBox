# BrainBox Core 0.3.1-beta — third-party notices and distribution review

This inventory describes components in the Windows x64 candidate. License
texts are retained in the package where applicable. It is an engineering
inventory, not legal advice. The release is **not cleared for public
distribution** while the Lira model rights remain unresolved.

## BrainBox code and the Piper process boundary

- BrainBox C# application: Apache License 2.0; see `LICENSE`.
- `VoiceRuntime/server.py`: explicitly marked `SPDX-License-Identifier:
  GPL-3.0-or-later`. It is BrainBox's Python HTTP adapter and imports Piper in
  that Python process; its source is provided in `BrainBox-ThirdParty-Sources.zip`.
- Piper 1.8.0 and its eSpeak bridge are GPL-3.0-or-later. The eSpeak bridge is
  statically linked to eSpeak NG inside Piper's `espeakbridge.pyd`; it is not
  merely an unrelated DLL alongside BrainBox.
- The C# application launches the separate Python/Piper process and exchanges
  synthesis requests and audio over localhost HTTP. GNU's GPL FAQ says sockets
  are normally a communication mechanism between separate programs, while
  sufficiently intimate semantics may still make a combined program. This
  arrangement supports keeping the independently licensed C# source under
  Apache-2.0, but that conclusion depends on the actual distribution and is not
  a legal guarantee. No project-wide license change is made here. The adapter
  remains GPL-3.0-or-later.

## Components shipped or referenced

| Component | Version / revision | License or status | Package evidence / notice |
| --- | --- | --- | --- |
| llama.cpp and ggml | `0.9.0-dev`, build 12211, commit `7d7f02875` | MIT | `licenses/llama.cpp-MIT.txt` |
| whisper.cpp | `1.9.5` | MIT | `licenses/whisper.cpp-MIT.txt` |
| OpenAI Whisper base weights (`ggml-base.bin`) | Whisper `base` model, converted for whisper.cpp | MIT, per OpenAI Whisper project license | `licenses/OpenAI-Whisper-MIT.txt` |
| Piper (`piper-tts`) | `1.8.0` | GPL-3.0-or-later | Package metadata and `VoiceRuntime/.../piper_tts-1.8.0.dist-info/licenses/COPYING`; corresponding source in the separate sources archive |
| eSpeak NG + `espeakbridge` | eSpeak commit `724808c5a83f9ef95fdd0db886ba7ba537ff224a`, pinned by Piper 1.8.0 | GPL-3.0-or-later, with upstream file-level notices preserved | `COPYING` and source tree in the separate sources archive; bundled extension verified byte-for-byte against the official PyPI Piper 1.8.0 Windows wheel |
| eSpeak Unicode character data tables | UCD-derived tables included in the eSpeak bridge/data | Unicode Data Files and Software Terms; not covered solely by eSpeak's GPL | The complete upstream `COPYING.UCD` notice is included as `licenses/eSpeak-COPYING.UCD.txt` and in the corresponding source archive. |
| eSpeak upstream file-level supplemental notices | Sources in the pinned eSpeak tree contain additional Apache-2.0 and BSD-2-Clause notices | These terms apply to individual upstream components identified in that tree, where included | Both upstream texts are retained in the source archive and copied to `licenses/eSpeak-COPYING.APACHE.txt` and `licenses/eSpeak-COPYING.BSD2.txt`. |
| Piper Hebrew/Tashkeel code | included in Piper 1.8.0 wheel | MIT | Per-component `LICENSE` files retained in Piper source and package |
| Nakdimon Hebrew diacritizer ONNX | bundled in Piper's Hebrew package; <https://github.com/elazarg/nakdimon> | MIT per upstream repository | License text retained as `piper/hebrew/LICENSE` |
| libtashkeel Arabic diacritizer ONNX | bundled in Piper's Tashkeel package; <https://github.com/mush42/libtashkeel> | MIT per upstream repository | License text retained as `piper/tashkeel/LICENSE` |
| Piper g2pW-derived code | included in Piper 1.8.0 wheel | Apache-2.0 | `licenses/LICENSE.g2pW-Apache-2.0` retained in Piper package and source |
| Python runtime | `3.14.7` (candidate build) | PSF-2.0 and included notices | `VoiceRuntime/runtime/LICENSE.txt` |
| ONNX Runtime | `1.32.0` CPU | MIT | `VoiceRuntime/runtime/Lib/site-packages/onnxruntime/LICENSE` and `ThirdPartyNotices.txt` |
| NumPy | `2.5.4` | BSD-3-Clause plus 0BSD, MIT, Zlib, CC0 components | NumPy `dist-info/licenses/` retained in runtime |
| FlatBuffers | `25.12.19` | Apache-2.0 | Package `dist-info/licenses/` retained in runtime |
| packaging | `26.3` | Apache-2.0 OR BSD-2-Clause | Both license texts retained in `dist-info/licenses/` |
| pathvalidate | `3.3.1` | MIT | Package `dist-info/licenses/` retained in runtime |
| protobuf | `7.36.2` | BSD-3-Clause | Package `dist-info/LICENSE` retained in runtime |
| NAudio family | `2.2.1` | MIT | `licenses/NAudio-MIT.txt` |
| Emoji.Wpf | `0.3.4` | WTFPL 2.0 | `licenses/WTFPL-2.0.txt`; includes runtime dependency Stfu 0.1.1 under WTFPL |
| Microsoft .NET / Windows Desktop runtime | `10.0.12`, self-contained | Microsoft .NET license and third-party notices | `licenses/dotnet-LICENSE.txt`, `licenses/dotnet-ThirdPartyNotices.txt`; includes WPF Typography assemblies |
| CPython Microsoft runtime code | `vcruntime140.dll` and `vcruntime140_1.dll`, `14.51.36247.0`, copied from the CPython `3.14.7` runtime input by `Build-LiraRuntime.ps1` | CPython's Windows `LICENSE.txt` includes additional conditions for Microsoft Distributable Code | The complete Python license is retained at `VoiceRuntime/runtime/LICENSE.txt`; this license states the CPython Windows binary redistribution conditions. |
| NumPy system runtime dependency | NumPy `2.5.4` extensions are patched during packaging to import the standard `msvcp140.dll` name; the hash-suffixed copy from the official NumPy wheel is removed only after both patched imports and package metadata are verified | Requires Microsoft Visual C++ Redistributable x64 `14.40.33810` or newer; not bundled | `Packaging/Prepare-NumPySystemRuntime.ps1` verifies NumPy version, the original signed DLL hash/version, exact extension references, and the final removal. User-facing instructions and official installer link are in `CORE-0.3-README.md`. |
| .NET/WPF runtime compatibility DLL | `vcruntime140_cor3.dll`, `14.44.35211.0`, from .NET Windows Desktop Runtime `10.0.12` self-contained publish | Microsoft `.NET Library License`; [Microsoft's .NET Windows license inventory](https://github.com/dotnet/core/blob/main/license-information-windows.md) identifies this WPF binary as relicensed under that license | `licenses/dotnet-LICENSE.txt` and `licenses/dotnet-ThirdPartyNotices.txt`. This is not the separately downloadable VC++ Redistributable. |
| LLVM OpenMP runtime | bundled `libomp.dll` | LLVM license and applicable notices | `LICENSE-LLVM-OPENMP` |
| Inter font | bundled Regular/SemiBold/Bold | SIL Open Font License 1.1 | `Assets/Fonts/Inter-LICENSE.txt` |
| Source Sans 3 font | bundled Regular/SemiBold | SIL Open Font License 1.1 | `Assets/Fonts/SourceSans3-LICENSE.txt` |
| Lira Voice 70k ONNX model | `lira-v4-70000` | **No license identified; redistribution rights unconfirmed** | See `MODEL_CARD.md`; do not redistribute until cleared |
| Microsoft Visual C++ Redistributable installer | not bundled | Microsoft terms apply if installed separately | Official x64 download: <https://aka.ms/vc14/vc_redist.x64.exe> |

The self-contained .NET files are produced by `dotnet publish`; this package
copies the matching installed .NET `LICENSE.txt` and `ThirdPartyNotices.txt`
into `licenses/`. `Typography.GlyphLayout.dll` and `Typography.OpenFont.dll`
are part of the Windows Desktop runtime covered by those notices. Microsoft's
.NET Windows license inventory explicitly lists `vcruntime140_cor3.dll` under
the .NET Library License and notes that Microsoft relicensed it for .NET/WPF.

CPython's bundled `LICENSE.txt` contains additional conditions for Microsoft
Distributable Code used by the Windows build. The application now presents the
exact CPython license section at first launch, requires an explicit checkbox
acceptance, and stores the accepted terms version and UTC time under the current
user's `%LOCALAPPDATA%\LunaLocalLlm\microsoft-runtime-terms.json`. Declining or
failing to display the bundled terms prevents startup. The full `LICENSE.txt`
remains in the package. This implements the end-user agreement step stated by
that CPython license; it is not a legal opinion about other distribution duties.

NumPy's official Windows wheel included a Microsoft-signed `msvcp140` binary
under a hash-suffixed name. In the candidate runtime, exactly two NumPy
extensions referenced that private name. A controlled packaging step changes
those import strings to the standard `msvcp140.dll`, updates NumPy `RECORD`,
then removes the hash-named DLL. This was verified in an isolated runtime copy
on Windows with Microsoft VC Runtime `14.44.35211.0`: NumPy `2.5.4`, ONNX
Runtime `1.32.0`, Piper imports, and a real Lira synthesis request returned HTTP
200 with a valid non-empty WAV. The packaging step fails closed if the wheel,
DLL hash/version, target extension names, or exact reference counts differ.
This verifies the approach on the development host, not on clean Windows.
Require the official Microsoft Visual C++ Redistributable x64 `14.40.33810` or
newer; BrainBox checks the system DLL version at startup and shows the official
download URL if it is missing or too old. The installer remains unbundled.

## Piper/eSpeak source and build correspondence

The candidate's `espeakbridge.pyd` SHA-256 was compared to the same entry in
the official PyPI `piper-tts 1.8.0` Windows x64 wheel and matched exactly:
`29631A68CF69727DF76071561C9D839DFD05AE326E7F4ED01AE4A69D03F63429`. The
wheel SHA-256 is
`5da9bfdb05dfe15da3536859d422e605483ffa6d2b3ec2c5b9593bae6b5aa6a4`. Piper's
tagged CMake file pins eSpeak NG to commit `724808c` (full commit above).
Upstream source was not modified; the source archive also includes the
BrainBox adapter, notices, and build notes.

GPL corresponding-source compliance is addressed for Piper/eSpeak in the
separate source archive for this candidate. This does not resolve Lira model
rights or determine the overall application-work boundary.

## Microsoft Visual C++ Redistributable

The standalone `VC_redist.x64.exe` installer has been removed from the
packaging script and is not to be included in the release ZIP. If a Windows
computer reports a missing VC++ runtime, users can obtain Microsoft's
official x64 installer from <https://aka.ms/vc14/vc_redist.x64.exe> and accept
Microsoft's applicable terms themselves. The .NET runtime DLLs are a separate
self-contained .NET deployment and their notices are included as listed above.

## Open distribution blockers

1. Obtain written authorization/license and provenance for the upstream
   `ru_RU-irina-medium` checkpoint and its RHVoice/Lessac training lineage.
2. Confirm ownership, speaker consent, and redistribution rights for every
   recording used in the Lira fine-tuning corpus.
3. Have the Apache-2.0 application / GPL-3.0-or-later adapter and Piper
   aggregation assessment reviewed for the intended public distribution.
4. Test the final package on a clean Windows x64 computer; that remains a
   separate release-quality check.
