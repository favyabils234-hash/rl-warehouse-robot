# Stage 5: Task logic, randomisation, rewards and custom statistics

**Goal:** turn the connected robot (Stages 3–4) into a real reinforcement-learning task: a random package and station each episode, collect then deliver, a reward function, episode-ending rules, the curriculum `level` parameter and `Warehouse/*` statistics in TensorBoard. Criteria advanced: 2 (complexity), 4 (random components), 8 (TensorBoard).

**Integration, not learning.** Everything below is tested with **scripted** behaviours and two 30 000-step trainer runs that check the wiring. Nothing has been trained yet; that starts in Stage 7.

## What was implemented

### Episode flow
1. **Reset (`WarehouseAgent.OnEpisodeBegin` → `WarehouseArea.SampleTask` / `ApplyTask`):**
   - the robot goes to a random point in its start zone (0.5 m from the edges) with a random heading
   - the package goes to one of the 12 tested slots
   - station A, B or C is assigned (from level 1); the assigned station's pad stays bright and the others are dimmed
   - the racks are shown or hidden according to the level
2. **Phase 1, goal = package:** driving into the 0.6 m pickup sphere around the package collects it.
   - +1, given once
   - the package rides on top of the robot, with its colliders off
   - the robot's status LED turns orange and the carrying flag switches on
   - At level 0 the episode ends here as a success.
3. **Phase 2, goal = assigned station:**
   - entering the assigned station gives +2 and ends the episode as a success
   - entering another station while carrying gives −0.2
   - entering a station without the package does nothing

The goal observation (Stage 4) switches from the package to the station at pickup.

### Rewards and episode endings (`Scripts/Agent/WarehouseRewards.cs`, fixed for all experiments)
| Event | Reward | Ends episode |
|---|---|---|
| Closer to the current goal (every physics step) | +0.02 × (previous − current distance) | no |
| Every physics step | −1/MaxStep (−1 in total at the limit) | at MaxStep (timeout) |
| Package collected | +1.0, once | at level 0 only (success) |
| Correct delivery | +2.0 | yes (success) |
| Wrong station while carrying | −0.2 per entry | no |
| Collision with Wall / Shelf / Obstacle / PatrolRobot | −0.5 | yes |
| No progress: best goal distance not 0.5 m better within 300 steps (6 s) | −0.5 | yes |
| Robot outside the room (safety check) | −1.0 | yes |

The per-step terms are applied for every physics step elapsed since the last call. The Decision Requester repeats the action between decisions, so this is normally exactly one step. The test checks that the time penalty equals −steps/MaxStep in every episode.

### Curriculum levels (environment parameter `level`)
| Level | Content | Status |
|---|---|---|
| 0 | Open room (racks hidden), collect the package only | implemented |
| 1 | Open room, collect and deliver | implemented |
| 2 | Racks, collect and deliver | implemented (static obstacles: Stage 8) |
| 3 | Random layouts + full randomisation | Stage 8 |
| 4 | + patrol robots | Stage 9 |

The level is read every episode (`EnvironmentParameters.GetWithDefault("level", 4)`). Without a curriculum the build uses the full task, capped at the highest level that exists (2 for now), and logs that once.

### Custom TensorBoard statistics (`Scripts/Agent/WarehouseStats.cs`)
Each finished episode adds the following. Rates are averaged over a summary period.
- **Outcome rates:** `Warehouse/Success`, `Pickup`, `Collision`, `NoProgress`, `Timeout`, `OutOfBounds`
- **Behaviour:** `Warehouse/WrongStationVisits`, `PathLength`, `ShapingReward`
- **Context:** `Warehouse/Level`, and `Warehouse/CompletionTime` (seconds, successful episodes only)

Interrupted episodes (ended from outside, for example by tests) are left out. `Robot/PathLength` from Stage 3 is replaced by `Warehouse/PathLength`.

