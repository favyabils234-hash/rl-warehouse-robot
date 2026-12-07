using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Stage 3 integration test (no trainer, Play mode, 4 areas). It checks the WIRING between ML-Agents
/// and the robot, not learning:
///   1. Behavior Parameters: shared name, 3 continuous / 0 discrete actions, 3 observations.
///   2. Each agent belongs to its own area and robot.
///   3. Action mapping: an ActionBuffers (forward, strafe, turn) reaches RobotMover in that order and
///      moves only that agent's robot (each area gets a different command; area 3 gets none).
///   4. Observations report the robot's own motion.
///   5. EndEpisode and the MaxStep limit reset only the agent concerned, to its own start zone.
/// Since Stage 5 episodes start from random tasks; this test pins every agent to the Stage 3 pose
/// (start-zone centre, facing north, package on slot 0) through the TaskSource hook, so its
/// movement checks stay deterministic. Rewards and random tasks are tested in TaskRewardTests.
/// Writes docs/evidence/stage3/agent-integration-test.txt and exits 0 (all pass) or 1.
/// </summary>
public static class AgentIntegrationTests
{
    const string Key = "AgentIntegrationTests.Running";
    const int Areas = 4;
    static string RepoRoot => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
    static string EvidenceDir => Path.Combine(RepoRoot, "docs", "evidence", "stage3");

    [MenuItem("RL Warehouse/Tests/Agent Integration Test (Stage 3)")]
    public static void Run()
    {
        EditorSceneManager.OpenScene(WarehouseBuilder.TrainingScenePath, OpenSceneMode.Single);
        Object.FindAnyObjectByType<AreaGridSpawner>().fallbackNumAreas = Areas;   // in memory only
        SessionState.SetBool(Key, true);
        EditorApplication.isPlaying = true;
    }

    public static void PlayModeBatch() => Run();

    [InitializeOnLoad]
    static class Runner
    {
        static readonly StringBuilder Report = new StringBuilder();
        static readonly List<string> Errors = new List<string>();
        static readonly List<string> EditorInternal = new List<string>();
        static int failures, phase;
        static float phaseStart = -1f;
        static WarehouseAgent[] agents;
        static Vector3[] startPos;
        static float[] startYaw;
        static int[] baseEpisodes;   // completed episodes after the agents were pinned to the fixed task
        static readonly Vector3[] Commands =
        {
            new Vector3(1f, 0f, 0f),   // area 0: forward
            new Vector3(0f, 1f, 0f),   // area 1: strafe right
            new Vector3(0f, 0f, 1f),   // area 2: turn clockwise
            new Vector3(0f, 0f, 0f),   // area 3: no command (must not move)
        };

        static Runner()
        {
            if (!SessionState.GetBool(Key, false)) return;
            Application.logMessageReceived += (msg, stack, type) =>
            {
                if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
                if (stack.Contains("UnityEditor.Search.")) EditorInternal.Add(msg.Split('\n')[0]);
                else Errors.Add($"{type}: {msg}\n{stack}");
            };
            EditorApplication.update += Tick;
        }

        static void Check(bool ok, string what)
        {
            Report.AppendLine($"{(ok ? "PASS" : "FAIL")}  {what}");
            if (!ok) failures++;
        }

        static void Tick()
        {
            if (!EditorApplication.isPlaying) return;
            if (phaseStart < 0f) phaseStart = Time.time;
            float t = Time.time - phaseStart;
            switch (phase)
            {
                case 0: if (t > 1f) { Configuration(); Next(); } break;
                // Let one decision pass after the restart, then stop automatic decisions.
                case 1: if (t > 0.3f) { StopDecisions(); Next(); } break;
                // Wait a few physics steps: an action already queued by the DecisionRequester before it was
                // destroyed is still executed once, and would overwrite the test commands.
                case 2: if (t > 0.2f) { SendCommands(); Next(); } break;
                // 1 s: the forward robot covers ~2 m; the middle rack face is 3.5 m ahead of the start zone.
                case 3: if (t > 1.0f) { MovementAndIsolation(); Next(); } break;
                case 4: EpisodeReset(); Next(); break;
                case 5: if (t > 1.5f) { MaxStepReset(); Finish(); } break;
            }
        }

        static void Next() { phase++; phaseStart = Time.time; }

