# Stage 1: The warehouse environment

Status: **implemented and tested** (2026-12-07). No robot, no RL code yet: those are Stages 2–5.

![Overview](../evidence/stage1/stage1-overview.png)

## A. Explanation

### 1. Objective (simple language)
Build the "world" the robot will live in: a walled 24 × 18 m warehouse room with storage racks, aisles, places where packages appear, three coloured delivery stations and a start zone. Then check by automatic tests that the world is correct, and that it can be copied several times for parallel training.

### 2. Why the robot needs it
In reinforcement learning the **environment** is everything outside the agent: what it can bump into, what it sees, where its goals are. The agent learns *only* from interacting with it. If the aisles are too narrow, a package is unreachable, or a trigger blocks the sensors, training fails no matter how good PPO is. So the environment must be correct, solvable and measurable **before** we add a learning agent.

### 3. Concepts and terms
| Term | Meaning here |
|---|---|
| **Environment** | The world that gives the agent observations and rewards and reacts to its actions. In ML-Agents the Unity scene is the environment. |
| **Training area** | One complete, self-contained copy of the warehouse (`WarehouseArea`). Several copies = several environments in one Unity process. |
| **GameObject / Component** | Everything in a Unity scene is a GameObject; behaviour and data are added as Components (colliders, renderers, our scripts). |
| **Prefab** | A saved, reusable GameObject template (`Rack.prefab`, `Package.prefab`, `WarehouseArea.prefab`). Change the prefab once, every copy updates. |
| **Collider** | Invisible physical shape used for collisions and sensor hits. *Solid* colliders block; *trigger* colliders only report "something entered". |
| **Tag** | A label on a GameObject (`Wall`, `Shelf`, `Obstacle`, `PatrolRobot`, `Package`). The ray sensor (Stage 4) reports *which tag* each ray hit, so tags are how the robot tells objects apart. |
| **Layer** | A group used to include/exclude objects from physics queries. Our `Zones` layer holds trigger volumes so the sensor rays can ignore them. |
| **Editor script** | C# code that runs inside the Unity Editor (not in the game) to build things. `WarehouseBuilder` generates the whole area from code. |
| **Reachability** | Whether the robot can physically drive from the start zone to a place without hitting anything. |

### 4. Architecture
```
Training.unity
├── WarehouseArea  (WarehouseArea.cs: size, package slots, stations, start zone)
│   ├── Floor, Walls (tag Wall), kick-plate stripes
│   ├── Racks/Rack_0..5   (Rack.prefab: ONE solid collider, tag Shelf, + collider-free visuals)
│   ├── PackageSlots/Slot_00..11   (empty markers in the aisles)
│   ├── Package           (Package.prefab, tag Package, at Slot_00 for now)
│   ├── DeliveryStations/Station_A,B,C  (pad + wall sign + trigger "Zone" on layer Zones)
│   └── start-zone outline + "START" label
├── AreaSpawner    (AreaGridSpawner.cs from Stage 0b: copies the area N times, 50 m apart)
├── Main Camera, Directional Light
```
- `WarehouseBuilder` (editor) **creates** all of this. Re-running it rebuilds identically.
- `WarehouseArea` (runtime) **describes** one area so later scripts can ask "where are the slots / stations / start zone *of my area*?".
- `AreaGridSpawner` **duplicates** the area. Because each copy has its own `WarehouseArea`, each copy is an independent environment.
- `WarehouseValidator` (editor) **tests** it and writes the results to `docs/evidence/stage1/`.

Layout (north at top, 1 character ≈ 1 m):
```
 ┌────────────────────────┐
 │   [A]     [B]     [C]   │  stations, z = +7.5
 │      north cross-aisle  │
 │  ███   ███   ███        │  rack band, z = +2.5   (racks 5 m × 2 m, 2.5 m aisles)
 │      central cross-aisle│
 │  ███   ███   ███        │  rack band, z = −2.5
 │      south open area    │
 │       [  START  ]       │  start zone, z = −7
 └────────────────────────┘
```
Package slots: one in front of each long face of each rack (6 racks × 2 faces = 12), 0.7 m out into the aisle.

### 5. Files
| File | New/changed | Purpose |
|---|---|---|
| `Assets/_Project/Scripts/Environment/WarehouseArea.cs` | new | Data for one area + Scene-view gizmos (slots, start zone) |
| `Assets/_Project/Editor/WarehouseBuilder.cs` | new | Generates tags/layer, materials, prefabs, area and `Training.unity` |
| `Assets/_Project/Editor/WarehouseValidator.cs` | new | Structure + reachability test, screenshots, Play-mode test |
| `Assets/_Project/Shaders/TextDepthTested.shader` | new | Lets station letters be hidden behind walls (see P6) |
| `Assets/_Project/Scenes/Training.unity` | generated | Training scene |
| `Assets/_Project/Prefabs/{WarehouseArea,Rack,Package}.prefab` | generated | Reusable parts |
| `Assets/_Project/Materials/*.mat` | generated | Colours (built-in Standard shader) |
| `ProjectSettings/TagManager.asset` | changed | 5 tags + layer 8 `Zones` |

