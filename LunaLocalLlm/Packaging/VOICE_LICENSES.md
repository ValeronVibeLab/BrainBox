# Voice subsystem license summary

This file is a quick index. The detailed inventory is in
`THIRD_PARTY_NOTICES.md`; factual model lineage and open permissions are in
`MODEL_CARD.md`.

| Component | Pinned version | License / status |
| --- | --- | --- |
| Piper `piper-tts` | 1.8.0 | GPL-3.0-or-later |
| eSpeak NG + Piper `espeakbridge` | `724808c5a83f9ef95fdd0db886ba7ba537ff224a` | GPL-3.0-or-later; statically linked into the extension |
| BrainBox Python HTTP adapter | release source `VoiceRuntime/server.py` | SPDX GPL-3.0-or-later; included in corresponding source archive |
| Lira Voice 70k | `lira-v4-70000` | No model license identified; upstream checkpoint/dataset rights and training-corpus permissions are unconfirmed |
| Python runtime | 3.14.7 | Python Software Foundation license and runtime notices |
| ONNX Runtime | 1.32.0 CPU | MIT |
| Whisper.cpp / ggml-base | 1.9.5 / OpenAI Whisper base | MIT |

The official PyPI Windows x64 wheel for Piper 1.8.0 has SHA-256
`5da9bfdb05dfe15da3536859d422e605483ffa6d2b3ec2c5b9593bae6b5aa6a4`. The
candidate's `espeakbridge.pyd` matches the extension entry in that wheel
byte-for-byte (SHA-256
`29631A68CF69727DF76071561C9D839DFD05AE326E7F4ED01AE4A69D03F63429`). Piper's
tagged CMake configuration pins eSpeak NG to the commit shown above. The
matching source trees, including upstream notices and build instructions, are
provided in `BrainBox-ThirdParty-Sources.zip`.

The Apache-2.0 license remains on BrainBox's C# application. The separate
Python adapter is explicitly GPL-3.0-or-later and runs with Piper in its own
process; communication with the C# application uses localhost HTTP. This is a
fact about the implementation, not a definitive legal compatibility opinion.
See the process-boundary discussion in `THIRD_PARTY_NOTICES.md`. No license
change is made to BrainBox.

**Do not publish the voice model** until the upstream base checkpoint and all
training-data/speaker permissions have been verified. This summary does not
assign a license or grant rights to the model.