### Files
| File | Change |
|---|---|
| `Scripts/Agent/WarehouseAgent.cs` | Task phases, rewards, episode endings, outcome tracking, level parameter, status LED; test hooks `TaskSource` and `ScriptedPolicy` (never set in training); `NotifyZoneEntered`, `CurrentEpisode`, `LastEpisode`, `EpisodeIndex`. |
| `Scripts/Agent/WarehouseRewards.cs` | **New**: all reward values and ending rules. |
| `Scripts/Agent/WarehouseStats.cs` | **New**: `EpisodeOutcome`, `EpisodeSummary`, TensorBoard statistics. |
| `Scripts/Environment/TaskZone.cs` | **New**: marks pickup and station triggers. |
| `Scripts/Environment/WarehouseArea.cs` | Task sampling and applying, racks per level, package reset/attach, station highlight, `Contains` (room bounds). |
| `Editor/WarehouseBuilder.cs` | Pickup trigger on the package; `TaskZone` on station triggers; area references to racks, pads and package home. |
| `Editor/TaskRewardTests.cs` | **New** Stage 5 test (menu **RL Warehouse → Tests → Task and Reward Tests (Stage 5)**). |
| `Editor/AgentIntegrationTests.cs` | Pins agents to the Stage 3 start pose through `TaskSource`, so its movement checks stay deterministic. |
| `Editor/WarehouseValidator.cs` | The trigger check now expects 3 station triggers + 1 pickup trigger. |
| `config/archive/stage5/S5_integration*.yaml` | **New** integration configs (default level, and `level: 0`). |
| Prefabs, `Training.unity` | Regenerated by the builder. |

## Important decisions
Full table: decision log D23–D28.
- **Rewards (D23):** as planned in Stage 0 §3. Maximum shaping (about 0.6) stays below the +2 delivery reward.
- **Curriculum (D24):** one build serves every level; L0–L1 hide the racks ("open room").
- **No-progress rule (D25):** 300 *physics* steps = 6 s. 300 *decisions* would be 30 s, almost the whole episode. No honest route was cut off (32 of 32 delivered).
- **Pickup (D26):** a trigger sphere rather than an extra "grab" action, so the action space stays at 3 continuous actions.
- **Test hooks (D27):** tests and the later evaluation drive the real agent and reward code.
- **Statistics (D28):** outcome rates explain the reward curve and are the main experiment metrics.

## Tests and actual results

### 1. Task and reward test (`TaskRewardTests.PlayModeBatch`): 72/72 PASS
Full report: [task-reward-test.txt](../evidence/stage5/task-reward-test.txt). Every episode: [exploit-episodes.csv](../evidence/stage5/exploit-episodes.csv).

**Resets (2400 = 600 per area, levels 0/1/2 in turn):** 0 bad resets.
- Every robot was inside its own start zone; observed offsets x ±4.49 m, z ±0.75 m (allowed ±4.50 / ±0.75).
- Every package was on its slot with colliders on.
- Station: none at L0, A/B/C at L1–2; racks hidden at L0–1, present at L2.
- Every episode started not carrying, with the package as the goal.
- Slot counts ranged 176–224 (expected 200); stations 553/509/538; headings evenly spread over the four quadrants.
- The same seed reproduced the same 20 tasks; a different seed gave different tasks.

**Scripted behaviours.** Each was run for several full episodes in all four areas, with the real physics and reward code.