        // ---- Phase 0: configuration and ownership, then send one action per area ----
        static void Configuration()
        {
            agents = Object.FindObjectsByType<WarehouseAgent>().OrderBy(a => a.Area.name).ToArray();
            var areas = Object.FindObjectsByType<WarehouseArea>();
            Check(agents.Length == Areas && areas.Length == Areas, $"{Areas} areas and {Areas} agents in Play mode (areas {areas.Length}, agents {agents.Length})");

            foreach (var a in agents)
            {
                var bp = a.GetComponent<BehaviorParameters>();
                ActionSpec spec = bp.BrainParameters.ActionSpec;
                Report.AppendLine($"INFO  {a.Area.name}: behavior '{bp.FullyQualifiedBehaviorName}', obs {bp.BrainParameters.VectorObservationSize}, " +
                                  $"continuous {spec.NumContinuousActions}, discrete branches {spec.NumDiscreteActions}, type {bp.BehaviorType}, " +
                                  $"heuristic mode {bp.IsInHeuristicMode()}, MaxStep {a.MaxStep}, decision period {a.GetComponent<DecisionRequester>().DecisionPeriod}");
                Check(bp.BehaviorName == WarehouseAgent.BehaviorNameValue, $"{a.Area.name}: Behavior Name = '{WarehouseAgent.BehaviorNameValue}'");
                Check(spec.NumContinuousActions == 3 && spec.NumDiscreteActions == 0, $"{a.Area.name}: 3 continuous and 0 discrete actions");
                Check(bp.BrainParameters.VectorObservationSize == WarehouseAgent.ObservationSize, $"{a.Area.name}: vector observation size {WarehouseAgent.ObservationSize}");
                Check(a.Area == a.GetComponentInParent<WarehouseArea>(), $"{a.Area.name}: agent's area reference is its own parent area");
                Check(a.Area.interiorSize.x / 2f > Mathf.Abs(a.transform.position.x - a.Area.transform.position.x),
                      $"{a.Area.name}: robot stands inside its own area");
            }
            Check(agents.Select(a => a.Area).Distinct().Count() == Areas, "every agent has a different area (no shared references)");
            Check(agents.Select(a => a.GetComponent<RobotMover>()).Distinct().Count() == Areas, "every agent has a different robot");
            Check(agents.Select(a => a.GetComponent<BehaviorParameters>().FullyQualifiedBehaviorName).Distinct().Count() == 1,
                  "all agents share one behavior -> one policy");

            // Heuristic with no keys pressed gives zero actions (sanity check, no exceptions).
            var heur = new ActionBuffers(new float[3], new int[0]);
            agents[0].Heuristic(heur);
            Check(heur.ContinuousActions.Array.All(v => v == 0f), "Heuristic() with no keys pressed returns (0, 0, 0)");

            // Pin every agent to the fixed Stage 3 task and restart its episode from it. This is done while the
            // Decision Requesters still exist: the next decision clears ML-Agents' internal "done" flag, without
            // which a later EndEpisode would reset the agent but not count the episode.
            foreach (var a in agents)
            {
                a.TaskSource = ag => new WarehouseArea.EpisodeTask
                {
                    level = 2, startLocal = ag.Area.startZoneCenter, startYaw = 0f, packageSlot = 0, station = 0,
                };
                a.EndEpisode();
            }
            baseEpisodes = agents.Select(a => a.CompletedEpisodes).ToArray();
        }

        static void StopDecisions()
        {
            // Stop automatic decisions so the test's actions are not replaced by heuristic (keyboard) ones.
            // Disabling is not enough: in ML-Agents 4.2.0 DecisionRequester subscribes to Academy.AgentPreStep
            // in Awake and only unsubscribes in OnDestroy, so it must be destroyed.
            foreach (var a in agents) Object.Destroy(a.GetComponent<DecisionRequester>());
        }

        static void SendCommands()
        {
            startPos = agents.Select(a => a.transform.position).ToArray();
            startYaw = agents.Select(a => a.transform.eulerAngles.y).ToArray();
            for (int i = 0; i < Areas; i++)
            {
                Vector3 c = Commands[i];
                agents[i].OnActionReceived(new ActionBuffers(new[] { c.x, c.y, c.z }, new int[0]));
                Vector3 got = agents[i].GetComponent<RobotMover>().Command;
                Check(got == c, $"{agents[i].Area.name}: action {c} -> RobotMover.Command {got} (index 0 forward, 1 strafe, 2 turn)");
            }
        }

