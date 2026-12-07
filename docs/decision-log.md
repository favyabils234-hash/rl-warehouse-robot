# Decision log

Important design decisions, the alternatives considered, and why we chose what we did.

| # | Date | Decision | Alternatives | Reason |
|---|---|---|---|---|
| D1 | 2026-12-02 | Project: autonomous warehouse robot (pickup and delivery) | Autonomous driving; maze explorer; planetary rover | Covers all 12 grading criteria with less physics overhead than driving; a maze is hard for a memoryless PPO agent. |
| D2 | 2026-12-02 | Unity 6 stack: Unity 6000.6.3f1 + ML-Agents 4.2.0 | Course stack (Unity 2022.3 + ML-Agents 2.0.1) | Unity 6 is already installed; same-release Unity and Python packages. |
| D3 | 2026-12-02 | ML-Agents Python from `release/4.2.0` @ `82ce499` | PyPI `mlagents==1.1.0` | PyPI version cannot be installed on Apple Silicon without compiling grpcio (P1). Same release as the Unity package. |
| D4 | 2026-12-02 | Our own `AreaGridSpawner` driven by `--num-areas` | ML-Agents `TrainingAreaReplicator` | Same verified `Academy.Instance.NumAreas` value, but a flat grid that works in Editor and builds (the replicator stacks areas vertically and runs only in builds by default). |
| D5 | 2026-12-02 | E2 changes `batch_size` only; buffer size is a separate optional experiment | Change batch and buffer together | One variable per experiment, so effects can be attributed. |
| D6 | 2026-12-02 | Distance-progress reward `k·(d_prev − d)`, honestly labelled as not potential-based for γ < 1, with exploit tests | Exact potential-based shaping `γΦ(s') − Φ(s)` | Simpler to explain; path-independent undiscounted total; terminal-state subtleties of the exact form avoided. |
| D7 | 2026-12-02 | Ray sensor `MaxRayDegrees = 360·R/(2R+1)` (171.43° for R = 10) | 180° | 180° makes the first and last rays point the same way (wasted ray). |
| D8 | 2026-12-07 | Pin `setuptools==81.0.0` | Upgrade TensorBoard (impossible: needs protobuf ≥ 6) | Keeps TensorBoard 2.20 working (P3). |
| D9 | 2026-12-07 | Unity project uses the default (built-in) render pipeline for now | Universal Render Pipeline (URP) | Simplest, works headless. To be revisited before visual polish (Stage 12), before many materials exist. |
| D10 | 2026-12-07 | Generate the warehouse with an editor script (`WarehouseBuilder`) | Hand-placed scene | Reproducible; all dimensions in one file; reusable for Stage 8 layouts. |
| D11 | 2026-12-07 | One box collider per rack (tag `Shelf`); visual parts have no colliders | Colliders on every board and box | 12 solid colliders per area instead of ~300; predictable shape for the ray sensor. |
| D12 | 2026-12-07 | 2.5 m aisles, 12 fixed package slots, all checked reachable | Narrow aisles; free random package positions | A turning robot needs ≈1 m; fixed tested slots mean random choices can never create an impossible task. |
| D13 | 2026-12-07 | Robot moved by velocity control with acceleration limits (6 m/s², 480 °/s²) | Forces (`AddForce`); `MovePosition` | Exact documented speeds, smooth motion, physics still stops the robot at walls (tested); forces depend on mass/friction, `MovePosition` can tunnel. |
| D14 | 2026-12-07 | Robot collider frictionless, hovering 5 cm, Y position and X/Z rotation frozen | Wheels with friction on the floor | No sticking, climbing or tipping; floor contact adds nothing for learning. |
| D15 | 2026-12-07 | Stage 3 agent observes only 3 proprioceptive values (own velocity, turn rate) | No observations; full Stage 4 set | Trainer needs a non-empty input; values are part of the planned vector; rays/goal stay in Stage 4. Observation size changes then, so Stage 3 models are not reused. |
| D16 | 2026-12-07 | Behavior Name `WarehouseRobot` on every robot; decision period 5; provisional `MaxStep` 2000 | Per-area names | One shared policy for all areas and processes; 10 decisions/s; 400 decisions per episode. |
| D17 | 2026-12-07 | Remove `RobotKeyboardDriver`; keyboard control via `WarehouseAgent.Heuristic()` | Keep both | Two command sources would conflict; standard ML-Agents pattern. |
| D18 | 2026-12-07 | Agent's area is a serialized reference inside the area prefab (parent lookup fallback) | Global object search | Copy-safe: each spawned copy's agent points to its own area (tested). |
| D19 | 2026-12-07 | Ray sensor: 21 rays over 360°, 12 m, sphere radius 0.25 m, horizontal at 0.3 m, 2 stacked frames | 180° spread; thin rays; tilted rays; LSTM | No blind spot behind (17.14° gaps, tested); thick rays detect a patrol robot from every angle up to 4.5 m and a package up to 3 m (coverage test); horizontal rays never hit the floor; 2 frames show motion without memory. |
| D20 | 2026-12-07 | Rays ignore the `Zones` layer (station and start-zone triggers); no "Station" tag | Detect stations by ray | Stations are goals, not obstacles; their position comes from the goal observation. Smaller input. |
| D21 | 2026-12-07 | 8 vector observations: carrying flag, goal direction (robot frame), goal distance ÷ 30 m, own velocity and turn rate, time remaining | Absolute positions; no goal information; add flag later | Robot-frame values do not depend on the area, which suits the shared policy; final size 302 fixed now, so Stage 5 changes no network shapes. The goal stands for the warehouse system giving the job; obstacle avoidance must come from the rays. |
| D22 | 2026-12-07 | Each area's package is a serialized `WarehouseArea.package` reference | Find by tag | A tag search could return another area's package (same reasoning as D18). |
