# Stage 7: First training (levels 0–1), evaluation and TensorBoard

**Goal:** write our own PPO configuration with a documented reason for every value, train the robot for the first time on levels 0 and 1, evaluate the trained models on a fixed task set, and check the TensorBoard graphs. Criteria advanced: 8 (TensorBoard) and 9 (own YAML).

**These are pilot runs**, not experiments. They use the draft E0 hyperparameters, one seed, and only the open-room levels. Their job is to show that the robot can learn the task, to measure how many steps each level needs, and to test the evaluation tools. The frozen E0 baseline and the experiments come in Stages 10–11.

## What was implemented
| File | Purpose |
|---|---|
| `config/E0_baseline_draft.yaml` (new) | Draft of the E0 baseline: hyperparameters, `max_steps` 10 M and a progress-based curriculum L0 → L1 → L2. Frozen in Stage 10. |
| `docs/ppo-params.md` (new) | Every value explained, with the ML-Agents default next to it (defaults checked in the installed `release/4.2.0` source). Criterion 9. |
| `config/stage7/S7_pilot_L0.yaml`, `S7_pilot_L1.yaml` (new) | Pilot runs: the E0 draft hyperparameters with a fixed `level` (0 or 1) and their own `max_steps`. |
| `Editor/PolicyEvaluation.cs` (new) | Runs a trained `.onnx` model in Unity on a **fixed evaluation set**: N tasks drawn once from a seeded generator for the chosen level, so every model meets exactly the same tasks. Tasks are handed to 8 parallel areas in order, and each task is recorded exactly once, whatever area runs it, so slow episodes still running at the end are not dropped. Mean (deterministic) actions by default. Writes `evaluation/<name>.csv` (one row per episode) and `<name>-summary.txt` (success rate with 95 % Wilson interval, outcomes, time to success, path length, return). |
| `tools/export_tensorboard.py` (new) | Exports all TensorBoard scalars of runs to CSV and draws SVG line charts: the backup for the defence planned in Stage 0 (section 12). |
| `.gitignore` | Ignores `Assets/_Project/Models/`, where the evaluator copies the model to import it. |

Nothing in the agent, environment or reward code changed in this stage.

### How to run
```bash
conda activate mlagents
# level 0, then level 1 starting from the level-0 model
mlagents-learn config/stage7/S7_pilot_L0.yaml --env builds/warehouse/WarehouseTraining.app \
  --num-envs 6 --num-areas 8 --no-graphics --run-id S7_pilot_L0 --seed 1
mlagents-learn config/stage7/S7_pilot_L1.yaml --env builds/warehouse/WarehouseTraining.app \
  --num-envs 6 --num-areas 8 --no-graphics --run-id S7_pilot_L1 --initialize-from S7_pilot_L0 --seed 1
# evaluation: 200 fixed tasks of level 1
Unity -batchmode -projectPath unity/WarehouseRobot -executeMethod PolicyEvaluation.RunBatch \
  -evalModel results/S7_pilot_L1/WarehouseRobot.onnx -evalName S7_L1model_on_L1 -evalLevel 1 -evalEpisodes 200
# TensorBoard, and the CSV/SVG backup
tensorboard --logdir results
python tools/export_tensorboard.py --out docs/evidence/stage7 --run results/S7_pilot_L0 --run results/S7_pilot_L1 \
  --tag "Environment/Cumulative Reward" --tag Warehouse/Success
```

## Training results (actual)
| Run | Level | Start | Steps | Wall-clock | First summary with success ≥ 90 % / ≥ 99 % | Final mean reward |
|---|---|---|---|---|---|---|
| `S7_pilot_L0` | 0: open room, reach the package | random weights | 2.0 M (full run) | 16.1 min | 240 k / 300 k steps | 1.084 |
| `S7_pilot_L1` | 1: open room, collect and deliver | `--initialize-from S7_pilot_L0` | 1.02 M of 4 M (stopped, see below) | 9.0 min | 20 k / 60 k steps | 3.185 |

**Level 0** learned from scratch. Mean reward rose from −0.70 (the random policy runs into the no-progress rule) to 0.93 at 300 k steps, and the success rate passed 99 % at 300 k. Episode length first rose from ≈ 69 to a peak of 194 decisions at 80 k steps, then fell to ≈ 32 decisions as the robot learned to drive straight to the package. No collision after 60 k steps and no no-progress ending after 360 k steps.