        // ---- Phase 2: after 1 s, each robot moved according to its own command only ----
        static void MovementAndIsolation()
        {
            for (int i = 0; i < Areas; i++)
            {
                Transform area = agents[i].Area.transform;
                Vector3 d = area.InverseTransformDirection(agents[i].transform.position - startPos[i]);  // x right, z forward (robots start facing area north)
                float yaw = Mathf.DeltaAngle(startYaw[i], agents[i].transform.eulerAngles.y);
                float[] all = Observe(agents[i]);
                Check(all.Length == WarehouseAgent.ObservationSize, $"{area.name}: CollectObservations wrote {all.Length} values (expected {WarehouseAgent.ObservationSize})");
                float[] obs = { all[4], all[5], all[6] };   // own motion: sideways, forward, turn (vector indices 4-6 since Stage 4)
                Report.AppendLine($"--- {area.name} command {Commands[i]}: moved (right {d.x:F2}, fwd {d.z:F2}) m, yaw {yaw:F1} deg, " +
                                  $"observations ({obs[0]:F3}, {obs[1]:F3}, {obs[2]:F3})");
                switch (i)
                {
                    case 0:
                        Check(d.z > 1.5f && Mathf.Abs(d.x) < 0.05f && Mathf.Abs(yaw) < 1f, $"{area.name}: forward action drove the robot forward only");
                        Check(Mathf.Abs(obs[1] - 1f) < 0.02f && Mathf.Abs(obs[0]) < 0.02f && Mathf.Abs(obs[2]) < 0.02f, $"{area.name}: observation shows full forward speed (0, 1, 0)");
                        break;
                    case 1:
                        Check(d.x > 1.0f && Mathf.Abs(d.z) < 0.05f && Mathf.Abs(yaw) < 1f, $"{area.name}: strafe action moved the robot right only");
                        Check(Mathf.Abs(obs[0] - 1f) < 0.02f && Mathf.Abs(obs[1]) < 0.02f, $"{area.name}: observation shows full sideways speed (1, 0, 0)");
                        break;
                    case 2:
                        Check(Mathf.Abs(yaw) > 90f && new Vector2(d.x, d.z).magnitude < 0.05f, $"{area.name}: turn action rotated the robot on the spot");
                        Check(Mathf.Abs(obs[2] - 1f) < 0.02f, $"{area.name}: observation shows full turn rate (0, 0, 1)");
                        break;
                    case 3:
                        Check(new Vector2(d.x, d.z).magnitude < 0.001f && Mathf.Abs(yaw) < 0.01f,
                              $"{area.name}: robot with no command stayed still while the other three moved (no cross-area interference)");
                        Check(obs.All(v => Mathf.Abs(v) < 0.001f), $"{area.name}: motion observation is (0, 0, 0)");
                        CheckGoalObservations(agents[i], all);
                        break;
                }
            }
        }

        // ---- Phase 2: EndEpisode on agent 0 resets only agent 0, to its own start zone ----
        static void EpisodeReset()
        {
            Vector3 before1 = agents[1].transform.position;
            agents[0].EndEpisode();
            var a0 = agents[0];
            float distToOwnStart = Vector3.Distance(a0.transform.position, a0.Area.StartZoneWorldCenter);
            Check(a0.CompletedEpisodes == baseEpisodes[0] + 1, $"{a0.Area.name}: EndEpisode counted one completed episode ({a0.CompletedEpisodes - baseEpisodes[0]})");
            Check(distToOwnStart < 0.001f, $"{a0.Area.name}: robot reset to ITS OWN start zone (distance {distToOwnStart:F4} m)");
            Check(a0.GetComponent<RobotMover>().Command == Vector3.zero && a0.GetComponent<Rigidbody>().linearVelocity.magnitude < 1e-4f,
                  $"{a0.Area.name}: commands and velocity cleared on reset");
            Check(Enumerable.Range(1, Areas - 1).All(i => agents[i].CompletedEpisodes == baseEpisodes[i]) && agents[1].transform.position == before1,
                  "other agents were not reset or moved by agent 0's episode end");

            // Prepare the MaxStep test: agent 3 gets a limit 50 steps (1 s) from now.
            agents[3].MaxStep = agents[3].StepCount + 50;
            Report.AppendLine($"INFO  agent 3 MaxStep set to {agents[3].MaxStep} (StepCount {agents[3].StepCount}) for the step-limit test");
        }

        // ---- Phase 3: the MaxStep limit ends agent 3's episode automatically ----
        static void MaxStepReset()
        {
            var a3 = agents[3];
            Check(a3.CompletedEpisodes == baseEpisodes[3] + 1 && a3.StepCount < 50,
                  $"{a3.Area.name}: step limit ended the episode automatically (completed {a3.CompletedEpisodes - baseEpisodes[3]}, StepCount now {a3.StepCount})");
            Check(agents[1].CompletedEpisodes == baseEpisodes[1] && agents[2].CompletedEpisodes == baseEpisodes[2], "agents 1 and 2 were unaffected by agent 3's step limit");
        }

