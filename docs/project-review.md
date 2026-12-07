# Project review and simplification (after Stage 7, during Stage 8)

Why: the project had grown beyond what the grading rubric needs. This review checked every part against the professor's materials and either kept, simplified or removed it. The goal was to keep every Grade 5 criterion and cut what does not serve one.

## Sources checked
Professor's course folder (read directly, not modified):
- `rl.pdf`: **the grading rubric** (12 points, quoted in the Grade 5 table in the README).
- `Extra Info.pages`: submission rules (presentation, bring the code, theory questions, **video of the trained agent doing the task** e-mailed to the lecturer) and the curiosity note.
- `TrainingDocs.pdf`: training workflow (`mlagents-learn CONFIG.yaml --run-id=NAME`, `tensorboard --logdir results`).
- `samplequestions.pdf`: theory questions for the defence.
- `10-Continuous.zip` (`MyAgent.cs`, `config.yaml`): an `Agent` with continuous actions read from `actions.ContinuousActions`, a keyboard `Heuristic`, a per-step time penalty, and `OnCollisionEnter` ending the episode with a penalty for walls and a reward for the target.
- `08 - RayPerceptionSensor.zip` (`MyAgent.cs`, `Spawner.cs`, `DodgeTheBall.yaml`): `RayPerceptionSensor3D` as the main observation, and random spawning of moving objects.
- `config.yaml` (CartPole): the course's PPO settings with typical ranges.

The `Unity ML.pdf` setup guide and the lab PDFs (Python, Q-learning, CartPole) cover installation and theory. They were not needed for code decisions.

## How our code relates to the course examples
| Course example | Our version | Difference and why |
|---|---|---|
| `MyAgent : Agent` with `OnEpisodeBegin`, `CollectObservations`, `OnActionReceived`, `Heuristic`, `OnCollisionEnter` (10-Continuous) | `WarehouseAgent : Agent` with the same five methods | Same structure. Three continuous actions instead of two (rubric 7). Movement goes through a `Rigidbody` (`RobotMover`) instead of `transform.Translate`, so racks and pallets physically block the robot. |
| Per-step penalty `AddReward(-0.01f)`, wall hit −1 + `EndEpisode()`, target +1 + `EndEpisode()` | Per-step time penalty, collision −0.5 + end, pickup +1, delivery +2 (`WarehouseRewards.cs`) | Same idea, two phases (collect, then deliver). Distance-based shaping is added because the room is large. |
| `RayPerceptionSensor3D` with no extra vector observations (08) | Ray sensor (21 rays, 5 tags) **plus** a few vector observations (goal direction, velocity, carrying flag) | The rubric allows "sensors combined with hard-coded inputs". The robot needs to know where the goal is. |
| Random spawn positions (`Spawner.cs`) | Random start, package slot, station, pallets and rack layout per episode | Rubric 4: random components. |
| YAML with comments on typical ranges (`config.yaml`) | `config/E0_baseline.yaml` with every value explained in `docs/ppo-params.md` | Rubric 9. The course values (`learning_rate 1e-4`, `num_layers 3`) are used as two of the three experiment variations (rubric 10). |
| One environment per scene | Several copies of the area per process (`AreaGridSpawner`, `--num-areas`) and several processes (`--num-envs`) | Rubric 3. |

## Component review
**Keep** = needed and already simple enough. **Simplify** = useful but organised in a heavier way than necessary. **Remove** = not needed for any criterion.

### Unity runtime scripts (what runs during training; about 1 100 lines)
| Component | Verdict | Reason |
|---|---|---|
| `WarehouseAgent.cs` | Keep | The agent: same five methods as the course example. |
| `RobotMover.cs` | Keep | 85 lines; the 3 continuous actions → Rigidbody velocity. |
| `WarehouseRewards.cs` | Keep | All reward values in one 42-line file, easy to explain. |
| `WarehouseArea.cs`, `TaskZone.cs` | Keep | Task sampling and reset; trigger zones for pickup and stations. |
| `WarehouseLayouts.cs` | Keep | Layouts and pallet placement. The grid path check (breadth-first search) guarantees every task is solvable. It is about 60 lines, and an independent test checks it with the real colliders. |
| `WarehouseStats.cs` | Keep | The custom TensorBoard graphs (success, collisions, …), which make the comparison in rubric 10 readable. |
| `AreaGridSpawner.cs` | Keep | 60 lines; creates the parallel areas (rubric 3). |
| `AreaCensus.cs` | **Remove** | Diagnostic for the Stage 6 replicator comparison only. |

### Editor scripts
| Component | Verdict | Reason |
|---|---|---|
| `WarehouseBuilder.cs`, `WarehousePlayerBuilder.cs` | Keep | Build the scene, prefabs and training player from code (reproducible). |
| `PolicyEvaluation.cs` | Keep | Runs a trained model on a fixed task set. This produces the evaluation numbers. |
| 7 test scripts | **Simplify** | Moved to `Editor/Tests/` so the project shows clearly what is the game and what is testing. Kept because they produced the evidence for criteria 1, 3, 5, 6 and 7 and they catch regressions. |
| `SmokeTestBuilder.cs`, `SmokeTest/` scene and agent | **Remove** | Stage 0 toolchain check only; its results stay in `results/S0_*` and in git history. |
| `ReplicatorCheckBuilder.cs`, `ReplicatorCheck.unity` | **Remove** | Stage 6 comparison of ML-Agents' replicator with our spawner (same speed; kept ours). Result recorded in the Stage 6 doc. |

### Configurations, tools and documents
| Component | Verdict | Reason |
|---|---|---|
| Stage 0–6 configs (`smoke`, `stage3`–`stage6`) | **Simplify** | Moved to `config/archive/`. Only the configs that matter stay at the top: the E0 baseline, the two variations and the pilots. Every result folder keeps its own copy of the config it used. |
| `tools/export_tensorboard.py` | Keep | Backup charts and CSVs of the TensorBoard data. |
| `tools/benchmark_parallel.py`, `summarize_benchmark.py` | Keep (finished) | Reproduce the Stage 6 measurement for criterion 3; not needed again. |
| Stage guides `docs/stages/*` | Keep | Detailed record per stage. A short **defence guide** (`docs/defence-guide.md`) now gives the one-page view. |

### Scope (plan) changes
| Planned | Verdict | Reason |
|---|---|---|
| Stage 9: patrol robots, level 4 | **Remove** | Rubric 4 asks for "moving **or** random components". Random start, package, station, pallets and layouts satisfy it. Moving robots would add a full stage of work and training time for a criterion already met. |
| Experiments E0–E3 (+E4/E5), 3 seeds each (16–21 h) | **Simplify** | Three configurations (baseline and two variations), one seed each: about 4–5 h. The rubric asks for "multiple hyperparameter combinations compared in TensorBoard". The variations come from the course's own config: `learning_rate 1e-4` and `num_layers 3` (a network-size change, the rubric's own example). |
| Levels 0–4 | **Simplify** | Levels 0–3: open room → racks + pallets → random layouts. The held-back layout 3 stays as the generalisation test. |

Nothing that produced a trained model, a TensorBoard run or an evaluation result was deleted.
