# Autonomous Warehouse Robot: Navigation and Package Delivery with PPO

University of Debrecen, Introduction to Reinforcement Learning. Individual project.

A robot in a 3D Unity warehouse learns with reinforcement learning (PPO, Unity ML-Agents 4.2.0) to **drive to a package, collect it and deliver it to the assigned station**, without hitting walls, shelves or pallets. The package place, the station, the start and the pallets are random in every episode.

![Warehouse room](docs/evidence/warehouse-room.png)

The code follows the professor's examples:
- `10-Continuous`: agent structure, continuous actions, rewards, YAML
- `08 - RayPerceptionSensor`: ray sensor, random spawner
- `TrainingDocs.pdf`: training and TensorBoard commands

How the project was built, stage by stage, and what was simplified and why: **[docs/STAGES.md](docs/STAGES.md)**. Defence preparation: [docs/defence-guide.md](docs/defence-guide.md).

## Results
Three PPO runs, 5 M steps each, same seed and same curriculum. Each variation changes one value. Evaluation: the final model drives all 8 robots without learning, with racks and 4 pallets, for at least 25 episodes per robot. The actions are sampled from the policy, as in training (`evaluation/*.txt`; `*_deterministic.txt` = the same models with the mean action, which gives the same picture).

| Run | Change from E0 | Training time | Success | Collision | Timeout |
|---|---|---|---|---|---|
| **E0_baseline** | – (lr 3e-4, 2 × 256) | 25 min | **67.5 %** (154/228) | 7.9 % | 24.6 % |
| E1_lr_1e-4 | learning rate 1e-4 | 33 min | 0.0 % (0/201) | 2.5 % | 97.5 % |
| E2_layers_3 | 3 hidden layers | 32 min | 0.0 % (0/204) | 2.9 % | 97.1 % |
| **E0_continued** (final model) | E0 + 3 M more steps at full difficulty | +38 min | **91.4 %** (192/210) | 4.8 % | 3.8 % |

![TensorBoard comparison](docs/evidence/tensorboard/comparison-reward-collision-success.jpg)

**What the comparison shows (TensorBoard):**
- **Open room (0–0.75 M steps):**
  - E0 and E2 both learn the task to about 100 % success; E2's bigger network learns a little faster.
  - E1, with its 3× smaller learning rate, is still at about 10 % success when the racks appear.
- **Racks appear (0.75 M steps):** success drops to 0 in all three runs, because the old straight-line route now hits the shelves.
  - **E0 recovers:** about 40 % at 1.5 M steps, then about 70 % at the end, with 2 and then 4 pallets. Its episode length falls to about 190 decisions.
  - **E1 and E2 never recover.** They settle into a safe but useless strategy of avoiding crashes until the time runs out (episode length 400 = the time limit, collisions low).
- **Entropy:** E1's entropy hardly falls, i.e. it learns very slowly.

**Conclusions:**
- For this task and this budget, the default PPO learning rate (3e-4) clearly beats the course value 1e-4. A curriculum scheduled by progress does not wait for a slow learner.
- A bigger network (3 layers) does not help: it learned the easy lesson faster, but did not adapt when the task changed.
- **Final model:** E0 still got stuck in about 25 % of episodes. The robot stopped in front of a rack when the package was in the cross-aisle behind it (problem P15), because it had had only 2.5 M steps with 4 pallets. Training it for 3 M more steps at full difficulty (`config/experiments/E0_continued.yaml`, `--initialize-from E0_baseline`) raised success to **91.4 %** and cut timeouts from 25 % to 4 %.
- **Limitation:** one seed per run. E2's failure could partly be bad luck with that seed, so with more time each configuration should be repeated with 2–3 seeds.

Demo video of the final model (E0_continued, room 0, real time, 108 s): [`evaluation/demo/demo.mp4`](evaluation/demo/demo.mp4). The robot in the filmed room delivers 8 of 8 packages (stations C, C, A, A, A, A, C, C). Across all 8 robots during the recording it was 56 of 64 (87.5 %; `evaluation/demo/demo-summary.txt`).

## Grade 5 check: solo project (course Grade 5 table)
For a **solo** project the course asks for: *"Preferably 3D with simple obstacles"* and *"TensorBoard, usage of multiple hyperparameters, YAML config file, simple obstacles"*.

| Requirement (solo, Grade 5) | Met? | Where |
|---|---|---|
| 3D environment | ✅ | Unity 3D warehouse: `docs/evidence/warehouse-room.png`, demo video |
| Simple obstacles | ✅ | 6 shelf racks + 4 pallets on random spots; a crash ends the episode |
| TensorBoard | ✅ | `docs/evidence/tensorboard/` (reward, success, collision, episode length, lessons, entropy) |
| Multiple hyperparameters | ✅ | E0 baseline, E1 learning rate, E2 network size, compared in TensorBoard and by evaluation (Results above) |
| YAML config file | ✅ | `config/experiments/*.yaml`, every value explained in `docs/ppo-params.md` |
| (2–3 person extras, not required solo) RayPerceptionSensors | ✅ also used | 21-ray `RayPerceptionSensor3D` |

## Submission checklist (*Extra Info*)
| Required | Status |
|---|---|
| Present the project at the last lesson | Prepare with `docs/defence-guide.md` (code walkthrough, design questions) |
| Bring the code (laptop, other media or GitHub) | This repository, on the laptop and at https://github.com/favyabils234-hash/rl-warehouse-robot |
| Answer theory questions | All 15 sample questions answered in `docs/defence-guide.md` |
| Video proof of the trained agent, e-mailed to the lecturer | `evaluation/demo/demo.mp4` (108 s, 1280×720, standard H.264; plays in QuickTime; the trained robot delivers 8 of 8 packages). **You send the e-mail yourself.** |

