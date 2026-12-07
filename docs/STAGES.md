# The project stage by stage (simplified version)

This file explains each stage of the final, simplified project:
- what was done
- what was **added**
- what was **removed** or simplified compared with the first version of the project
- why
- how it was tested

**Background.** The first version (git commits up to `991d8a3`) grew larger than the grading needs:
- 9 runtime scripts
- 7 test suites
- 4 rack layouts
- 11 custom statistics
- 5 curriculum levels
- a planned stage of moving robots

It worked: a pilot model reached 75 % success with racks and pallets. But it was much harder to explain at the defence than the course examples. So the project was rebuilt to stay as close as possible to the professor's examples:
- `10-Continuous` (`MyAgent.cs`, `config.yaml`)
- `08 - RayPerceptionSensor` (`MyAgent.cs`, `Spawner.cs`)
- `TrainingDocs.pdf`

Every part kept had to serve one of the 12 points of the rubric (`rl.pdf`). Nothing trained was deleted: the old results are in `results/S*`, `evaluation/archive/` and `docs/archive/`, and the old code is in the git history.

**Final code (Unity, `Assets/_Project/`):**
| File | Lines | Role |
|---|---|---|
| `Scripts/Agent/WarehouseAgent.cs` | 166 | The agent (like the course's `MyAgent.cs`) |
| `Scripts/Environment/WarehouseArea.cs` | 76 | One room's randomisation (like the course's `Spawner.cs`) |
| `Scripts/Demo/DemoCapture.cs` | 91 | Records the demo video (Editor only) |
| `Editor/WarehouseBuilder.cs` | – | Builds the warehouse scene from code |
| `Editor/WarehousePlayerBuilder.cs` | – | Builds the training app |
| `Editor/ProjectChecks.cs` | – | The automatic checks |
| `Editor/EvaluateModel.cs` | – | Tests a trained model, records the video |

Before the simplification there were 9 runtime scripts (≈ 1 100 lines) and 7 test suites.

---

## Stage 0: Setup (toolchain)
**Done.**
- Installed Unity 6000.6.3f1, ML-Agents 4.2.0 (Unity package + Python, conda env `mlagents`), PyTorch and TensorBoard on the MacBook M2 Pro.
- Created the Unity project and the git repository.
- Checked that Unity and Python can talk to each other with a tiny smoke-test agent.

**Added.** `docs/setup.md` (exact versions and install steps), `env/` (pinned Python versions).

**Removed in the simplification.** The smoke-test scene and agent. They were only needed once to prove the toolchain works; their results stay in `results/S0_*`.

**Why.** The course's `Unity ML.pdf` describes the same setup. Pinning the versions means the project can be run again later.

**Test.** `mlagents-learn --help` works. A smoke-test training run connected to Unity (`results/S0_smoke_*`). TensorBoard opens. Problems met (wrong grpcio and setuptools versions) are listed in `docs/problem-log.md` (P1–P3).

---

## Stage 1: The 3D warehouse (rubric point 1)
**Done.** A warehouse room built from code by `Editor/WarehouseBuilder.cs` (menu *RL Warehouse → Build Warehouse*):
- 24 × 18 m floor with walls and yellow safety markings
- 6 shelf racks filled with boxes, with 2.5 m aisles between them
- 3 coloured delivery stations (A red, B green, C purple)
- a START zone
- 12 package places in front of the shelves
- 4 wooden pallets (obstacles) that can stand on 8 floor spots

**Added in the simplification.**
- The 8 fixed pallet spots, chosen so that no combination of 4 can block the way to any package or station.
- The `Station` tag for the station trigger zones.

**Removed.**
- The 4 different rack layouts (`WarehouseLayouts.cs`) and the held-back test layout.
- The random pallet placement with a built-in path search.
- Racks now always stand in the same place; the randomness comes from the package, the station, the start and the pallets.

**Why.** One fixed rack layout plus random pallets on predefined spots is enough for "complexity" and "random components". It is the same idea as the course's `Spawner.cs`, which places balls at random. The path search at run time was the most complicated code in the project. It is no longer needed: the check script proves once, for all 70 possible pallet combinations, that every task can be solved.