        /// <summary>
        /// Stage 4: the non-motion observations of a robot standing at its start pose (facing north),
        /// compared with values computed independently from the scene geometry.
        /// </summary>
        static void CheckGoalObservations(WarehouseAgent agent, float[] o)
        {
            Vector3 toPackage = agent.Area.package.position - agent.transform.position;   // robot faces area north, so world = robot frame
            toPackage.y = 0f;
            Vector3 dir = toPackage.normalized;
            float dist = toPackage.magnitude / WarehouseAgent.GoalDistanceScale;
            float time = 1f - (float)agent.StepCount / agent.MaxStep;
            Report.AppendLine($"INFO  {agent.Area.name} vector observations: [{string.Join(", ", o.Select(v => v.ToString("F3")))}]; " +
                              $"expected goal dir ({dir.x:F3}, {dir.z:F3}), distance {dist:F3}, time left {time:F3}");
            Check(o[0] == 0f, $"{agent.Area.name}: carrying flag = 0 (package not collected yet)");
            Check(Mathf.Abs(o[1] - dir.x) < 0.01f && Mathf.Abs(o[2] - dir.z) < 0.01f, $"{agent.Area.name}: goal direction matches the package's position");
            Check(Mathf.Abs(o[3] - dist) < 0.01f, $"{agent.Area.name}: goal distance {o[3] * WarehouseAgent.GoalDistanceScale:F2} m matches geometry");
            Check(o[7] > 0f && o[7] <= 1f && Mathf.Abs(o[7] - time) < 0.01f, $"{agent.Area.name}: time-remaining = {o[7]:F3}");
            Check(o.All(v => v >= -1f && v <= 1f), $"{agent.Area.name}: all vector observations within [-1, 1]");
        }

        /// <summary>Calls the agent's CollectObservations and reads the values back.</summary>
        static float[] Observe(WarehouseAgent agent)
        {
            var sensor = new VectorSensor(WarehouseAgent.ObservationSize);
            agent.CollectObservations(sensor);
            var field = typeof(VectorSensor).GetField("m_Observations", BindingFlags.NonPublic | BindingFlags.Instance);
            return ((List<float>)field.GetValue(sensor)).ToArray();
        }

        static void Finish()
        {
            EditorApplication.update -= Tick;
            SessionState.EraseBool(Key);
            // Screenshot of all four areas just after the test (robots in different poses).
            float span = (Areas - 1) * WarehouseBuilder.AreaSpacing;
            Directory.CreateDirectory(EvidenceDir);
            WarehouseValidator.Render("stage3-four-agents.png", new Vector3(span / 2f, 55f, -55f), new Vector3(span / 2f, 0f, 0f), 60f, 0f, 1920, 800);
            string src = Path.Combine(RepoRoot, "docs", "evidence", "stage1", "stage3-four-agents.png");
            string dst = Path.Combine(EvidenceDir, "stage3-four-agents.png");
            if (File.Exists(dst)) File.Delete(dst);
            File.Move(src, dst);

            // Close-up of each area's start zone: shows where each robot ended up after its own command.
            for (int i = 0; i < Areas; i++)
            {
                Vector3 c = agents[i].Area.StartZoneWorldCenter;
                string file = $"stage3-area{i}-closeup.png";
                WarehouseValidator.Render(file, c + new Vector3(0f, 7f, -1.8f), c + new Vector3(0f, 0f, 1.5f), 55f, 0f, 960, 600);
                string from = Path.Combine(RepoRoot, "docs", "evidence", "stage1", file), to = Path.Combine(EvidenceDir, file);
                if (File.Exists(to)) File.Delete(to);
                File.Move(from, to);
            }

            Check(Errors.Count == 0, $"no errors from project / ML-Agents code ({Errors.Count})");
            foreach (string e in Errors) Report.AppendLine("      " + e);
            Report.AppendLine($"INFO  {EditorInternal.Count} error(s) from Unity's own editor Search indexer (not project code, problem P5)");
            Report.AppendLine(failures == 0 ? "RESULT: ALL CHECKS PASSED" : $"RESULT: {failures} CHECK(S) FAILED");
            File.WriteAllText(Path.Combine(EvidenceDir, "agent-integration-test.txt"), Report.ToString());
            Debug.Log("[AgentIntegrationTests]\n" + Report);
            EditorApplication.Exit(failures == 0 ? 0 : 1);
        }
    }
}
