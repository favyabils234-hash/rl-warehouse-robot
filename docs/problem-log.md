# Problem log

Every problem we hit, what caused it and how it was resolved. Useful for the defence ("what went wrong and how did you fix it?").

| # | Stage | Problem | Cause | Resolution | Status |
|---|---|---|---|---|---|
| P1 | 0 (planning) | Planned pins `mlagents==1.1.0` + `grpcio==1.47.5` + `tensorboard==2.20.0` could not be installed together (`pip` dry run: `ResolutionImpossible`). | `mlagents 1.1.0` needs grpcio ≤ 1.48.2; TensorBoard ≥ 2.14 needs grpcio ≥ 1.48.2; grpcio 1.48.2 has no Apple Silicon build. | Install ML-Agents Python from the official `release/4.2.0` source (allows grpcio 1.53.2, which has an arm64 build). Verified by a full dry run before installing. | Resolved |
| P2 | 0b | `pip check`: "grpcio 1.53.2 is not supported on this platform". | grpcio's universal2 wheel has a wrong tag (`macosx_12_0_x86_64`) in its internal WHEEL metadata. | Diagnosed, not changed: the compiled library contains arm64 (`lipo -archs` → `x86_64 arm64`) and `import grpc` works; no dependency conflicts reported. | Accepted (harmless) |
| P3 | 0b | `tensorboard --version` crashed: `ModuleNotFoundError: No module named 'pkg_resources'`. | conda installed setuptools 84.0.0 with Python; `pkg_resources` was removed in setuptools 82.0.0, but TensorBoard 2.20 still imports it. | With approval, pinned `setuptools==81.0.0` in the `mlagents` environment. TensorBoard then started and served HTTP 200. | Resolved |
| P4 | 0b | Unity build reported 345 warnings. | All are shader-compiler warnings from the Inference Engine's convolution compute shaders. | No action: our network has no convolution layers, and there are 0 errors. | Accepted (harmless) |
| P5 | 0b, 1 | One `ArgumentOutOfRangeException` logged in Play mode from `UnityEditor.Search.SearchDatabase` (Unity's Search indexer). | Unity 6000.6 editor bug at startup; not project or ML-Agents code. | No action. The Stage 1 Play-mode test lists such editor-internal errors separately and still fails on any error from project/ML-Agents code. | Accepted (harmless) |
| P6 | 1 | Station letters A/B/C and the START label were drawn through shelves and walls. | Unity's built-in font material uses `ZTest Always` (always on top). | Added `Shaders/TextDepthTested.shader` (font alpha × text colour, normal depth test) and used it for 3D text. Verified by re-rendered screenshots. | Resolved |