**Test.** `ProjectChecks` section 2 runs a grid search (0.25 m cells, robot radius 0.5 m, real colliders) for **all 70 combinations** of 4 of the 8 pallet spots. All 12 package places and all 3 stations must be reachable from the start.
- The first run **failed**: with pallets on spots 2, 3, 6 and 7 the robot was boxed in. The two side-aisle spots left only 0.5 m of space.
- Those two spots were moved to the open corners, and after that all 70 combinations passed.
- Screenshots: `docs/evidence/warehouse-room.png`, `docs/evidence/warehouse-8-rooms.png`.

---

## Stage 2: The robot and its 3 continuous actions (rubric points 6 and 7)
**Done.** A small yellow robot with a `Rigidbody` and the 3 continuous actions:

| Action | Range | Top speed |
|---|---|---|
| 0: forward/backward | [−1, 1] | × 2.5 m/s |
| 1: sideways (strafe) | [−1, 1] | × 1.5 m/s |
| 2: turn | [−1, 1] | × 120 °/s |

**Added.** The movement code is now 4 lines directly inside `WarehouseAgent.OnActionReceived`. It reads `actions.ContinuousActions[0..2]`, exactly as the course's `MyAgent.cs` does.

**Removed.** The separate `RobotMover.cs` class (85 lines) and its test suite.

**Why.** The course example moves the agent inside `OnActionReceived`, and one place is easier to explain than two. We use `Rigidbody` velocities instead of the course's `transform.Translate`: shelves and pallets then physically stop the robot, and the robot cannot drive through them.

**Test.**
- `ProjectChecks` section 1: the Behavior Parameters have 3 continuous and 0 discrete actions.
- Keyboard test with `Heuristic` (W/S, A/D, Q/E), as in the course.
- In training, the robot learns to use all three actions: it drives, strafes and turns in the demo video.

---