| Behaviour | Episodes | Return mean (min…max) | How episodes ended | Check |
|---|---|---|---|---|
| Honest delivery, racks (L2) | 20 | **2.941** (2.860…3.067) | Delivered ×20 | all delivered; +1 and +2 each ✅ |
| Honest delivery, open room (L1) | 12 | 3.103 (3.042…3.163) | Delivered ×12 | ✅ |
| Honest pickup (L0) | 12 | 1.063 (0.986…1.115) | PickedUp ×12 | ends at pickup, no delivery reward ✅ |
| Stand still | 8 | −0.650 | NoProgress ×8 at exactly 300 steps | return < 0 ✅ |
| Spin in place | 8 | −0.650 | NoProgress ×8 | shaping 0.0000 ✅ |
| Oscillate forward/back (±0.3 m, 6.8 reversals per episode) | 8 | −0.681 (−0.701…−0.643) | NoProgress ×8 | \|shaping\| ≤ 0.0181, within 0.02 × the measured 1.04 m largest excursion ✅ |
| Circle near the package | 8 | −0.654 (−0.657…−0.652) | NoProgress ×8 | \|shaping\| ≤ 0.010, never collected ✅ |
| Re-enter the pickup zone (+ 8 injected duplicate events) | 8 | 0.323 | NoProgress ×8 | pickup reward exactly +1.0 once ✅ |
| Visit the wrong station (B, on the way) | 12 | 0.143 (0.068…0.195) | NoProgress ×12 | one visit, −0.2, never success ✅ |
| Station without the package | 8 | −0.713 | NoProgress ×8 | no delivery, no penalty ✅ |
| Drive into a wall / shelf | 8 | −0.520 | Collision ×8 (28–33 steps) | −0.5 ✅ |
| Leave the room (teleported outside) | 4 | −1.229 | OutOfBounds ×4 | −1.0 ✅ |
| Run out of time (MaxStep 150) | 4 | −0.901 | Timeout ×4 | time penalty total −1.0000 ✅ |

**The honest delivery's worst return (2.860) beats the best return of every other behaviour (0.330).**

Checked in every one of the 120 scripted episodes:
- return = sum of the reward components
- time penalty = −steps/MaxStep
- shaping total = 0.02 × (start − end distance) of each goal phase, within 3.3·10⁻⁷. The shaping depends only on where a phase started and ended, not on the path.

**What the oscillation result means.** Driving back and forth gives nothing for the number of cycles. Its shaping equals 0.02 × the net change in distance, so it is bounded by how far the robot ends up from where it started (here at most ±0.02). The best oscillation episode returned −0.643 against −0.650 for standing still. That 0.007 is the shaping for ending slightly closer to the goal, not a gain from oscillating.

Screenshots:

| Task at episode start (L2; package on a central slot, station C bright) | Carrying (package on the robot, orange LED) | Level 0 open room (no racks, no station) |
|---|---|---|
| ![](../evidence/stage5/stage5-task-start.png) | ![](../evidence/stage5/stage5-carrying.png) | ![](../evidence/stage5/stage5-level0-open-room.png) |

### 2. Regression (all PASS)
| Test | Result |
|---|---|
| Scene build | exit 0, 0 compiler warnings |
| Stage 1 validator | ALL PASS. The trigger check now expects 3 station triggers + 1 pickup trigger, each with a `TaskZone`. |
| Stage 1 Play mode, 4 areas | ALL PASS |
| Stage 2 robot movement | ALL PASS (same number of checks as before) |
| Stage 3/4 agent integration | ALL PASS, 53 checks |
| Stage 4 sensor test | ALL PASS (the pickup trigger is on the Zones layer and invisible to the rays) |

Reports: `docs/evidence/stage5/regression-*.txt`. The committed evidence of Stages 1–4 was restored after the runs, so each stage keeps its own results.

### 3. Trainer integration (standalone build, 4 areas, 30 000 steps each)
```bash
mlagents-learn config/archive/stage5/S5_integration.yaml --env builds/warehouse/WarehouseTraining.app \
  --run-id S5_integration_areas4 --num-areas 4 --no-graphics --seed 1 --results-dir results
mlagents-learn config/archive/stage5/S5_integration_level0.yaml --env builds/warehouse/WarehouseTraining.app \
  --run-id S5_integration_level0 --num-areas 4 --no-graphics --seed 1 --results-dir results
```
| Check | Default level | `level: 0` |
|---|---|---|
| Connection, behaviour `WarehouseRobot?team=0`, exit 0 | ✅ | ✅ |
| Level that reached Unity (`Warehouse/Level`) | 2 (default 4 capped, logged once) | **0** (trainer: "Parameter 'level' … value=0.0") |
| Cumulative reward | −0.69 … −0.74 (non-zero rewards arrive) | −0.69 … −0.79 |
| How episodes ended | NoProgress 80–100%, Collision 0–20%, Success 0 | NoProgress 92–98%, Success 0–8% (random pickups) |
| `Warehouse/*` tags in TensorBoard | 10 (no `CompletionTime`, since no success) | all 11 |
| ONNX inputs | `obs_0` [294], `obs_1` [8] | same |

