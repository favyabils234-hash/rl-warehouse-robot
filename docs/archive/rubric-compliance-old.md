# Rubric compliance (professor's 12 criteria)

Status: **P** planned · **I** implemented · **T** tested · **E** evidence collected. Updated at the end of every stage.

Last update: Stage 7 (2026-12-07).

| # | Criterion | Implementation | Test | Evidence | P | I | T | E |
|---|---|---|---|---|---|---|---|---|
| 1 | 3D environment | Warehouse: walls, floor markings, shelf racks, packages, zones, robot, pallets, patrol robots; Demo scene | Play mode with no errors; inspect from 4 angles | Screenshots, video | ✅ | ◐ | ◐ | ◐ |
| 2 | Complexity | Two-phase task, 3 stations, 3 layouts + 1 held back, obstacles, moving robots, 5 levels | Per-level evaluation; held-back layout | Level table, evaluation CSVs | ✅ | ◐ | ◐ | ◐ |
| 3 | Parallel environments | `AreaGridSpawner` via `--num-areas`; `--num-envs` with a build | Benchmark; per-area episode logs | Benchmark table, screenshots, logs | ✅ | ✅ | ✅ | ✅ |
| 4 | Moving + random components | Patrol robots; random start, package, station, obstacles, layout | 500-episode reset test | Reset log, screenshot grid | ✅ | ◐ | ◐ | ◐ |
| 5 | Sensors | 21-ray 360° `RayPerceptionSensor3D`, 5 tags, 2 stacked frames | Coverage test, observation size check | Ray screenshots, coverage table | ✅ | ✅ | ✅ | ✅ |
| 6 | Continuous actions | 3 continuous / 0 discrete | Behaviour Parameters, logged actions | Inspector screenshot | ✅ | ✅ | ✅ | ◐ |
| 7 | 3+ action dimensions | Forward, strafe, rotate → Rigidbody | Keyboard test isolating each action | Clip, notes | ✅ | ✅ | ✅ | ◐ |
| 8 | TensorBoard | Standard graphs + `Warehouse/*` custom statistics | Custom statistics visible | Screenshots, CSV exports | ✅ | ✅ | ✅ | ◐ |
| 9 | Own YAML | `config/E0_baseline.yaml` with documented reasoning | Training runs; `configuration.yaml` matches | Configs, `ppo-params.md` | ✅ | ◐ | ◐ | ◐ |
| 10 | Hyperparameter experiments | E0–E3 (+E4/E5), one change each, multiple seeds where affordable | Same evaluation set for all | Comparison table, TensorBoard overlays | ✅ | ☐ | ☐ | ☐ |
| 11 | Individual work | Small modular scripts, understanding checks | Your answers, quiz | Git history, notes | ✅ | ☐ | ☐ | ☐ |
| 12 | GitHub | Commit every stage; README | `git log` | Repo (published only with your approval) | ✅ | ◐ | ◐ | ◐ |