### 6. Contribution to the Grade 5 criteria
- **1 (3D environment):** walls, floor markings, racks with boxes, packages, coloured stations, start zone. Robot (Stage 2), static obstacles (Stage 8) and moving robots (Stage 9) still to come.
- **2 (complexity):** aisles and cross-aisles create real navigation choices; 12 slots × 3 stations give 36 task combinations even before random layouts.
- **3 (parallel environments):** the area is self-contained, so the spawner can copy it; tested with 4 copies in Play mode.
- **5 (sensors):** the five sensor tags and the `Zones` layer exist now, so Stage 4 can configure the ray sensor directly.
- **12 (GitHub):** Stage 1 commit.

### 7. Difficulties, decisions, alternatives
| Decision | Chosen | Alternative | Why |
|---|---|---|---|
| How to build the scene | Editor script (`WarehouseBuilder`) | Hand-place objects with the mouse | Reproducible, every dimension documented in one file, easy to change aisle widths; Stage 8 layouts can reuse it. Downside: you must read code to see the design, so this document and the screenshots explain it. |
| Rack collision shape | One box collider per rack | A collider on every board/box | One clean shape for physics and rays; 12 solid colliders per area instead of ~300 → cheaper with 8+ areas. The robot cannot drive under shelves anyway. |
| Aisle width | 2.5 m | 1.5–2 m (realistic, harder) | Robot sweeps ≈1 m when turning; 2.5 m leaves ±0.75 m. Narrower aisles can be a later difficulty if needed. |
| Package positions | 12 fixed slots in open aisles | Fully random positions | Every slot is tested reachable once, so randomly choosing slots (Stage 5) can never create an impossible task. |
| Trigger volumes | On layer `Zones` | Default layer | ML-Agents' ray casts hit triggers by default; on their own layer the sensor can ignore them (decision D7 in planning). |
| Visuals | Built-in pipeline, simple materials | URP, imported asset packs | Fast, works headless; polish in Stage 12 (D9). |

## C. Tests and results

| Test | What it checks | Why it matters | Result |
|---|---|---|---|
| Headless build (`WarehouseBuilder.BuildAllBatch`) | Code compiles, scene + prefabs are generated | The world exists and is reproducible | exit 0, 0 compiler warnings |
| Structure checks (`ValidateBatch`) | 5 tags + `Zones` layer exist; 4 walls, 6 racks, 12 slots, 3 stations, 1 package; every solid collider tagged; all triggers on `Zones` | Sensors (Stage 4) depend on correct tags; an untagged collider would be "invisible" to the robot's understanding | **35/35 PASS** ([validation.txt](../evidence/stage1/validation.txt)) |
| Aisle width | Narrowest gap between racks | The robot must physically fit | 2.50 m |
| Reachability flood-fill | On a 0.25 m grid, where a 0.5 m-radius robot fits; flood from the start zone; every slot and station must be reached | Guarantees every task is solvable: no "impossible episodes" that would teach the agent nonsense | 4552 free cells, **all** reachable; 12/12 slots, 3/3 stations reachable ([map](../evidence/stage1/reachability-map.txt)) |
| Screenshots (`ScreenshotsBatch`) | Renders 5 views | Visual evidence for criterion 1 | 5 PNGs in `docs/evidence/stage1/` |
| Play-mode test (`PlayModeBatch`) | Enters Play with 4 areas: 4 copies exist, 50 m apart, each with its own slots, no errors from our/ML-Agents code | Proves the environment runs in Unity (not only compiles) and copies are independent | **PASS** ([playmode-test.txt](../evidence/stage1/playmode-test.txt), [screenshot](../evidence/stage1/stage1-parallel-areas.png)) |

**Limitations / honest notes**
- One error was logged during Play by Unity's own Search indexer (`UnityEditor.Search.SearchDatabase`), not by project code (P5). The test lists it separately rather than hiding it.
- First render showed station letters through shelves; fixed with a depth-tested text shader (P6).
- The Play-mode test ran without a trainer, so `AreaGridSpawner` used its fallback count (4). Copies driven by `--num-areas` were already tested in Stage 0b.
- Renderer count is 314 per area. Training uses `--no-graphics`, so this only affects Editor viewing.