The untrained policy acts randomly, so it mostly stands or wanders and is stopped by the no-progress rule. That is expected, and it shows the rule works during training. The few level-0 successes come from random wandering in 30 000 steps; this is **not** evidence of learning. Evidence: `trainer-*.log`, `tensorboard-*.txt`, `results/S5_integration_*`.

## Problems found during the stage
- **P8: Unity reloaded scripts during Play mode in the first test runs.** A "Define symbols changed" recompile reloaded the scripting domain after Play mode had started. That re-initialised the areas while robots were carrying packages (the package then stayed on the robot), and it restarted the test on top of the running scene.
  - Temporary logging located the cause.
  - Fixes:
    - the package's home is now a serialized reference set by the builder
    - the test waits until the editor has been idle for 10 s before entering Play
    - the test fails if a reload still happens during Play
  - Training builds never reload, so training was not affected.
- **Two first-draft test scripts did not do what they intended.** They were fixed, not the rewards:
  - The time-based oscillation drifted forward under the acceleration limit. It now oscillates by position, ±0.3 m.
  - One wrong-station route led away from the goal for more than 6 s, so the no-progress rule (correctly) ended it before it reached the station. The scenario now uses tasks where station B is on the way.
- **The first oscillation bound (0.014) was a guess.** The test now measures the largest excursion (1.04 m) and checks against 0.02 × that.

## Limitations (honest)
- **Nothing is learned yet.** The returns above come from scripted behaviours that use knowledge of the layout which the agent does not have. Training starts in Stage 7.
- **Straight-line distance shaping penalises detours around racks** (a known weakness from Stage 0). An honest route still scores far above every exploit. If training gets stuck behind racks, the planned fallback is grid path distance or less shaping.
- **Discounting:** with γ = 0.99, "approach then retreat" is worth about k·δ·(1−γ) ≈ 0.00005 per cycle in discounted terms, far below the time penalty of the same steps (0.001 per step). This is reasoned from the formula (Stage 0 §3). The tests measured undiscounted returns only.
- `MaxStep` 2000 (40 s) and the no-progress rule (6 s / 0.5 m) are checked against scripted routes only (longest honest delivery: 1051 of 2000 steps). They may be tuned in Stage 7 from training data.
- Levels 3–4 (random layouts, static obstacles, patrol robots) do not exist yet (Stages 8–9). The 500-episode reset test planned for criterion 4 is covered here for start, package and station (2400 resets). Obstacles and layouts will be added to it in Stage 8.
- The custom statistics were checked as present with plausible values in two short runs. Their behaviour during real learning is Stage 7.

## How to reproduce
```bash
U=/Applications/Unity/Hub/Editor/6000.6.3f1/Unity.app/Contents/MacOS/Unity
P=~/Projects/rl-warehouse-robot/unity/WarehouseRobot
$U -batchmode -nographics -projectPath "$P" -executeMethod WarehouseBuilder.BuildAllBatch -logFile -
$U -batchmode -projectPath "$P" -executeMethod TaskRewardTests.PlayModeBatch -logFile -
$U -batchmode -nographics -projectPath "$P" -executeMethod WarehousePlayerBuilder.BuildTrainingPlayerBatch -logFile -
```
Then the two `mlagents-learn` commands above (conda env `mlagents`). The reward test needs graphics for its screenshots and takes about 5 minutes.

**Privacy:** in the committed run folders the home path is replaced by `~` and the computer name by `host`.
