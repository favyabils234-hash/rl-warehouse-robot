# Stage 0b evidence: toolchain verification (2026-12-07)

| Check | Result | File |
|---|---|---|
| ML-Agents 4.2.0 compiles in Unity 6000.6.3f1 | 0 compiler errors, 0 C# warnings; resolved ml-agents 4.2.0 + ai.inference 2.6.1 | `unity-compile-summary.txt` |
| macOS player build | Succeeded, arm64, 91 MB, 0 errors (345 Inference Engine shader warnings) | `unity-build-summary.txt` |
| Python ↔ Unity connection | "Connected to Unity environment with package version 4.2.0 and communication version 1.5.0" | `smoke-trainer.log` |
| `--num-areas 2` | Player: `[AreaGridSpawner] trainerConnected=True numAreas=2`; TensorBoard `Areas/Count = 2` | `smoke-player.log` |
| Training loop + export | 6000 steps in 17 s; `Smoke.onnx` exported | `smoke-trainer.log`, `results/S0_smoke_connection/` |
| TensorBoard data | 12 scalar tags incl. custom `Smoke/Success`, `Areas/Count` | `results/S0_smoke_connection/Smoke/events.out.tfevents.*` |
| `--initialize-from` (+ `--num-areas 4`) | "Initializing from results/S0_smoke_connection/Smoke/checkpoint.pt"; `numAreas=4` | `smoke-trainer-initfrom.log`, `smoke-player-initfrom.log` |
| TensorBoard viewer | `tensorboard --version` = 2.20.0; server returned HTTP 200 | (command output, see report) |

The smoke task is deliberately tiny and short (6000 steps). Its rewards are **not** a learning result and must not be presented as one.

**Privacy redaction (before committing):** in the smoke-test outputs, the absolute home-folder path was replaced with `~` (`configuration.yaml`, `timers.json`, copied logs), and the computer name in TensorBoard event file names was replaced with `host`. TensorBoard reads any file named `events.out.tfevents.*`, so the data is unchanged.