![Four areas](../evidence/stage1/stage1-parallel-areas.png)

## D. Teaching

### What we built, in plain words
A generator that builds one small warehouse room from code, a script that describes the room's important places, and a set of tests that prove the room is correct, solvable and copyable.

### How the pieces interact
1. You run **RL Warehouse → Build Warehouse (Stage 1)**. `WarehouseBuilder` adds tags/layer, creates materials, builds the rack and package prefabs, assembles the area, saves it as a prefab and saves `Training.unity`.
2. When you press Play, `AreaGridSpawner.Awake` (runs early, `DefaultExecutionOrder(-100)`) asks ML-Agents how many areas to make (`--num-areas`, or the fallback) and instantiates copies 50 m apart.
3. Each copy carries its own `WarehouseArea`, whose slot and station references point to **its own** children (the test checks this). In Stage 5 the agent will ask *its* area for a slot and a station each episode.

### Code worth understanding
- `WarehouseBuilder.BuildRackPrefab`: one `BoxCollider` with tag `Shelf` on the root; all visual parts made with `Visual(...)`, which **deletes their colliders**.
- `WarehouseBuilder.BuildStation`: the trigger lives on a child on layer 8 (`Zones`), `isTrigger = true`.
- `WarehouseValidator.BuildFreeGrid` + `FloodFill`: a capsule of the robot's turning radius is tested at every grid cell (`Physics.OverlapCapsule`), then a breadth-first search spreads from the start cell to neighbours that are free.

### Questions your lecturer might ask
1. **"Why didn't you just place a target in an empty room?"** The criterion asks for meaningful complexity. Racks create aisles, so the shortest path is not a straight line; the robot must use its sensors to go around obstacles, and there are 36 slot/station combinations.
2. **"How do you know every episode is solvable?"** The reachability test: a flood-fill over a 0.25 m grid using the robot's 0.5 m turning radius shows all 12 slots and 3 stations are reachable from the start zone. Packages only ever appear at those tested slots.
3. **"What makes your parallel areas independent?"** Each copy has its own colliders, slots, stations and (later) its own robot and reset. They are 50 m apart; the room is 24 m wide and rays reach 12 m, so nothing can cross between them. The Play test checks that copies don't share references.
4. **"Why tags and layers?"** Tags tell the ray sensor *what* it hit (wall vs. shelf vs. package), which becomes part of the observation. Layers decide *whether* a ray can hit something; trigger zones are excluded so they don't look like walls.
5. **"Why one collider per rack?"** Simpler and cheaper physics, and a predictable shape for the sensor. Visual detail doesn't need collision.
6. **"Why generate the scene with code?"** Reproducibility: the same command recreates the exact environment, and all dimensions are documented in one place.

### Understanding check
1. If you added a new rack but forgot to tag it, what would the robot's sensor report when a ray hits it?
2. Why must the station trigger *not* be on the Default layer?
3. Why does the reachability test use a 0.5 m radius when the robot is 0.7 m wide?
4. What would happen to parallel training if two areas were only 20 m apart?
5. Which script would you change to make the aisles 2 m wide, and which test would tell you if that broke something?

<details><summary>Answers</summary>

1. It would be detected as an untagged hit (just "something at distance d"), so the robot can't tell what it is; the validator's "all solid colliders tagged" check would fail.
2. Ray casts hit triggers, so the robot would "see" an invisible wall at every station.
3. A 0.7 × 0.7 m square sweeps a circle of radius ≈ 0.49 m when it rotates.
4. Rooms are 24 m wide, so they would overlap physically; robots and rays could interact across areas, so they would no longer be independent environments.
5. `RackColumnX` / `RackLength` in `WarehouseBuilder.cs`; the validator's aisle-width and reachability checks.
</details>

## How to reproduce
In the Unity Editor: **RL Warehouse → Build Warehouse (Stage 1)**, then **RL Warehouse → Tests → Validate Warehouse (Stage 1)**. Headless:
```bash
U=/Applications/Unity/Hub/Editor/6000.6.3f1/Unity.app/Contents/MacOS/Unity
P=~/Projects/rl-warehouse-robot/unity/WarehouseRobot
$U -batchmode -nographics -projectPath "$P" -executeMethod WarehouseBuilder.BuildAllBatch -logFile -
$U -batchmode -nographics -projectPath "$P" -executeMethod WarehouseValidator.ValidateBatch -logFile -
$U -batchmode -projectPath "$P" -executeMethod WarehouseValidator.ScreenshotsBatch -logFile -
$U -batchmode -projectPath "$P" -executeMethod WarehouseValidator.PlayModeBatch -logFile -
```
