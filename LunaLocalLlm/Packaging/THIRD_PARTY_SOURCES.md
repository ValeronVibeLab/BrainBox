# BrainBox-ThirdParty-Sources.zip

The companion source archive contains:

- Piper `v1.8.0`, source commit
  `639388b6317fc4731e91d53da42aea68fd4166ff` from the official
  `OHF-Voice/piper1-gpl` repository.
- eSpeak NG commit `724808c5a83f9ef95fdd0db886ba7ba537ff224a`, the revision
  pinned by Piper 1.8.0's `CMakeLists.txt`, from the official
  `espeak-ng/espeak-ng` repository.
- BrainBox's `VoiceRuntime/server.py` adapter (GPL-3.0-or-later).
- The optional upstream Piper package assets (Nakdimon ONNX, libtashkeel ONNX,
  and Piper test fixture) are retained from the tagged source tree with their
  upstream license/source-pointer files. They are not the Lira voice model.
- Unmodified upstream license/copyright notices, this project's
  `THIRD_PARTY_NOTICES.md`, `MODEL_CARD.md`, and these source/build notes.

## Build notes

Piper 1.8.0 builds its `espeakbridge` extension against eSpeak NG and bundles
the corresponding `espeak-ng-data`. The tagged Piper CMake file pins eSpeak NG
to the commit above and builds it statically into the Python extension. Its
source build uses Python development headers, CMake `>=3.26,<4`, Ninja `<2`,
`scikit-build<1`, `setuptools`, `wheel`, and a C/C++ toolchain supported by the
tagged build scripts. Preserve the upstream CMake options and all source-tree
license files. The ordinary upstream build fetches the pinned eSpeak source;
the copy in this archive is provided to make the exact source available for
review and rebuild. Build outputs are toolchain-dependent and are
not claimed to be bit-identical to the PyPI wheel.

From a developer command prompt with the required build tools installed:

```powershell
python -m pip install --upgrade pip
python -m pip install "scikit-build<1" "cmake>=3.26,<4" "ninja<2" setuptools wheel
python -m pip wheel . --no-deps --wheel-dir .\dist
```

Run the command from the extracted `piper1-gpl` source directory. Verify that
the build log fetches exactly eSpeak revision
`724808c5a83f9ef95fdd0db886ba7ba537ff224a`; do not accept a floating branch
revision. The packaged Windows extension came from the official PyPI wheel,
whose archive hash and exact extension hash are recorded in
`THIRD_PARTY_NOTICES.md`.

The Lira model and its source training audio corpus are deliberately not
included in this archive. The model license and redistribution rights are not
known; see `MODEL_CARD.md`. The release application package contains the ONNX
model, but does not contain its training corpus.
