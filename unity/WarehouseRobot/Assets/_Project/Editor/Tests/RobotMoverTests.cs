using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Stage 2 tests: drives the Robot prefab with fixed commands in Play mode and MEASURES what each
/// action does (speed, sideways drift, turn rate, tilt), on an open test floor away from the warehouse.
///
///   RobotMoverTests.PlayModeBatch – runs all phases, writes docs/evidence/stage2/robot-mover-test.txt
///                                   and a trajectory CSV, exits 0 (all pass) or 1.
///   RobotMoverTests.ScreenshotsBatch – close-up renders of the robot in the warehouse.
/// </summary>
public static class RobotMoverTests
{
    const string Key = "RobotMoverTests.Running";
    static string RepoRoot => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
    static string EvidenceDir => Path.Combine(RepoRoot, "docs", "evidence", "stage2");

    // One test phase: hold a command for some seconds, then judge the result.
    struct Phase
    {
        public string name;
        public Vector3 command;    // (forward, strafe, turn)
        public float seconds;
        public bool resetPose;     // teleport back to the start pose first
        public Phase(string n, Vector3 c, float s, bool reset = true) { name = n; command = c; seconds = s; resetPose = reset; }
    }

    static readonly Phase[] Phases =
    {
        new Phase("forward +1", new Vector3(1, 0, 0), 2f),
        new Phase("backward -1", new Vector3(-1, 0, 0), 2f),
        new Phase("strafe right +1", new Vector3(0, 1, 0), 2f),
        new Phase("strafe left -1", new Vector3(0, -1, 0), 2f),
        new Phase("turn clockwise +1", new Vector3(0, 0, 1), 2f),
        new Phase("turn anticlockwise -1", new Vector3(0, 0, -1), 2f),
        new Phase("half forward +0.5", new Vector3(0.5f, 0, 0), 2f),
        new Phase("clamped forward +5", new Vector3(5, 0, 0), 2f),
        new Phase("forward + turn (arc)", new Vector3(1, 0, 1), 1.5f),
        new Phase("forward then stop", new Vector3(1, 0, 0), 1.5f),
        new Phase("stop (command 0)", Vector3.zero, 0.6f, reset: false),
        new Phase("drive into wall", new Vector3(1, 0, 0), 3f),
    };

    // =====================================================================================

    [MenuItem("RL Warehouse/Tests/Robot Mover Test (Stage 2)")]
    public static void Run()
    {
        // A fresh, unsaved scene: light, 60 x 60 m floor, one robot, one test wall 3 m ahead.
        EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
        var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.name = "Floor";
        floor.transform.position = new Vector3(0f, -0.1f, 0f);
        floor.transform.localScale = new Vector3(60f, 0.2f, 60f);

        var robotPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(WarehouseBuilder.RobotPrefabPath);
        var robot = (GameObject)PrefabUtility.InstantiatePrefab(robotPrefab);
        robot.transform.position = Vector3.zero;
        // This test measures RobotMover alone, so the ML-Agents components (Stage 3) are removed from
        // this temporary copy: otherwise the agent's decisions would overwrite the test commands.
        Object.DestroyImmediate(robot.GetComponent<Unity.MLAgents.DecisionRequester>());
        Object.DestroyImmediate(robot.GetComponent<WarehouseAgent>());
        Object.DestroyImmediate(robot.GetComponent<Unity.MLAgents.Policies.BehaviorParameters>());

        var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
        wall.name = "TestWall";
        wall.tag = "Wall";
        wall.transform.position = new Vector3(0f, 1.25f, 20f);   // moved in front of the robot only for the wall phase
        wall.transform.localScale = new Vector3(6f, 2.5f, 0.3f);

        SessionState.SetBool(Key, true);
        EditorApplication.isPlaying = true;
    }

    public static void PlayModeBatch() => Run();

    [InitializeOnLoad]
    static class Runner
    {
        static int phaseIndex = -1;
        static float phaseStart;
        static Vector3 startPos;
        static float startYaw;
        static float maxTilt, maxHeightError;
        static readonly StringBuilder Report = new StringBuilder();
        static readonly StringBuilder Csv = new StringBuilder("phase,time_s,x,z,yaw_deg,local_vx,local_vz,turn_rate_deg_s\n");
        static readonly List<string> Errors = new List<string>();
        static int failures;
        static RobotMover mover;
        static Rigidbody body;
        static Transform wall;
        static float stopStartSpeed;
        static float lastLoggedPhysicsTime = -1f;

        static Runner()
        {
            if (!SessionState.GetBool(Key, false)) return;
            Application.logMessageReceived += (msg, stack, type) =>
            {
                if ((type == LogType.Error || type == LogType.Exception) && !stack.Contains("UnityEditor.Search."))
                    Errors.Add($"{type}: {msg}");
            };
            EditorApplication.update += Tick;
        }

        static void Check(bool ok, string what)
        {
            Report.AppendLine($"{(ok ? "PASS" : "FAIL")}  {what}");
            if (!ok) failures++;
        }