**Level 1** started at reward 3.13 and 99 % success within its first 60 k steps. The level-0 policy already does almost the whole task, because the goal observation (Stage 4) switches from the package to the assigned station at pickup: "drive to the goal" covers both phases. The reward then stayed flat at 3.18–3.19 from 0.2 M steps on, so the run was **stopped at 1.02 M of its 4 M steps** to save ≈ 25 minutes. A stopped run exports no final model, so the 1 M checkpoint (`WarehouseRobot-999996.onnx`) is the level-1 model; it is stored as `results/S7_pilot_L1/WarehouseRobot.onnx` with a note.

Curves (exported from the event files; full data in `scalars-*.csv`):

![Cumulative reward](../evidence/stage7/chart-Environment-Cumulative-Reward.svg)
![Success rate](../evidence/stage7/chart-Warehouse-Success.svg)

More charts: [episode length](../evidence/stage7/chart-Environment-Episode-Length.svg), [collision](../evidence/stage7/chart-Warehouse-Collision.svg), [no progress](../evidence/stage7/chart-Warehouse-NoProgress.svg), [completion time](../evidence/stage7/chart-Warehouse-CompletionTime.svg), [entropy](../evidence/stage7/chart-Policy-Entropy.svg), [value loss](../evidence/stage7/chart-Losses-Value-Loss.svg). Trainer logs: [L0](../evidence/stage7/trainer-S7_pilot_L0.log), [L1](../evidence/stage7/trainer-S7_pilot_L1.log).

## Evaluation results (actual)
Fixed set: 200 tasks per level (seed 12345), 8 parallel areas, deterministic (mean) actions. Same tasks for every model. Files: `evaluation/S7_*`.

| Model | Evaluated on | Success (95 % interval) | Collision | No progress | Mean time to success | Mean path | Mean return | Wrong-station visits / episode |
|---|---|---|---|---|---|---|---|---|
| Level-0 model | L0 | **200/200 = 100 %** (98.1–100) | 0 % | 0 % | 3.50 s | 9.1 m | 1.093 | – |
| Level-0 model | L1 | **200/200 = 100 %** (98.1–100) | 0 % | 0 % | 7.45 s | 19.6 m | 3.171 | 0.050 |
| Level-1 model | L1 | **200/200 = 100 %** (98.1–100) | 0 % | 0 % | 7.17 s | 19.2 m | 3.187 | 0.000 |
| Level-1 model | L0 | **200/200 = 100 %** (98.1–100) | 0 % | 0 % | 3.51 s | 9.1 m | 1.092 | – |
| Level-0 model | L2 (racks) | 0/200 = 0 % (0–1.9) | 100 % | 0 % | – | – | −0.227 | 0.000 |
| Level-1 model | L2 (racks) | 0/200 = 0 % (0–1.9) | 100 % | 0 % | – | – | −0.247 | 0.000 |

What this shows:
- Both models solve the open-room task completely. The robot drives at about 2.6 m/s average along its path (9.1 m in 3.5 s), close to its 2.5 m/s forward limit plus strafing.
- Level-1 training removed the occasional wrong-station visit (0.05 → 0 per episode) and made deliveries ≈ 4 % faster, without forgetting level 0.
- **With racks (level 2) both models fail completely**: every episode ends in a collision with a rack. 21–24 % still collect the package first, when it sits on a rack face the robot can approach directly. So level 2 really needs training; it is not solved by the open-room policy. That is Stage 8.
- **The evaluator is deterministic:** the level-0 evaluation was run twice; the two CSV files are byte-identical.
- The evaluator's first test, on the 250 k-step checkpoint of level 0: 92/100 success ([test_L0_ckpt250k-summary.txt](../../evaluation/test_L0_ckpt250k-summary.txt)). The same model with no network (keyboard heuristic, all zero) cannot succeed, so the model really drives the robot.

## TensorBoard check (criterion 8)
TensorBoard 2.20 served all **23 scalar graphs** for both pilot runs (`/data/plugin/scalars/tags`), including all 11 custom `Warehouse/*` statistics, `Areas/Count`, and `Environment/Lesson Number/level`. Screenshots taken with headless Chrome from the running TensorBoard:
- ![Standard graphs](../evidence/stage7/tensorboard-standard.png)
- ![Custom Warehouse graphs](../evidence/stage7/tensorboard-warehouse.png)

## Training budget, revised
Stage 6 measured 2 727 steps/s in 25-second benchmark runs and planned with 2 500 steps/s. The sustained rate in these real runs was lower: **≈ 2 050–2 100 steps/s** (L0: 2 M steps in 965 s; partly with an evaluation running at the same time). The new planning figure is **2 000 steps/s**:
- 10 M steps ≈ 83 min per run, still under the seed rule's 2-hour line, so **3 seeds per experiment stays**.
- E0–E3 × 3 seeds ≈ 16.7 h (≈ 21 h with E4), still within the planned 10–25 h.

