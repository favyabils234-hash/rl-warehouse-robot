# Stage 8: Shelves, obstacles and random layouts (levels 2–3)

**Goal:** make the warehouse harder and less predictable. The new features are rack layouts that change between episodes, random pallets on the floor, and one layout held back for testing generalisation. Then train and evaluate the robot on levels 2 and 3. Criteria advanced: 1 (3D environment), 2 (complexity), 4 (random components).

These are again **pilot runs** with the E0 draft hyperparameters and one seed. They measure how many steps the new levels need and whether the robot can learn them. The experiments come in Stages 10–11.

## What was implemented
| File | Purpose |
|---|---|
| `Scripts/Environment/WarehouseLayouts.cs` (new) | The 4 rack layouts and the pallet rules, in area-local metres. **Layouts:** 0 standard (= the Stage 1 room), 1 staggered, 2 wide-middle, 3 offset (held back). Each layout is the same 6 racks at different positions; the 12 package slots move with their racks. **Pallets:** `SampleObstacles` draws 0–6 pallets (1.2 × 1.0 m, 0° or 90°) and accepts a set only if two things hold. First, the placement rules: 0.4 m from racks, 1 m from stations and start zone, 1.5 m from the package slot, 0.6 m between pallets. Second, a grid search over 0.25 m cells for the robot centre, with walls, racks and pallets inflated by the 0.5 m robot clearance, finds a path start → package → assigned station. Otherwise it redraws (30 attempts, then one pallet fewer). |
| `Scripts/Environment/WarehouseArea.cs` | `EpisodeTask` gains `layout` and `obstacles`, and value equality that includes the pallet list. `HighestImplementedLevel` = 3. `SampleTask(level, layoutOverride)`: the Stage 5 draws come first and unchanged (levels 0–1 produce exactly the same tasks as before). Then level 3 draws a training layout 0–2, an override can force a layout, and levels ≥ 2 draw the pallets. `ApplyTask` moves racks and slots to the layout and places the pooled pallets. |
| `Scripts/Agent/WarehouseStats.cs`, `WarehouseAgent.cs` | Episode summary records layout and pallet count; new TensorBoard statistic `Warehouse/Obstacles` (mean pallets per episode). |
| `Editor/WarehouseBuilder.cs` | Rack safety outlines are now children of their rack (they move with the layout). New `Obstacles` group with 6 pooled pallets per area (inactive until used): tag `Obstacle`, one box collider 1.2 × 1.1 × 1.0 m, wooden base, 8 cardboard boxes and a stretch-wrap band. The ray sensor already detected the `Obstacle` tag, and it already counted as a collision (Stage 4/5). |
| `Editor/PolicyEvaluation.cs` | New `-evalLayout N` forces a rack layout (used for the held-back layout 3). The CSV gains `layout` and `obstacles` columns; the summary shows layouts used and success by pallet count. |
| `Editor/Stage8LayoutTests.cs` (new) | Independent test of layouts and pallets with the real colliders (see Tests). |
| `Editor/TaskRewardTests.cs` | The Stage 5 scripted-route scenarios now remove the pallets from their level-2 tasks (D40). The policies follow fixed routes around the standard racks, which pallets could block; their purpose is to test the reward logic. |
| `config/stage8/S8_pilot_L2.yaml`, `S8_pilot_L3.yaml` (new) | Pilot runs: the E0 draft hyperparameters with `level` 2 (6 M steps) or 3 (4 M steps). |
| `config/E0_baseline_draft.yaml` | Curriculum extended with the level-3 lesson (see Curriculum). |

### Levels after this stage
| Level | Racks | Pallets | Task |
|---|---|---|---|
| 0 | none | none | reach the package |
| 1 | none | none | collect and deliver to the assigned station |
| 2 | standard layout 0 | 0–6, random | collect and deliver |
| 3 | random training layout 0–2 | 0–6, random | collect and deliver |
| held back | layout 3 (never in training) | 0–6, random | evaluation only (`-evalLevel 3 -evalLayout 3`) |

Screenshots (pallets as drawn for a sample task; top views in [`docs/evidence/stage8/`](../evidence/stage8/)):

![Layout 0 with pallets](../evidence/stage8/stage8-layout0-perspective.png)
![Held-back layout 3 with pallets](../evidence/stage8/stage8-layout3-perspective.png)

| Layout 0 standard | Layout 1 staggered | Layout 2 wide-middle | Layout 3 held back |
|---|---|---|---|
| ![](../evidence/stage8/stage8-layout0-top.png) | ![](../evidence/stage8/stage8-layout1-top.png) | ![](../evidence/stage8/stage8-layout2-top.png) | ![](../evidence/stage8/stage8-layout3-top.png) |

### How to run
```bash
U=/Applications/Unity/Hub/Editor/6000.6.3f1/Unity.app/Contents/MacOS/Unity
# rebuild scene + prefabs (pallets), the layout/pallet test, the training player
$U -batchmode -nographics -quit -projectPath unity/WarehouseRobot -executeMethod WarehouseBuilder.BuildAllBatch -logFile -
$U -batchmode -projectPath unity/WarehouseRobot -executeMethod Stage8LayoutTests.RunBatch -logFile -
$U -batchmode -nographics -quit -projectPath unity/WarehouseRobot -executeMethod WarehousePlayerBuilder.BuildTrainingPlayerBatch -logFile -
conda activate mlagents
mlagents-learn config/stage8/S8_pilot_L2.yaml --env builds/warehouse/WarehouseTraining.app \
  --num-envs 6 --num-areas 8 --no-graphics --run-id S8_pilot_L2 --initialize-from S7_pilot_L1 --seed 1
mlagents-learn config/stage8/S8_pilot_L3.yaml --env builds/warehouse/WarehouseTraining.app \
  --num-envs 6 --num-areas 8 --no-graphics --run-id S8_pilot_L3 --initialize-from S8_pilot_L2 --seed 1
# evaluation on the held-back layout: level 3 with layout forced to 3
$U -batchmode -projectPath unity/WarehouseRobot -executeMethod PolicyEvaluation.RunBatch \
  -evalModel results/S8_pilot_L3/WarehouseRobot.onnx -evalName S8_L3model_on_heldback -evalLevel 3 -evalLayout 3 -evalEpisodes 200
```