◐ = partly done (what exists so far is listed below):
- **3:** `AreaGridSpawner` created 2 and then 4 independent areas from `--num-areas` (player log `numAreas=2`/`numAreas=4`; TensorBoard `Areas/Count = 2`). Not yet benchmarked; warehouse areas not built.
- **8:** TensorBoard 2.20.0 serves; smoke-test run shows 12 scalar graphs including the custom `Smoke/Success` and `Areas/Count`.
- **12:** Local git repository with the first commit; not yet published to GitHub.
- **1 (Stage 1):** warehouse room built: walls, floor markings, 6 racks with boxes, package, 3 coloured stations, start zone. Validated (35/35 checks) and rendered from 5 angles (`docs/evidence/stage1/`). Robot, static obstacles and moving robots still to come.
- **3 (Stage 1):** the warehouse area is self-contained; Play-mode test with 4 copies, 50 m apart, each with its own slots, no project errors.
- **5 (Stage 1):** the 5 sensor tags and the `Zones` layer (triggers excluded from rays) exist; every solid collider is tagged. The sensor itself is Stage 4.
- **2 (Stage 1):** aisle/cross-aisle layout with 12 reachable package slots and 3 stations (reachability test passed). Task logic is Stage 5.
- **6 (Stage 2):** `RobotMover` takes 3 continuous commands in [−1, 1]; measured proportional response (0.5 → 1.250 m/s) and clamping (+5 → 2.500 m/s). The ML-Agents action spec (3 continuous / 0 discrete) is set in Stage 3.
- **7 (Stage 2):** forward 2.500 m/s, strafe 1.500 m/s and turn 119.9 °/s each measured independently with no cross-effects; 23/23 checks (`docs/evidence/stage2/robot-mover-test.txt`). Video clip still to record (Stage 12).
- **6 (Stage 3):** Behavior Parameters set to 3 continuous / 0 discrete on every agent (integration test, 4 areas); trainer-exported ONNX has `continuous_actions` [batch, 3]. Inspector screenshot still to capture.
- **3 (Stage 3):** one shared `WarehouseRobot` policy trained (integration only, no rewards) from 4 areas in one build process (`--num-areas 4`) and from 2 processes × 2 areas (`--num-envs 2`); each agent tied to its own area, no cross-area interference (45/45 checks). Benchmark is Stage 6.
- **8 (Stage 3):** warehouse runs log the standard PPO graphs plus custom `Robot/PathLength` and `Areas/Count` (`docs/evidence/stage3/tensorboard-scalars-*.txt`). Rewards are 0 by design until Stage 5.
- **5 (Stage 4):** ray sensor implemented and tested (`SensorTests`: 21 evenly spaced rays, 147 × 2 = 294 values + 8 vector = 302; probe distances match geometry; coverage: patrol-robot proxy 4.5 m, pallet proxy 6.0 m, package 3.0 m from every angle). Trainer-exported ONNX inputs [batch, 294] and [batch, 8]. Ray screenshots and coverage table in `docs/evidence/stage4/`. To be re-checked with the real pallets (Stage 8) and patrol robots (Stage 9).
- **2 (Stage 5):** two-phase task works end to end: random package (12 slots) and station (3), collect then deliver, levels 0–2 (open room / racks). Scripted honest routes delivered 32/32 episodes; exploit tests in `docs/evidence/stage5/`.
- **4 (Stage 5):** random start position and heading, package slot and station every episode; 2400-reset test: 0 bad resets, even spread, seed-reproducible. Obstacles, layouts and patrol robots still to come (Stages 8–9).
- **8 (Stage 5):** 11 custom `Warehouse/*` statistics (success, pickup, collision, no-progress, timeout, out-of-bounds rates, wrong-station visits, path length, shaping reward, level, completion time) confirmed in TensorBoard event files of two trainer runs (`docs/evidence/stage5/tensorboard-*.txt`).
- **3 (Stage 6):** parallel benchmark (36 trainer runs): one process levels off at ≈ 760 steps/s (Python message decoding, P9); several processes scale to 2 727 steps/s with 6 processes × 8 areas = 48 robots (7.2× one area, ≈ 6 of 12 cores, ≈ 2.5 GB), chosen for all training (D30). Independence test with 12 areas (12/12 PASS: different episode ends, tasks and lengths per area; no robot leaves its area); process snapshot of 6 Unity players; trainer log with 6 connections into one shared policy; official `TrainingAreaReplicator` compared (same speed; stacks areas vertically). Evidence in `docs/evidence/stage6/`.
- **8 (Stage 7):** first real training runs. TensorBoard serves 23 graphs per run (standard PPO graphs, lesson number, 11 `Warehouse/*`); screenshots and CSV/SVG exports (`tools/export_tensorboard.py`) in `docs/evidence/stage7/`. Still to come: experiment comparison overlays (Stage 11).
- **9 (Stage 7):** own YAML `config/E0_baseline_draft.yaml` with every value explained in `docs/ppo-params.md` (defaults checked in the source); validated with ML-Agents' settings parser; used for two pilot runs (level 0: 100 % evaluation success; level 1: 100 %). Frozen as E0 in Stage 10.