## Stage 3: Observations: sensor + hard-coded inputs (rubric point 5)
**Done.**
- **Ray sensor** (`RayPerceptionSensor3D`, as in the course's *08 - RayPerceptionSensor*): 21 rays all around the robot, 12 m long. It tells apart walls, shelves, pallets and the package.
- **5 numbers** in `CollectObservations`, like the position observations in the course's `MyAgent.cs`:
  - carrying the package? (0/1)
  - direction to the current goal (x and z, as seen from the robot, ÷ 30 m)
  - own speed (sideways and forward)

**Removed.**
- 3 vector observations: distance, vertical speed, time left.
- The "Robot" ray tag (there are no other robots any more).
- Stacking of 2 ray frames.
- Before: 294 ray values + 8 numbers = 302 inputs. Now: 21 rays × (4 tags + 2) = 126 ray values + 5 numbers = 131 inputs.

**Why.** Fewer inputs are easier to explain. The rubric explicitly allows "sensors combined with hard-coded inputs". The robot needs the goal direction, because its rays cannot see through shelves.

**Test.** `ProjectChecks` section 1 checks: 5 vector observations, 21 rays, the 4 tags and the decision requester.

---

## Stage 4: Task, rewards and randomisation (rubric points 2 and 4)
**Done.** The two-phase task in `WarehouseAgent.cs`:
1. drive into the package → it is collected and rides on the robot;
2. drive into the assigned station → delivered.

Rewards, written in the course style (`AddReward`, `EndEpisode`):

| Event | Reward | Course example |
|---|---|---|
| Every step | −1/2000 (−1 over a full 40 s episode) | `AddReward(-0.01f)` |
| Getting closer to the goal | +0.02 per metre (−0.02 when moving away) | – (the room is large, so this helps learning) |
| Package collected | +1 | treasure +1 |
| Delivered to the right station | +2, episode ends | treasure +1, `EndEpisode()` |
| Wrong station | −0.2 | – |
| Hit wall, shelf or pallet | −1, episode ends | wall −1, `EndEpisode()` |

Randomisation in `WarehouseArea.ResetArea`, every episode (like the course's `Spawner.cs`):
- package on 1 of 12 shelf places
- target station: 1 of 3
- start position and heading
- 4 pallets on 4 of 8 spots (70 combinations)

Two values come from the YAML curriculum:
- `racks`: 0 = the racks are hidden (open room), 1 = racks present
- `pallets`: 0 → 2 → 4

**Removed.**
- `WarehouseRewards.cs` (reward table class) and `TaskZone.cs` (trigger class): replaced by plain `OnTriggerEnter` with tags, as in the course.
- `WarehouseStats.cs`: 11 custom statistics reduced to 2 (`Warehouse/Success`, `Warehouse/Collision`).
- The "no progress" and "out of bounds" episode endings. The time limit (`MaxStep`) and the walls already cover these cases.
- The 5 curriculum levels (open room, racks, layouts …): replaced by two simple parameters, racks on/off and the number of pallets.
- The planned moving robots (old Stage 9). The rubric asks for "moving **or** random components", and the random parts already meet it.
- The collision penalty changed from −0.5 to −1, the course's value.

**Why.** Same structure and vocabulary as the course example, much less code. Every rule is in one file that can be read top to bottom.

**Test.**
- `ProjectChecks` section 3 runs 1000 resets: all 12 package places, all 3 stations (about 1/3 each) and all 8 pallet spots (about 500 each) are used. Every start position is inside the start zone. `ResetArea(false, 0)` hides the racks and all pallets, and `ResetArea(true, 2)` shows the racks and exactly 2 pallets.
- The whole reward path (pickup trigger, station trigger, success counter) is proven by the evaluation in Stage 8: deliveries are only counted when the right station's trigger fires.

---

## Stage 5: Parallel environments (rubric point 3)
**Done.**
- The training scene holds **8 copies** of the warehouse room, 50 m apart, each with its own robot.
- The training app is started **6 times** at once (`--num-envs 6`), so 48 robots share and train one policy.
- This runs at about 2 000–3 000 steps/s on the M2 Pro, so 5 M steps took 25–33 minutes.

**Removed.**
- The runtime spawner `AreaGridSpawner.cs` and the `--num-areas` option. The copies are now simply placed in the scene by the builder.
- The benchmark scripts (`tools/benchmark_parallel.py`, `summarize_benchmark.py`) and the TensorBoard export script (`tools/export_tensorboard.py`): TensorBoard screenshots are enough for rubric points 8 and 10. The benchmark was done once, in old Stage 6; its results are in `docs/archive/stages/stage-06-parallel-benchmark.md` and `docs/evidence/stage6/`.

**Why.** Copies in the scene are the method the ML-Agents example environments use, and they need no extra code. Several processes were still needed for speed: one process tops out at about 760 steps/s on this Mac (problem P9).

**Test.**
- `ProjectChecks` section 1: 8 rooms, each robot linked to its own room, the same behaviour name everywhere (one shared policy), rooms 50 m apart (further than the 12 m rays reach).
- The training log shows 6 connected environments.

---

## Stage 6: Own PPO configuration, training and TensorBoard (rubric points 8 and 9)
**Done.**
- `config/experiments/E0_baseline.yaml` in the course's YAML layout. Every value is explained in [`ppo-params.md`](ppo-params.md), next to the course's value.
- Training with the course command (TrainingDocs.pdf):
  ```bash
  mlagents-learn config/experiments/E0_baseline.yaml --env builds/warehouse/WarehouseTraining.app --run-id E0_baseline --num-envs 6 --no-graphics --seed 1
  tensorboard --logdir results
  ```

**Removed.**
- The 10 M step budget: now 5 M steps, the course's own advice ("DO NOT go beyond 5M in most cases").
- The 5-level curriculum: now two simple parameters (racks 0 → 1, pallets 0 → 2 → 4).

**Problem met (P13).** The first E0 run had the racks present from step 0. After 0.9 M steps the reward was flat at about −0.65, and only 2 % of episodes were successes. A robot that drives at random almost never gets round the racks to the package, so it gets almost no positive reward to learn from. The run was stopped and kept as `results/X1_racks_from_start`. The fix was the `racks` curriculum parameter: the first 0.75 M steps are in an open room, where the robot learns the task itself, and then the racks appear. The first version of the project also learned the open room first.

**Test.** The config is checked with ML-Agents' own settings parser before training. TensorBoard shows the standard graphs plus `Warehouse/Success`, `Warehouse/Collision` and the lesson number. Results: see Stage 7.

---

## Stage 7: Experiments (rubric point 10)
**Done.** Three runs, each with the same seed and the same curriculum. Each variation changes **one** value, taken from the course's `config.yaml`:

| Run | Change from E0 | Question |
|---|---|---|
| E0_baseline | – (lr 3e-4, 2 × 256 network) | baseline |
| E1_lr_1e-4 | learning rate 1e-4 | does a smaller step size learn more slowly or more stably? |
| E2_layers_3 | 3 hidden layers | does a bigger network help? |

**Removed.**
- The planned 4–6 experiments with 3 seeds each (16–21 hours of training): now 3 experiments with 1 seed each, about 2 hours.
- Batch-size and gamma variations.

**Why.** The rubric asks for "multiple hyperparameter combinations compared in TensorBoard". Three runs with one change each give a clear comparison. "Network size" is the rubric's own example.

**Results.** E0 learned the full task; E1 and E2 learned only the open room and failed once the racks appeared. The table, charts and explanation are in the README (section *Results*). TensorBoard screenshots: `docs/evidence/tensorboard/`.

| Run | Success in training, last 0.2 M steps | Evaluation success (4 pallets) |
|---|---|---|
| E0_baseline | ≈ 70 % | 67.5 % |
| E1_lr_1e-4 | 0 % | 0 % |
| E2_layers_3 | 0 % | 0 % |

---

## Stage 8: Evaluation and demo video
**Done.**
- `Editor/EvaluateModel.cs` loads a trained `.onnx` into all 8 robots in the Unity Editor. The robots drive without learning, with racks and 4 pallets, until each has finished 25 episodes. Actions are sampled from the policy as in training (`-evalDeterministic` uses the mean action instead). The success, collision and timeout rates go to `evaluation/<name>.txt`.
- With `-evalVideo`, room 0 is filmed in real time to an MP4 (`DemoCapture.cs`), as the submission rules (*Extra Info*) ask. A steep camera shows the whole room, and a label shows the phase and the deliveries so far.

**Problem met (P15): the first demo video showed a robot standing still.**
- The first E0 model got stuck in about 25 % of episodes. Logging every timeout showed the cause: the package was in the cross-aisle **behind** the south racks, and the robot stopped in front of the rack. Driving forward means a crash, and going round means first moving away from the package.
- The first video happened to start with such an episode, so for 40 s it showed nothing.
- Sampling actions instead of the mean action did not help (67.5 % vs 66.5 %).
- **Fix:** E0 had only 2.5 M steps with 4 pallets, so it was trained 3 M steps more at full difficulty (`E0_continued`, `--initialize-from E0_baseline`). Success went from 67.5 % to **91.4 %**, and timeouts from 25 % to 3.8 %.
- The video was then recorded again with this model and checked frame by frame (a still every 2 s).

**Problem met (P14).** Unity writes the MP4 index at the end of the file, which some players cannot open. The file is therefore rewritten with macOS `avconvert`, which puts the index first.

**Removed.** The fixed seeded task set, confidence intervals, CSV per episode and held-back layout evaluation of the old `PolicyEvaluation.cs` (≈ 400 lines).

**Results.**

| Model | Success | Collision | Timeout |
|---|---|---|---|
| E0_baseline | 67.5 % | 7.9 % | 24.6 % |
| E1_lr_1e-4 | 0 % | 2.5 % | 97.5 % |
| E2_layers_3 | 0 % | 2.9 % | 97.1 % |
| **E0_continued (final)** | **91.4 %** | 4.8 % | 3.8 % |

Demo video: `evaluation/demo/demo.mp4` (108 s). The filmed robot delivers 8 out of 8; across all 8 robots during the recording it was 56 of 64.

The tool was also run on the stopped first attempt (`X1_racks_from_start`, 500 k steps): 0 % success, which confirms problem P13.

---

## Stage 9: Documentation, defence preparation, Grade 5 check, git (rubric points 11 and 12)
**Done.**
- README with the Grade 5 verification table.
- This file.
- [`defence-guide.md`](defence-guide.md): code walkthrough and answers to the 15 sample questions.
- [`ppo-params.md`](ppo-params.md).
- Decision and problem logs.
- A git commit for each step.
- Personal paths are removed from all committed files.

**Removed.** The old per-stage guides and the 12-row status tracker (moved to `docs/archive/`).

**Not done (needs your permission).** Publishing to GitHub. The repository is local only; nothing has been pushed.
