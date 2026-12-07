# Stage 2: The robot and its three continuous actions

Status: **implemented and tested** (2026-12-07). The robot moves; nothing learns yet (ML-Agents agent = Stage 3).

![Robot](../evidence/stage2/stage2-robot-closeup.png)

## A. Explanation

### 1. Objective (simple language)
Give the warehouse a robot body and a "motor controller" that takes **three numbers between −1 and +1** and turns them into movement: drive forward/back, slide left/right, and rotate. Then measure that each number really does what it should.

### 2. Why the robot needs it
In Stage 3 the PPO policy (a neural network) will output exactly three continuous numbers every decision. Those numbers mean nothing until something converts them into motion. If this conversion is unstable (robot jitters, tips over, passes through walls) or one action does nothing, the agent cannot learn, and criteria 6 and 7 would not be genuinely met. So we build and verify the body **before** connecting it to learning.

### 3. Concepts and terms
| Term | Meaning here |
|---|---|
| **Action space** | The set of things the agent can do. Ours: 3 continuous values, each in [−1, 1]. |
| **Continuous vs discrete actions** | Discrete = choose one of N buttons (e.g. "left"). Continuous = any real value (e.g. "0.37 of full speed"). PPO in ML-Agents outputs a Gaussian (mean + spread) per continuous action and samples from it; values are clipped to [−1, 1]. |
| **Omnidirectional / mecanum drive** | Wheels with angled rollers that let a robot move sideways without turning. Real warehouse robots use this. It is why "strafe" is a meaningful third action, not a made-up one. |
| **Rigidbody** | Unity's physics body: it has mass and velocity and collides with other colliders. |
| **FixedUpdate** | Called every physics step (0.02 s = 50 Hz). Physics changes belong here, not in `Update` (which runs every rendered frame). |
| **Local vs world frame** | "Forward" means the robot's own facing direction (local); Unity moves it in world coordinates. `body.rotation * localVector` converts. |
| **Acceleration limit** | Speed changes gradually (6 m/s²) instead of jumping, so motion is smooth and physically believable. |
| **Constraints** | Freezing X/Z rotation (no tipping) and Y position (stays on the floor). |

### 4. Architecture
```
Robot (prefab, tag Robot)
├── BoxCollider 0.7 × 0.4 × 0.7 m, PhysicsMaterial "RobotNoFriction"
├── Rigidbody (30 kg, no gravity, Y position + X/Z rotation frozen, interpolated)
├── RobotMover          ← converts (forward, strafe, turn) into velocity + turn rate
├── RobotKeyboardDriver ← W/S, D/A, E/Q → RobotMover.SetCommand   (manual testing only)
└── visuals (no colliders): chassis, yellow deck, bumper, blue front light, lidar puck, status LED, 4 wheels
```
Data flow now: **keyboard → `SetCommand` → `FixedUpdate` → Rigidbody**.
Data flow from Stage 3: **PPO policy → `OnActionReceived` → `SetCommand` → `FixedUpdate` → Rigidbody**. `RobotMover` doesn't change; only the caller does. That separation (physics in one script, RL in another) is deliberate so each can be explained and tested alone.

**The mapping** (inside `FixedUpdate`, every 0.02 s):
| Action | Value | Target | How it is applied |
|---|---|---|---|
| a0 forward | −1 … +1 | `a0 × 2.5 m/s` along robot forward | velocity moves toward target by ≤ 6 m/s² × dt |
| a1 strafe | −1 … +1 | `a1 × 1.5 m/s` along robot right | (same vector as above) |
| a2 turn | −1 … +1 | `a2 × 120 °/s` about the vertical axis | angular velocity moves toward target by ≤ 480 °/s² × dt |

Forward and strafe are added into one target velocity, so diagonal motion is possible; turning is independent, so the robot can drive and turn at the same time (an arc).

