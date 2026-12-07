# Software setup (verified in Stage 0b)

Machine: Apple M2 Pro, 16 GB RAM, macOS 26.3. All results below were produced on this machine on 2026-12-07.

## Verified versions

| Component | Version | Why this version |
|---|---|---|
| Unity Editor | 6000.6.3f1 | Already installed. ML-Agents 4.2.0 requires Unity ≥ 6000.0. Compiles with 0 errors (Stage 0b). |
| `com.unity.ml-agents` | 4.2.0 (registry SHA-1 `19b38b57…`) | Latest release (2026-10-30). Built by Unity from commit `82ce499` (recorded in the registry's package.json). |
| `com.unity.ai.inference` | 2.6.1 | Pulled in automatically by ML-Agents 4.2.0 (runs trained `.onnx` models in Unity). |
| Communication API | 1.5.0 (Unity and Python) | Must match on both sides for Unity ↔ Python to connect. |
| Miniforge | 26.9.4-2 (SHA-256 verified) | conda for Apple Silicon, conda-forge channel. |
| Python | 3.10.12 (conda-forge, arm64) | ML-Agents requires 3.10.1–3.10.12. |
| `mlagents`, `mlagents_envs` | 1.2.0.dev0 from `Unity-Technologies/ml-agents` @ `82ce4998f18bbe05eb3de834cace09fc6564ba8e` (branch `release/4.2.0`) | Same release as the Unity package. See "Why not PyPI" below. |
| torch | 2.2.2 | ML-Agents calls `torch.load(path)` without `weights_only`; PyTorch ≥ 2.6 changed that default, which risks breaking `--initialize-from`. |
| grpcio | 1.53.2 | Highest version allowed by ML-Agents 4.2.0 with an Apple Silicon build. |
| protobuf | 3.20.3 | ML-Agents requires < 3.21. |
| tensorboard | 2.20.0 | 2.21 requires protobuf ≥ 6 (conflicts with ML-Agents). |
| setuptools | 81.0.0 | TensorBoard 2.20 imports `pkg_resources`, which setuptools removed in 82.0.0. |
| numpy / onnx | 1.23.5 / 1.15.0 | Exact ML-Agents requirements. |

TensorFlow is **not** installed and not needed: ML-Agents writes TensorBoard logs through `torch.utils.tensorboard`.

Full list: [`env/requirements-lock.txt`](../env/requirements-lock.txt). Pins: [`env/constraints.txt`](../env/constraints.txt).

## Why not `pip install mlagents==1.1.0` (PyPI)?
`mlagents 1.1.0` requires `grpcio <= 1.48.2` and `tensorboard >= 2.14`, and every TensorBoard 2.14–2.20 requires `grpcio >= 1.48.2`. Only grpcio 1.48.2 fits both, and it has no Apple Silicon build for Python 3.10 on PyPI or conda-forge. The `release/4.2.0` source allows `grpcio <= 1.53.2`, and 1.53.2 has an Apple Silicon build.

## Reproduce the environment
```bash
# 1. Miniforge (Apple Silicon)
curl -LO https://github.com/conda-forge/miniforge/releases/download/26.9.4-2/Miniforge3-MacOSX-arm64.sh
bash Miniforge3-MacOSX-arm64.sh -b -p ~/miniforge3
~/miniforge3/bin/conda init zsh        # then open a new terminal

# 2. Python environment
conda create -n mlagents python=3.10.12 -y
conda activate mlagents

# 3. ML-Agents source at the pinned commit (only the two Python folders)
git clone --filter=blob:none --no-checkout --sparse https://github.com/Unity-Technologies/ml-agents.git ~/Projects/ml-agents-release-4.2.0
cd ~/Projects/ml-agents-release-4.2.0
git sparse-checkout set ml-agents ml-agents-envs
git checkout 82ce4998f18bbe05eb3de834cace09fc6564ba8e

# 4. Pinned packages, then ML-Agents (run from the ml-agents clone; CONSTRAINTS = path to env/constraints.txt in this repo)
pip install -c "$CONSTRAINTS" torch==2.2.2 grpcio==1.53.2 protobuf==3.20.3 tensorboard==2.20.0 numpy==1.23.5 onnx==1.15.0 setuptools==81.0.0
pip install -c "$CONSTRAINTS" ./ml-agents-envs ./ml-agents

# 5. Check
mlagents-learn --help
tensorboard --version
```
Unity: open `unity/WarehouseRobot` with Unity 6000.6.3f1; the ML-Agents package is listed in `Packages/manifest.json` and installs automatically.

## Known, harmless messages
- `pip check`: "grpcio 1.53.2 is not supported on this platform". The grpcio universal2 wheel's internal metadata is mislabelled `x86_64`; its compiled library contains a native arm64 slice and imports correctly (see `problem-log.md`, P2).
- TensorBoard: "TensorFlow installation not found - running with reduced feature set" and a `pkg_resources` deprecation warning.
- Unity build: about 345 shader warnings from the Inference Engine's convolution compute shaders (not used by our network).