        static float Yaw => body.rotation.eulerAngles.y;

        static void Tick()
        {
            if (!EditorApplication.isPlaying) return;
            if (mover == null)
            {
                mover = Object.FindAnyObjectByType<RobotMover>();
                body = mover.GetComponent<Rigidbody>();
                wall = GameObject.Find("TestWall").transform;
                Report.AppendLine($"Robot settings: forward {mover.maxForwardSpeed} m/s, strafe {mover.maxStrafeSpeed} m/s, " +
                                  $"turn {mover.maxTurnSpeed} deg/s, accel {mover.linearAcceleration} m/s2, physics step {Time.fixedDeltaTime} s");
                StartPhase(0);
                return;
            }

            // Continuous stability monitoring + trajectory log.
            Vector3 e = body.rotation.eulerAngles;
            maxTilt = Mathf.Max(maxTilt, Mathf.Abs(Mathf.DeltaAngle(0f, e.x)), Mathf.Abs(Mathf.DeltaAngle(0f, e.z)));
            maxHeightError = Mathf.Max(maxHeightError, Mathf.Abs(body.position.y));
            float t = Time.time - phaseStart;
            Vector3 lv = mover.LocalVelocity;
            if (Time.fixedTime != lastLoggedPhysicsTime)   // one row per physics step, not per editor frame
            {
                lastLoggedPhysicsTime = Time.fixedTime;
                Csv.AppendLine(string.Join(",", Phases[phaseIndex].name, F(t), F(body.position.x), F(body.position.z), F(Yaw),
                                       F(lv.x), F(lv.z), F(mover.TurnRate)));
            }

            if (t < Phases[phaseIndex].seconds) return;
            Judge(Phases[phaseIndex]);
            if (phaseIndex + 1 < Phases.Length) { StartPhase(phaseIndex + 1); return; }
            Finish();
        }

        static void StartPhase(int index)
        {
            phaseIndex = index;
            Phase p = Phases[index];
            if (p.resetPose)
            {
                mover.ResetMotion();
                body.position = Vector3.zero;
                body.rotation = Quaternion.identity;
                mover.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                // The wall stands 3 m ahead only during the wall phase.
                wall.position = p.name == "drive into wall" ? new Vector3(0f, 1.25f, 3f) : new Vector3(0f, 1.25f, 20f);
                Physics.SyncTransforms();
            }
            if (p.name.StartsWith("stop")) stopStartSpeed = body.linearVelocity.magnitude;
            startPos = body.position;
            startYaw = Yaw;
            mover.SetCommand(p.command.x, p.command.y, p.command.z);
            phaseStart = Time.time;
        }

        static void Judge(Phase p)
        {
            Vector3 lv = mover.LocalVelocity;           // x = right, z = forward
            float turnRate = mover.TurnRate;
            Vector3 d = body.position - startPos;        // start pose faces +z, so d.z = forward, d.x = right
            float yawChange = Mathf.DeltaAngle(startYaw, Yaw);
            Report.AppendLine($"--- {p.name}: command {p.command}, {p.seconds} s -> local velocity (right {lv.x:F3}, fwd {lv.z:F3}) m/s, " +
                              $"turn {turnRate:F1} deg/s, moved (right {d.x:F2}, fwd {d.z:F2}) m, yaw change {yawChange:F1} deg");
            const float speedTol = 0.05f, driftTol = 0.05f;
            switch (p.name)
            {
                case "forward +1":
                case "clamped forward +5":
                    Check(Mathf.Abs(lv.z - mover.maxForwardSpeed) < speedTol, $"{p.name}: forward speed {lv.z:F3} = {mover.maxForwardSpeed} m/s");
                    Check(Mathf.Abs(lv.x) < driftTol && Mathf.Abs(turnRate) < 1f, $"{p.name}: no sideways drift or turning");
                    break;
                case "backward -1":
                    Check(Mathf.Abs(lv.z + mover.maxForwardSpeed) < speedTol, $"{p.name}: speed {lv.z:F3} = -{mover.maxForwardSpeed} m/s");
                    Check(Mathf.Abs(lv.x) < driftTol && Mathf.Abs(turnRate) < 1f, $"{p.name}: no sideways drift or turning");
                    break;
                case "half forward +0.5":
                    Check(Mathf.Abs(lv.z - 0.5f * mover.maxForwardSpeed) < speedTol, $"{p.name}: speed {lv.z:F3} = half of max (proportional control)");
                    break;
                case "strafe right +1":
                    Check(Mathf.Abs(lv.x - mover.maxStrafeSpeed) < speedTol, $"{p.name}: sideways speed {lv.x:F3} = {mover.maxStrafeSpeed} m/s");
                    Check(Mathf.Abs(lv.z) < driftTol && Mathf.Abs(yawChange) < 1f, $"{p.name}: no forward motion or turning");
                    break;
                case "strafe left -1":
                    Check(Mathf.Abs(lv.x + mover.maxStrafeSpeed) < speedTol, $"{p.name}: sideways speed {lv.x:F3} = -{mover.maxStrafeSpeed} m/s");
                    Check(Mathf.Abs(lv.z) < driftTol && Mathf.Abs(yawChange) < 1f, $"{p.name}: no forward motion or turning");
                    break;
                case "turn clockwise +1":
                    Check(Mathf.Abs(turnRate - mover.maxTurnSpeed) < 2f, $"{p.name}: turn rate {turnRate:F1} = +{mover.maxTurnSpeed} deg/s");
                    Check(new Vector2(d.x, d.z).magnitude < driftTol, $"{p.name}: turns on the spot (moved {new Vector2(d.x, d.z).magnitude:F3} m)");
                    break;
                case "turn anticlockwise -1":
                    Check(Mathf.Abs(turnRate + mover.maxTurnSpeed) < 2f, $"{p.name}: turn rate {turnRate:F1} = -{mover.maxTurnSpeed} deg/s");
                    Check(new Vector2(d.x, d.z).magnitude < driftTol, $"{p.name}: turns on the spot (moved {new Vector2(d.x, d.z).magnitude:F3} m)");
                    break;
                case "forward + turn (arc)":
                    float expectedRadius = mover.maxForwardSpeed / (mover.maxTurnSpeed * Mathf.Deg2Rad);
                    Check(Mathf.Abs(yawChange) > 90f && d.x > 0.5f, $"{p.name}: curves right while driving (yaw {yawChange:F0} deg, right {d.x:F2} m; ideal radius {expectedRadius:F2} m)");
                    break;
                case "forward then stop":
                    break;   // only sets up the next phase
                case "stop (command 0)":
                    Check(stopStartSpeed > 2f && body.linearVelocity.magnitude < 0.01f,
                          $"{p.name}: from {stopStartSpeed:F2} m/s to {body.linearVelocity.magnitude:F3} m/s within {p.seconds} s (ideal {mover.maxForwardSpeed / mover.linearAcceleration:F2} s)");
                    break;
                case "drive into wall":
                    float wallFace = wall.position.z - wall.localScale.z / 2f;
                    float robotFront = body.position.z + 0.35f;
                    Check(robotFront <= wallFace + 0.02f, $"{p.name}: stopped at the wall (front {robotFront:F3} m, wall face {wallFace:F3} m), no tunnelling");
                    Check(Mathf.Abs(lv.z) < 0.1f, $"{p.name}: speed against the wall {lv.z:F3} m/s");
                    break;
            }
        }