### 5. Files
| File | New/changed | Purpose |
|---|---|---|
| `Scripts/Robot/RobotMover.cs` | new | The 3-action → physics conversion; exposes `LocalVelocity` and `TurnRate` (observations in Stage 4) and `ResetMotion` (episode reset in Stage 5) |
| `Scripts/Robot/RobotKeyboardDriver.cs` | new (removed in Stage 3, replaced by `WarehouseAgent.Heuristic()`) | Manual keyboard control for testing |
| `Editor/WarehouseBuilder.cs` | changed | Builds `Robot.prefab`, adds tag `Robot`, places one robot in each area's start zone |
| `Editor/WarehouseValidator.cs` | changed | Ignores the robot's own collider in the "tagged" and reachability checks |
| `Editor/RobotMoverTests.cs` | new | Automated Play-mode measurement of every action + screenshots |
| `Prefabs/Robot.prefab`, `Materials/Robot*.mat`, `Materials/RobotNoFriction.physicMaterial` | generated | Robot assets |

### 6. Contribution to the Grade 5 criteria
- **6 (continuous actions):** all control is continuous in [−1, 1]; the test shows proportional response (0.5 → exactly half speed).
- **7 (≥ 3 action dimensions):** three independent, meaningful actions, each measured to produce its own motion with no side effects on the others.
- **1 (3D environment):** the robot is now part of every warehouse area.

### 7. Difficulties, decisions, alternatives
| Decision | Chosen | Alternative | Why |
|---|---|---|---|
| How to move | Set velocity toward a target with an acceleration limit | Apply forces (`AddForce`) | Forces make top speed depend on mass, drag and friction → harder to tune and explain. Velocity control gives exact, documented speeds and still collides properly. |
| Setting position directly (`MovePosition`) | No | Yes | Teleport-style movement can push through walls; velocity lets the physics solver stop the robot at walls (tested). |
| Drive type | Mecanum (strafe) | Differential drive (forward + turn only) | Criterion 7 needs 3 *meaningful* actions; sideways motion is real for warehouse robots and useful in narrow aisles. |
| Friction | None on the robot collider; collider hovers 5 cm | Normal friction, wheels touching | With friction the robot can stick or climb walls and floor contact adds noise; nothing is gained for learning. |
| Strafe slower (1.5 m/s) than forward (2.5 m/s) | Yes | Same speed | Matches real mecanum behaviour and gives the agent a reason to face where it goes, which suits the forward-weighted ray sensor later. |

## C. Tests and results

`RobotMoverTests.PlayModeBatch` creates an empty test floor, puts the robot at the origin facing +z, and holds each command for a fixed time. It then **measures** speed in the robot's own frame, turn rate, displacement and tilt. Full output: [robot-mover-test.txt](../evidence/stage2/robot-mover-test.txt), trajectory (one row per 0.02 s physics step): [robot-mover-trajectory.csv](../evidence/stage2/robot-mover-trajectory.csv).

| Phase (command) | Measured | Expected | Result |
|---|---|---|---|
| forward +1 (2 s) | 2.500 m/s forward, 0.000 sideways, 0.0 °/s; moved 4.50 m | 2.5 m/s; 2×2.5 − ramp 0.52 m = 4.48 m | PASS |
| backward −1 | −2.500 m/s, no drift | −2.5 m/s | PASS |
| strafe right +1 | 1.500 m/s right, 0.000 forward, yaw 0° | 1.5 m/s | PASS |
| strafe left −1 | −1.500 m/s, no forward/turn | −1.5 m/s | PASS |
| turn clockwise +1 | 119.9 °/s, moved 0.000 m | 120 °/s on the spot | PASS |
| turn anticlockwise −1 | −119.9 °/s, moved 0.000 m | −120 °/s | PASS |
| half forward +0.5 | 1.250 m/s | half of max | PASS (proportional) |
| clamped +5 | 2.500 m/s | same as +1 | PASS (clamping) |
| forward + turn (1.5 s) | yaw 166°, 2.18 m to the right | curved path, radius ≈ 1.19 m | PASS |
| stop (command 0 after full speed) | 2.50 → 0.000 m/s in 0.6 s | ≈ 0.42 s at 6 m/s² | PASS |
| drive into wall 3 m ahead (3 s) | front at 2.850 m = wall face 2.850 m, speed 0 | stops, no tunnelling | PASS |
| whole run | max tilt 0.000°, height error 0.0000 m, 0 project errors | stable | PASS |

**23/23 checks passed.** Re-run after adding the robot: Stage 1 validation still passes (the robot is ignored as an obstacle to itself), and the 4-area Play test still passes.