`max_steps` 10 M stays provisional. L0 + L1 need under 1 M steps; the remaining budget is for racks, obstacles, layouts and patrol robots (Stages 8–9), whose step counts are measured there.

## Curriculum decision
- The E0 draft uses a **progress-based** curriculum (`measure: progress`), as planned in Stage 0. Every experiment and seed then gets exactly the same difficulty schedule, so differences between experiments come from the hyperparameter, not from when a lesson happened to switch.
- Thresholds from the measurements:
  - L0 until 5 % of training (0.5 M of 10 M; L0 needs ≈ 0.3–0.4 M)
  - L1 until 8 % (+0.3 M; L1 needs < 0.1 M after L0)
  - then L2
- Later lessons (L3 layouts, L4 patrol robots) are added in Stages 8–9.
- The YAML was checked with ML-Agents' own settings parser: all values and the three lessons are read as intended.

## Important decisions
| # | Decision | Alternatives | Why |
|---|---|---|---|
| D34 | E0 draft curriculum measured by training progress: L0 → L1 at 5 %, L1 → L2 at 8 % of `max_steps` | Reward thresholds; separate runs per level | Identical schedule for every experiment and seed (fair comparison); thresholds from the pilot measurements |
| D35 | Evaluation: fixed seeded task set (200 per level), each task recorded exactly once, deterministic actions, Wilson 95 % interval, run in Unity with the real agent code | Training statistics only; random tasks per evaluation; Python-side inference | Same tasks for every model; no bias towards short episodes; the interval shows how precise a success rate is |
| D36 | Planning rate for training time lowered to 2 000 steps/s (sustained), 10 M steps ≈ 83 min | Keep 2 500 steps/s | Measured in real runs; the seed rule still gives 3 seeds |
| D37 | Stop a pilot run early when its reward has been flat for most of the run, and evaluate the last checkpoint | Always run to `max_steps` | Pilots only measure; saves time. Never done for experiment runs. |

## Tests and actual results
| Test | Result |
|---|---|
| Configs parsed by ML-Agents' settings parser (E0 draft, both pilots) | OK; values and lessons as intended |
| Pilot training L0 (2 M steps) and L1 (1.02 M steps) | completed / stopped as planned; 0 errors in trainer logs |
| Policy evaluations (6 × 200 tasks + 1 × 100) | all exit 0, 0 errors from project / ML-Agents code |
| Evaluator repeatability (same model, same set, twice) | byte-identical CSV |
| TensorBoard serves all graphs | 23 tags per run, 11 `Warehouse/*` |
| **Regression** Stage 1 validator | 35/35 PASS ([output](../evidence/stage7/regression-validator.txt)) |
| **Regression** Stage 1 Play mode | 5/5 PASS ([output](../evidence/stage7/regression-stage1-playmode.txt)) |
| **Regression** Stage 2 robot movement | 22/22 PASS ([output](../evidence/stage7/regression-robot-mover.txt)) |
| **Regression** Stage 3 agent integration | 53/53 PASS ([output](../evidence/stage7/regression-agent-integration.txt)) |
| **Regression** Stage 4 sensors | 23/23 PASS ([output](../evidence/stage7/regression-sensors.txt)) |
| **Regression** Stage 5 task and rewards | 72/72 PASS ([output](../evidence/stage7/regression-task-reward.txt)) |
| **Regression** Stage 6 parallel areas | 12/12 PASS ([output](../evidence/stage7/regression-parallel-areas.txt)) |

## Problems found during the stage
- **P11:** stopping the L0 run at 1 M steps with Ctrl-C (SIGINT) from a script had no effect. A process started in the background of a non-interactive shell ignores SIGINT, and ML-Agents only saves and exits cleanly on `KeyboardInterrupt`. The L0 run therefore completed its full 2 M steps (≈ 7 minutes more; no harm). The L1 run was stopped with SIGTERM after its 1 M checkpoint had been written, and the checkpoint was used. For future long runs: start them in the foreground of their own terminal, or plan to use checkpoints.
- A script waiting for a checkpoint numbered "1 000 000 or more" missed the file `WarehouseRobot-999996.onnx` (checkpoints are named by the exact step count). Noticed and handled by hand.

## Limitations (honest)
- One seed per pilot; no seed-to-seed spread yet (that comes with the experiments).
- The open room is easy: 100 % success says the learning pipeline works, not that the full task is solved. With racks the robot fails completely so far.
- Evaluation actions are deterministic (mean action). Training statistics use sampled actions, so training and evaluation numbers are not identical by design.
- The L1 model is a checkpoint at 1.0 M steps of a run that was stopped, not a fully finished run (documented with the model).
- `max_steps` 10 M remains provisional until Stages 8–9 measure the harder levels.
