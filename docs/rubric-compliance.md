# Rubric compliance (professor's 12 criteria)

Status: **P** planned · **I** implemented · **T** tested · **E** evidence collected. Updated at the end of every stage.

Last update: Stage 0b (2026-12-07).

| # | Criterion | Implementation | Test | Evidence | P | I | T | E |
|---|---|---|---|---|---|---|---|---|
| 1 | 3D environment | Warehouse: walls, floor markings, shelf racks, packages, zones, robot, pallets, patrol robots; Demo scene | Play mode with no errors; inspect from 4 angles | Screenshots, video | ✅ | ☐ | ☐ | ☐ |
| 2 | Complexity | Two-phase task, 3 stations, 3 layouts + 1 held back, obstacles, moving robots, 5 levels | Per-level evaluation; held-back layout | Level table, evaluation CSVs | ✅ | ☐ | ☐ | ☐ |
| 3 | Parallel environments | `AreaGridSpawner` via `--num-areas`; `--num-envs` with a build | Benchmark; per-area episode logs | Benchmark table, screenshots, logs | ✅ | ◐ | ◐ | ◐ |
| 4 | Moving + random components | Patrol robots; random start, package, station, obstacles, layout | 500-episode reset test | Reset log, screenshot grid | ✅ | ☐ | ☐ | ☐ |
| 5 | Sensors | 21-ray 360° `RayPerceptionSensor3D`, 5 tags, 2 stacked frames | Coverage test, observation size check | Ray screenshots, coverage table | ✅ | ☐ | ☐ | ☐ |
| 6 | Continuous actions | 3 continuous / 0 discrete | Behaviour Parameters, logged actions | Inspector screenshot | ✅ | ☐ | ☐ | ☐ |
| 7 | 3+ action dimensions | Forward, strafe, rotate → Rigidbody | Keyboard test isolating each action | Clip, notes | ✅ | ☐ | ☐ | ☐ |
| 8 | TensorBoard | Standard graphs + `Warehouse/*` custom statistics | Custom statistics visible | Screenshots, CSV exports | ✅ | ◐ | ◐ | ◐ |
| 9 | Own YAML | `config/E0_baseline.yaml` with documented reasoning | Training runs; `configuration.yaml` matches | Configs, `ppo-params.md` | ✅ | ☐ | ☐ | ☐ |
| 10 | Hyperparameter experiments | E0–E3 (+E4/E5), one change each, multiple seeds where affordable | Same evaluation set for all | Comparison table, TensorBoard overlays | ✅ | ☐ | ☐ | ☐ |
| 11 | Individual work | Small modular scripts, understanding checks | Your answers, quiz | Git history, notes | ✅ | ☐ | ☐ | ☐ |
| 12 | GitHub | Commit every stage; README | `git log` | Repo (published only with your approval) | ✅ | ◐ | ◐ | ◐ |

◐ = toolchain only (Stage 0b smoke test), not yet the warehouse project:
- **3:** `AreaGridSpawner` created 2 and then 4 independent areas from `--num-areas` (player log `numAreas=2`/`numAreas=4`; TensorBoard `Areas/Count = 2`). Not yet benchmarked; warehouse areas not built.
- **8:** TensorBoard 2.20.0 serves; smoke-test run shows 12 scalar graphs including the custom `Smoke/Success` and `Areas/Count`.
- **12:** Local git repository with the first commit; not yet published to GitHub.