**Limitations / honest notes**
- The "clockwise" phase prints a yaw change of −134°: the robot turned ≈ 226°, which `DeltaAngle` reports as −134°. The turn *rate* (119.9 °/s) is the checked value.
- The **keyboard driver compiles but I did not press keys myself** (tests run headless). To try it: open `Assets/_Project/Scenes/Training.unity`, press Play, click the Game view, use W/S, A/D, Q/E. The automated test drives the same `SetCommand` method the keyboard uses.
- Collisions don't end anything yet: the robot simply stops at a wall. Collision penalties and episode ends are Stage 5.

![Robot in the warehouse](../evidence/stage2/stage2-robot-in-warehouse.png)

## D. Teaching

### What we built, in plain words
A small yellow-and-black warehouse robot whose movement is controlled by three dials from −1 to +1. The test proves each dial does exactly one thing, by exactly the planned amount, without tipping or passing through walls.

### How the pieces interact
1. Something calls `RobotMover.SetCommand(forward, strafe, turn)`; values are clamped to [−1, 1] and stored. (Now: the keyboard driver every frame. From Stage 3: the agent every decision.)
2. Every physics step, `FixedUpdate` turns the stored commands into a target velocity (robot frame → world frame with `body.rotation * targetLocal`) and a target turn rate, and moves the Rigidbody's actual values toward them by at most the acceleration limit.
3. The physics engine moves the body and resolves collisions; constraints keep it upright and on the floor.

### Code worth understanding
```csharp
Vector3 targetLocal = new Vector3(strafeCommand * maxStrafeSpeed, 0f, forwardCommand * maxForwardSpeed);
Vector3 targetWorld = body.rotation * targetLocal;                 // robot frame -> world frame
body.linearVelocity = Vector3.MoveTowards(current, targetWorld, linearAcceleration * dt);
```
`MoveTowards` changes the velocity by at most `6 m/s² × 0.02 s = 0.12 m/s` per step, which is the acceleration limit.

### Questions your lecturer might ask
1. **"Why are your actions continuous rather than discrete?"** Driving is naturally continuous: the robot can go at 37 % speed or turn gently, which gives smoother, more efficient paths. The criterion also requires it. PPO handles continuous actions by outputting a Gaussian per action dimension.
2. **"Is the third action really meaningful, or did you add it to reach three?"** Strafing is a real capability of mecanum warehouse robots. The test shows strafe produces 1.5 m/s sideways with zero forward motion and zero turning, which no combination of the other two actions can do instantly.
3. **"Why not apply forces?"** Velocity control gives exact, documented top speeds independent of mass and friction, and is easier to analyse. The acceleration limit keeps it physically smooth, and the physics engine still handles collisions (tested at the wall).
4. **"What happens if the network outputs 5?"** ML-Agents clips continuous actions to [−1, 1], and `SetCommand` clamps again. The test with +5 gives exactly the +1 speed.
5. **"Why FixedUpdate?"** Physics runs at a fixed 50 Hz. Changing velocities there keeps behaviour identical regardless of frame rate, which matters because training runs without graphics at very different speeds.

### Understanding check
1. The robot faces east (+x). It receives (forward 0, strafe +1, turn 0). Which world direction does it move, and how fast?
2. Why does the robot need 0.42 s to stop from full speed?
3. What would happen if we removed the X/Z rotation constraints?
4. In Stage 3, which method will the agent call, and which script will *not* need to change?
5. Why is friction set to zero on the robot's collider?

<details><summary>Answers</summary>

1. Robot's right when facing +x is −z (south), at 1.5 m/s.
2. Deceleration is limited to 6 m/s²: 2.5 / 6 ≈ 0.42 s.
3. Collisions could tip or roll the robot, making movement unpredictable and the observations meaningless.
4. `RobotMover.SetCommand`; `RobotMover` itself doesn't change.
5. So it can't stick to or climb walls, and floor contact adds no noise; velocity control already sets the motion.
</details>

## How to reproduce
Menu: **RL Warehouse → Build Warehouse (Stage 1)** (also builds the robot), **RL Warehouse → Tests → Robot Mover Test (Stage 2)**. Headless:
```bash
U=/Applications/Unity/Hub/Editor/6000.6.3f1/Unity.app/Contents/MacOS/Unity
P=~/Projects/rl-warehouse-robot/unity/WarehouseRobot
$U -batchmode -nographics -projectPath "$P" -executeMethod RobotMoverTests.PlayModeBatch -logFile -
```
