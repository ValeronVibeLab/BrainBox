# Lira Voice 70k — model card (factual draft)

## Identity

- Display name: **Lira Voice 70k**
- Artifact: `lira-v4-70000.onnx` plus `lira-v4-70000.onnx.json`
- Type: single-speaker Russian Piper/VITS speech synthesis model, exported to ONNX
- Sample rate: 22,050 Hz (from the packaged Piper configuration)
- Model SHA-256: `f643559aabacfba8fd9339c8b27983c9cebaacac56cf3b2a7d7671e123ec4120`
- Configuration SHA-256: `be53b1ffad293c979818a8e7a96e42e56b243a2e075689eca877e8feed2fc138`

## Training lineage documented in Lira Voice Studio

The 70,000-step continuation is recorded as starting from checkpoint
`epoch=4139-step=929464.ckpt`, SHA-256
`8a8e1d945bee6c2a7050dd99c3bca24cae4b02adb0d120a135d220079e78601d`. The
training notebook records the checkpoint source as the `ru_RU-irina-medium`
checkpoint in `rhasspy/piper-checkpoints`. Local training notes identify the
Piper code revision used for that checkpoint as
`rhasspy/piper@73c04d81d5590ecc46e522de3601ce7fb29fc2be`.

The upstream `irina (medium)` model card identifies RHVoice as the dataset
source, states `License: Unknown`, and says the model was fine-tuned from the
U.S. English Lessac medium voice. The upstream card does not provide a grant
for this derived checkpoint or for Lira Voice 70k. Piper's licensing notes
also warn that the Lessac/Blizzard 2013 source data carries research-only
language; whether those conditions apply to fine-tunes is not established by
the available records.

Lira Voice Studio records later fine-tuning on the project corpus
`lira-piper-corpus-v4-loudness-v2`: 881 accepted segments, split into 834
training and 47 validation segments, about 69 minutes 39 seconds. The local
records do not establish the copyright owner, speaker consent, redistribution
permission, or license for every recording in that corpus. No such permission
is inferred here.
The source training audio corpus is not included in the BrainBox distribution
or the Piper/eSpeak corresponding-source archive.

## Intended use and limitations

The model is used locally by BrainBox through Piper for Russian speech
synthesis. It can mispronounce words, names, stress, numbers, and punctuation;
its internal listening checks are not a standardized quality or safety
evaluation. No claim is made about speaker identity or similarity beyond the
project's voice name.

## Rights and distribution status

**Model license: not identified in the available records. Redistribution
rights: not confirmed.** This card does not assign a license and is not a
permission grant. The upstream base voice card reports an unknown dataset
license, and rights for the additional training corpus are not documented in
the material reviewed. Do not redistribute the ONNX model or bundle it in a
public BrainBox release until the relevant rightsholders and training-data
permissions have been confirmed in writing.

## Sources

- Lira Voice Studio training history and export metadata in the private
  development workspace (not redistributed with this card).
- Upstream Piper Irina model card:
  <https://github.com/rhasspy/piper-samples/blob/master/samples/ru/ru_RU/irina/medium/MODEL_CARD>
- Upstream Piper voice licensing explanation:
  <https://github.com/OHF-Voice/piper1-gpl/blob/main/docs/LICENSING.md>