## Grade 5 verification (rubric `rl.pdf`)
| # | Rubric point (`rl.pdf`) | How this project meets it | Evidence (tested) |
|---|---|---|---|
| 1 | Detailed 3D environment | Warehouse room built from code: walls, safety markings, 6 shelf racks with boxes, 3 coloured stations, start zone, package, pallets, robot | `docs/evidence/warehouse-room.png`, demo video |
| 2 | Complex task | Two phases (collect, then deliver to the assigned 1 of 3 stations), 12 package places, obstacles, crash = failure, 40 s limit | Evaluation: success / collision / timeout rates |
| 3 | Parallel environments | 8 room copies in the scene × 6 processes (`--num-envs 6`) = 48 robots, one shared policy | `ProjectChecks` section 1; training log (6 environments); `warehouse-8-rooms.png` |
| 4 | Moving components ("moving or random") | Random every episode: start position and heading, package place (12), station (3), pallets (4 of 8 spots, 70 combinations) | `ProjectChecks` section 3 (1000 resets) |
| 5 | Sensors (+ hard-coded inputs allowed) | `RayPerceptionSensor3D`: 21 rays, 4 tags; plus 5 numbers (carrying, goal direction, speed) | `ProjectChecks` section 1 |
| 6 | Continuous actions | 3 continuous, 0 discrete (`ActionSpec.MakeContinuous(3)`) | `ProjectChecks` section 1; trained model output |
| 7 | At least 3 action dimensions | forward/back, sideways, turn | `ProjectChecks` section 1; demo video |
| 8 | TensorBoard | Standard PPO graphs + `Warehouse/Success`, `Warehouse/Collision`, curriculum lesson | `docs/evidence/tensorboard/` (screenshots) |
| 9 | Own YAML configuration | `config/experiments/E0_baseline.yaml`, course layout, every value explained | `docs/ppo-params.md`; `results/*/configuration.yaml` |
| 10 | Hyperparameter experiments compared in TensorBoard | E0 baseline, E1 learning rate 1e-4, E2 3 layers (network size); same seed and curriculum | Comparison charts and evaluation table above |
| 11 | Team size (smaller is better) | Individual project (team of 1); own code in the course structure; defence guide with code walkthrough and the 15 sample questions | `docs/defence-guide.md`, git history (one author) |
| 12 | GitHub (at least 3–5 commits per person) | Public GitHub repository with a commit per step and this README | https://github.com/favyabils234-hash/rl-warehouse-robot (`git log`) |

## Repository layout
| Path | Contents |
|---|---|
| `unity/WarehouseRobot/Assets/_Project/Scripts/` | `Agent/WarehouseAgent.cs` (the agent), `Environment/WarehouseArea.cs` (randomisation), `Demo/DemoCapture.cs` (video) |
| `unity/WarehouseRobot/Assets/_Project/Editor/` | `WarehouseBuilder` (builds the scene), `WarehousePlayerBuilder` (training app), `ProjectChecks` (automatic checks), `EvaluateModel` (evaluation + video) |
| `config/experiments/` | The three PPO configurations E0, E1, E2 |
| `results/` | ML-Agents output per run: TensorBoard files, `configuration.yaml`, checkpoints, final `.onnx` model (`S*` = runs of the first project version) |
| `evaluation/` | Evaluation results and the demo video (`archive/` = first project version) |
| `docs/` | Stages, PPO values, defence guide, decision and problem logs, evidence (`archive/` = first version's documents) |

## How to run
Setup (exact versions): [docs/setup.md](docs/setup.md).
```bash
conda activate mlagents
# 1. Build the scene and the training app (or use the Unity menu "RL Warehouse")
Unity -batchmode -projectPath unity/WarehouseRobot -executeMethod WarehouseBuilder.BuildAllBatch
Unity -batchmode -projectPath unity/WarehouseRobot -executeMethod WarehousePlayerBuilder.BuildTrainingPlayerBatch
# 2. Automatic checks -> docs/evidence/checks.txt
Unity -batchmode -projectPath unity/WarehouseRobot -executeMethod ProjectChecks.RunBatch
# 3. Train (course command + parallel environments)
mlagents-learn config/experiments/E0_baseline.yaml --env builds/warehouse/WarehouseTraining.app --run-id E0_baseline --num-envs 6 --no-graphics --seed 1
tensorboard --logdir results
# 3b. Final model: continue E0 at full difficulty
mlagents-learn config/experiments/E0_continued.yaml --env builds/warehouse/WarehouseTraining.app --run-id E0_continued --initialize-from E0_baseline --num-envs 6 --no-graphics --seed 1
# 4. Evaluate a model (and record a video with -evalVideo evaluation/demo/demo.mp4)
Unity -batchmode -projectPath unity/WarehouseRobot -executeMethod EvaluateModel.RunBatch -evalModel results/E0_continued/WarehouseRobot.onnx -evalName E0_continued
# 5. Re-encode the recorded video to standard H.264 so every player can open it
avconvert --preset PresetAppleM4V720pHD --source evaluation/demo/demo-raw.mp4 --output evaluation/demo/demo.mp4
```
You can also open `Scenes/Training.unity` in the Unity Editor and press Play with Behavior Type "Heuristic Only" to drive the robot with W/S, A/D, Q/E.