        static void Finish()
        {
            EditorApplication.update -= Tick;
            SessionState.EraseBool(Key);
            Check(maxTilt < 0.5f, $"robot never tipped (max tilt {maxTilt:F3} deg over all phases)");
            Check(maxHeightError < 0.001f, $"robot stayed on the floor plane (max height error {maxHeightError:F4} m)");
            Check(Errors.Count == 0, $"no errors from project / ML-Agents code ({Errors.Count})");
            foreach (string e in Errors) Report.AppendLine("      " + e);
            Report.AppendLine(failures == 0 ? "RESULT: ALL CHECKS PASSED" : $"RESULT: {failures} CHECK(S) FAILED");

            Directory.CreateDirectory(EvidenceDir);
            File.WriteAllText(Path.Combine(EvidenceDir, "robot-mover-test.txt"), Report.ToString());
            File.WriteAllText(Path.Combine(EvidenceDir, "robot-mover-trajectory.csv"), Csv.ToString());
            Debug.Log("[RobotMoverTests]\n" + Report);
            EditorApplication.Exit(failures == 0 ? 0 : 1);
        }

        static string F(float v) => v.ToString("F4", CultureInfo.InvariantCulture);
    }

    // =====================================================================================

    [MenuItem("RL Warehouse/Tests/Render Robot Screenshots (Stage 2)")]
    public static void Screenshots()
    {
        EditorSceneManager.OpenScene(WarehouseBuilder.TrainingScenePath, OpenSceneMode.Single);
        Directory.CreateDirectory(EvidenceDir);
        string dir = EvidenceDir;
        // Robot stands at the start zone centre (0, 0, -7), facing north (+z).
        RenderTo(dir, "stage2-robot-closeup.png", new Vector3(1.3f, 0.9f, -5.9f), new Vector3(0f, 0.25f, -7f), 40f);
        RenderTo(dir, "stage2-robot-in-warehouse.png", new Vector3(2.5f, 3.4f, -8.6f), new Vector3(-1f, 0.3f, -3f), 62f);
    }

    public static void ScreenshotsBatch()
    {
        try { Screenshots(); EditorApplication.Exit(0); }
        catch (System.Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
    }

    static void RenderTo(string dir, string file, Vector3 pos, Vector3 lookAt, float fov)
    {
        // Reuse the Stage 1 renderer, then move the file into the Stage 2 folder.
        WarehouseValidator.Render(file, pos, lookAt, fov);
        string stage1 = Path.Combine(RepoRoot, "docs", "evidence", "stage1", file);
        string target = Path.Combine(dir, file);
        if (File.Exists(target)) File.Delete(target);
        File.Move(stage1, target);
    }
}
