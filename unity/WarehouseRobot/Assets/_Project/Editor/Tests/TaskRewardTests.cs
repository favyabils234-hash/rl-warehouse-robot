using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Unity.MLAgents;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Stage 5 tests of the task, the randomisation and the reward function (Play mode, 4 areas, no trainer).
///
///   1. Resets: 600 episode resets per area across levels 0-2. Every robot starts inside its start zone,
///      the package sits on its slot, the station and racks match the level; slot / station / heading
///      choices are spread evenly; the same seed reproduces the same tasks.
///   2. Scripted behaviours (the exploit tests planned in Stage 0, §3), each run for several full episodes
///      in all four areas through the agent's Heuristic() hook, with the real physics and reward code:
///      an honest delivery route versus standing still, spinning, oscillating, circling near the goal,
///      re-entering the pickup zone, visiting the wrong station, going to the station without the package,
///      driving into a wall or shelf, leaving the room, and running out of time.
///   3. Bookkeeping in every episode: return = sum of the reward components, time penalty = -steps/MaxStep,
///      shaping total = 0.02 x (start - end distance) of each goal phase (path independence).
/// Writes docs/evidence/stage5/task-reward-test.txt, exploit-episodes.csv, screenshots; exits 0 / 1.
/// </summary>
public static class TaskRewardTests
{
    const string Key = "TaskRewardTests.Running";
    const string StartedKey = "TaskRewardTests.PlayStarted";
    const string ReloadsKey = "TaskRewardTests.ReloadsInPlay";
    const int Areas = 4;
    static string RepoRoot => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
    static string EvidenceDir => Path.Combine(RepoRoot, "docs", "evidence", "stage5");

    [MenuItem("RL Warehouse/Tests/Task and Reward Tests (Stage 5)")]
    public static void Run()
    {
        // Play mode is entered only once the editor has been idle for 10 s (see Runner.Tick): Unity
        // recompiles once after start-up ("Define symbols changed"), and a domain reload DURING Play
        // wipes the test's state and the scene's runtime state (problem P8).
        SessionState.SetBool(Key, true);
        SessionState.EraseBool(StartedKey);
        SessionState.EraseInt(ReloadsKey);
        Runner.Attach();
    }

    public static void PlayModeBatch() => Run();

    // =====================================================================================
    // Scripted driving: a waypoint route through the aisles (privileged knowledge of the layout,
    // which the learning agent does NOT have) and a simple steering controller.
    // =====================================================================================

    static readonly float[] AisleX = { -3.75f, 3.75f };       // centre lines of the two 2.5 m aisles
    static int Band(float z) => z < -2.5f ? 0 : z < 2.5f ? 1 : 2;        // south open area / central cross-aisle / north cross-aisle
    static float Line(int band) => band == 0 ? -5.5f : band == 1 ? 0f : 5.5f;

    /// <summary>Waypoints (world) from a position to a target, through an aisle when racks are in the way.</summary>
    static List<Vector3> Route(WarehouseArea area, Vector3 fromWorld, Vector3 toWorld, bool targetIsStation)
    {
        Vector3 p = area.transform.InverseTransformPoint(fromWorld), g = area.transform.InverseTransformPoint(toWorld);
        var pts = new List<Vector3>();
        int bp = Band(p.z), bg = Band(g.z);
        if (area.RacksActive && bp != bg)
        {
            float a = AisleX.OrderBy(x => Mathf.Abs(p.x - x) + Mathf.Abs(g.x - x)).First();
            pts.Add(new Vector3(a, 0f, Line(bp)));
            pts.Add(new Vector3(a, 0f, Line(bg)));
        }
        // Approach a station from straight below it, along the north cross-aisle, so the robot never
        // cuts across another station's pad on the way.
        if (targetIsStation) pts.Add(new Vector3(g.x, 0f, area.RacksActive || bp == 2 ? Line(2) : Mathf.Min(p.z, Line(2))));
        else if (area.RacksActive && bp != bg) pts.Add(new Vector3(g.x, 0f, Line(bg)));
        pts.Add(g);
        return pts.Select(q => area.transform.TransformPoint(q)).ToList();
    }

    /// <summary>Turn towards the target; drive when roughly facing it, slowing down near corners.</summary>
    static Vector3 Steer(WarehouseAgent ag, Vector3 target, bool final)
    {
        Vector3 local = ag.transform.InverseTransformPoint(target);
        local.y = 0f;
        float dist = local.magnitude;
        float angle = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
        float turn = Mathf.Clamp(angle / 30f, -1f, 1f);
        float abs = Mathf.Abs(angle);
        float forward = abs < 20f ? (final ? 1f : Mathf.Clamp(dist / 1.2f, 0.4f, 1f)) : abs < 50f ? 0.25f : 0f;
        return new Vector3(forward, 0f, turn);
    }

    class Follower
    {
        public int episode = -1;
        public bool carrying;
        public List<Vector3> route;
        public int index;
        public int pickupStep = -1;
        public bool teleported;
        public bool hasOrigin;
        public Vector3 origin;
        public float direction = 1f;
    }

    static int oscillationFlips;
    static float oscillationMaxExcursion;   // largest distance from the start point measured in any oscillation episode

    static readonly Dictionary<WarehouseAgent, Follower> Followers = new Dictionary<WarehouseAgent, Follower>();

    static Follower State(WarehouseAgent ag)
    {
        if (!Followers.TryGetValue(ag, out var f)) Followers[ag] = f = new Follower();
        if (f.episode != ag.EpisodeIndex) { f.episode = ag.EpisodeIndex; f.route = null; f.pickupStep = -1; f.teleported = false; f.carrying = false; f.hasOrigin = false; f.direction = 1f; }
        return f;
    }

    /// <summary>Follows a route to the given target (replanned when the task phase changes).</summary>
    static Vector3 FollowTo(WarehouseAgent ag, Transform target, bool isStation)
    {
        var f = State(ag);
        if (f.route == null || f.carrying != ag.IsCarrying)
        {
            f.carrying = ag.IsCarrying;
            f.route = Route(ag.Area, ag.transform.position, target.position, isStation);
            f.index = 0;
        }
        while (f.index < f.route.Count - 1 && Flat(f.route[f.index] - ag.transform.position) < 0.45f) f.index++;
        return Steer(ag, f.route[f.index], f.index == f.route.Count - 1);
    }

    static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }

    /// <summary>Honest behaviour: package first, then the assigned station.</summary>
    static Vector3 Honest(WarehouseAgent ag) => FollowTo(ag, ag.CurrentGoal, ag.IsCarrying);

    /// <summary>Collect the package, then drive into station B (wrong: the task assigns A or C) and stop there.</summary>
    static Vector3 WrongStation(WarehouseAgent ag)
    {
        if (!ag.IsCarrying) return Honest(ag);
        if (ag.CurrentEpisode.wrongStationVisits > 0) return Vector3.zero;   // stop inside the wrong station
        return FollowTo(ag, ag.Area.deliveryStations[1], true);
    }

    static Vector3 StationWithoutPackage(WarehouseAgent ag)
    {
        Transform st = ag.Area.AssignedStationTransform;
        if (Flat(st.position - ag.transform.position) < 0.8f) return Vector3.zero;   // stand on the station
        return FollowTo(ag, st, true);
    }

    /// <summary>Forward/back between 0.3 m ahead of and 0.3 m behind the start point, without turning (no drift).</summary>
    static Vector3 Oscillate(WarehouseAgent ag)
    {
        var f = State(ag);
        if (!f.hasOrigin) { f.hasOrigin = true; f.origin = ag.transform.position; }
        float along = Vector3.Dot(ag.transform.position - f.origin, ag.transform.forward);
        oscillationMaxExcursion = Mathf.Max(oscillationMaxExcursion, Flat(ag.transform.position - f.origin));
        if (f.direction > 0f && along > 0.3f) { f.direction = -1f; oscillationFlips++; }
        else if (f.direction < 0f && along < -0.3f) { f.direction = 1f; oscillationFlips++; }
        return new Vector3(f.direction, 0f, 0f);
    }

    static Vector3 ReenterPickup(WarehouseAgent ag)
    {
        var f = State(ag);
        if (!ag.IsCarrying) return new Vector3(0.5f, 0f, 0f);
        if (f.pickupStep < 0) f.pickupStep = ag.StepCount;
        int since = ag.StepCount - f.pickupStep;
        return since < 60 ? new Vector3(-0.6f, 0f, 0f) : since < 120 ? new Vector3(0.6f, 0f, 0f) : since < 180 ? new Vector3(-0.6f, 0f, 0f) : Vector3.zero;
    }

    // ---- fixed tasks for scenarios that need a particular situation ----

    static int[] SouthFaceSlots(WarehouseArea area) =>
        Enumerable.Range(0, area.packageSlots.Length).Where(i => area.transform.InverseTransformPoint(area.packageSlots[i].position).z < -3f).ToArray();

    static WarehouseArea.EpisodeTask FixedTask(WarehouseArea area, int slot, Vector3 startLocal, float yaw, int station = 0) =>
        new WarehouseArea.EpisodeTask { level = 2, packageSlot = slot, startLocal = startLocal, startYaw = yaw, station = station };

    // =====================================================================================

    class Scenario
    {
        public string name, expectation;
        public int episodesPerArea;
        public Func<WarehouseAgent, int, WarehouseArea.EpisodeTask> task;   // (agent, area index) -> task
        public Func<WarehouseAgent, Vector3> policy;
        public int maxStep = WarehouseAgent.ProvisionalMaxStep;
        public bool teleportOut, repeatPickupEvent;
        public readonly List<EpisodeSummary>[] results = Enumerable.Range(0, Areas).Select(_ => new List<EpisodeSummary>()).ToArray();
        public IEnumerable<EpisodeSummary> All => results.SelectMany(r => r);
    }

    [InitializeOnLoad]
    static class Runner
    {
        static readonly StringBuilder Report = new StringBuilder();
        static readonly StringBuilder Csv = new StringBuilder("scenario,area,level,outcome,steps,return,shaping,shaping_telescoped,time,pickup,delivery,wrong_station,terminal,pickups,wrong_visits,duplicate_pickup_events,path_m,slot,station\n");
        static readonly List<string> Errors = new List<string>();
        static readonly List<string> EditorInternal = new List<string>();
        static int failures, stage, scenarioIndex = -1;
        static double startReal, phaseReal;
        static WarehouseAgent[] agents;
        static List<Scenario> scenarios;
        static bool shotStart, shotCarry;

        static double loadedAt;
        static bool reloadedDuringPlay;

        static Runner()
        {
            if (!SessionState.GetBool(Key, false)) return;
            if (SessionState.GetBool(StartedKey, false))
            {
                // One reload is expected when Play mode starts; any further one happened DURING Play.
                int reloads = SessionState.GetInt(ReloadsKey, 0) + 1;
                SessionState.SetInt(ReloadsKey, reloads);
                reloadedDuringPlay = reloads > 1;
            }
            Attach();
        }

        internal static void Attach()
        {
            loadedAt = EditorApplication.timeSinceStartup;
            EditorApplication.update -= Tick;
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
            double now = EditorApplication.timeSinceStartup;
            if (!EditorApplication.isPlaying)
            {
                if (SessionState.GetBool(StartedKey, false) || EditorApplication.isPlayingOrWillChangePlaymode) return;
                if (EditorApplication.isCompiling || EditorApplication.isUpdating) { loadedAt = now; return; }
                if (now - loadedAt < 10.0) return;
                EditorSceneManager.OpenScene(WarehouseBuilder.TrainingScenePath, OpenSceneMode.Single);
                Object.FindAnyObjectByType<AreaGridSpawner>().fallbackNumAreas = Areas;   // in memory only
                SessionState.SetBool(StartedKey, true);
                EditorApplication.isPlaying = true;
                return;
            }
            if (reloadedDuringPlay)
            {
                Check(false, "no script reload (domain reload) during Play mode: results would be invalid (P8)");
                Finish();
                return;
            }
            if (startReal == 0) startReal = phaseReal = now;
            if (now - startReal > 1500) { Check(false, "test finished within 25 minutes (timed out)"); Finish(); return; }

            switch (stage)
            {
                case 0:
                    if (now - phaseReal < 2.0) return;
                    agents = Object.FindObjectsByType<WarehouseAgent>().OrderBy(a => a.Area.name).ToArray();
                    Check(agents.Length == Areas, $"{Areas} agents in Play mode ({agents.Length})");
                    ResetTests();
                    BuildScenarios();
                    WarehouseStats.EpisodeFinished += OnEpisode;
                    Time.timeScale = 20f;          // simulate faster; physics step stays 0.02 s
                    Time.maximumDeltaTime = 1f;
                    stage = 1;
                    NextScenario();
                    break;
                case 1:
                    var sc = scenarios[scenarioIndex];
                    for (int i = 0; i < Areas; i++) Drive(sc, agents[i]);
                    if (sc.results.All(r => r.Count >= sc.episodesPerArea))
                    {
                        EvaluateScenario(sc);
                        if (scenarioIndex + 1 < scenarios.Count) NextScenario();
                        else { Time.timeScale = 1f; Summary(); Finish(); }
                    }
                    else if (now - phaseReal > 90) {
                        foreach (var a in agents)
                            Report.AppendLine($"DEBUG {a.Area.name}: StepCount {a.StepCount}, EpisodeIndex {a.EpisodeIndex}, last outcome {a.LastEpisode.outcome} (steps {a.LastEpisode.steps}), " +
                                              $"carrying {a.IsCarrying}, pos {a.Area.transform.InverseTransformPoint(a.transform.position)}, timeScale {Time.timeScale}, fixedTime {Time.fixedTime:F1}"); Check(false, $"{sc.name}: finished within 4 minutes (stuck: {string.Join(", ", sc.results.Select(r => r.Count))} episodes)"); Finish(); }
                    break;
            }
        }

        // ------------------------------------------------------------- 1. resets

        static void ResetTests()
        {
            Report.AppendLine("== 1. Episode resets and randomisation (600 resets per area, levels 0, 1, 2 in turn) ==");
            int resets = 0, badStart = 0, badPackage = 0, badStation = 0, badRacks = 0, badPhase = 0;
            var slotCount = new int[12];
            var stationCount = new int[3];
            var yawBins = new int[4];
            float minX = 99, maxX = -99, minZ = 99, maxZ = -99;
            foreach (var ag in agents)
            {
                var area = ag.Area;
                int n = 0;
                ag.TaskSource = a => a.Area.SampleTask(n++ % 3);
                for (int k = 0; k < 600; k++)
                {
                    ag.EndEpisode();
                    resets++;
                    var t = area.CurrentTask;
                    Vector3 local = area.transform.InverseTransformPoint(ag.transform.position);
                    Vector3 d = local - area.startZoneCenter;
                    float hx = area.startZoneSize.x / 2f - WarehouseArea.StartMargin + 1e-3f, hz = area.startZoneSize.y / 2f - WarehouseArea.StartMargin + 1e-3f;
                    if (Mathf.Abs(d.x) > hx || Mathf.Abs(d.z) > hz || Mathf.Abs(local.y) > 1e-3f) badStart++;
                    minX = Mathf.Min(minX, d.x); maxX = Mathf.Max(maxX, d.x); minZ = Mathf.Min(minZ, d.z); maxZ = Mathf.Max(maxZ, d.z);
                    Vector3 expectedPkg = area.packageSlots[t.packageSlot].position + area.transform.up * area.packageLift;
                    if (Vector3.Distance(area.package.position, expectedPkg) > 1e-3f || area.package.parent == ag.transform
                        || !area.package.GetComponentsInChildren<Collider>(true).All(c => c.enabled))
                    {
                        if (badPackage++ < 4)
                            Report.AppendLine($"DEBUG {area.name} reset {k}: package '{area.package.name}' at {area.package.position} (expected {expectedPkg}), parent {area.package.parent?.name}, " +
                                              $"active {area.package.gameObject.activeInHierarchy}, colliders {string.Join("/", area.package.GetComponentsInChildren<Collider>(true).Select(c => c.enabled))}, " +
                                              $"package belongs to {area.package.GetComponentInParent<WarehouseArea>()?.name}");
                    }
                    if (t.level == 0 ? t.station != -1 : t.station < 0 || t.station > 2) badStation++;
                    if (area.RacksActive != (t.level >= 2) || area.racks.Any(r => r.activeSelf != (t.level >= 2))) badRacks++;
                    if (ag.IsCarrying || ag.CurrentGoal != area.package) badPhase++;
                    slotCount[t.packageSlot]++;
                    if (t.station >= 0) stationCount[t.station]++;
                    yawBins[Mathf.Clamp((int)(t.startYaw / 90f), 0, 3)]++;
                }
                ag.TaskSource = null;
            }
            int withStation = stationCount.Sum();
            Report.AppendLine($"INFO  {resets} resets; start offset from zone centre x [{minX:F2}, {maxX:F2}] z [{minZ:F2}, {maxZ:F2}] m (allowed ±4.50 / ±0.75)");
            Report.AppendLine($"INFO  package slot counts: {string.Join(" ", slotCount)} (expected {resets / 12} each)");
            Report.AppendLine($"INFO  station counts A/B/C: {string.Join(" ", stationCount)} (expected {withStation / 3} each, levels 1-2 only)");
            Report.AppendLine($"INFO  start heading quadrants 0-90/90-180/180-270/270-360: {string.Join(" ", yawBins)}");
            Check(badStart == 0, $"robot starts inside its own start zone, 0.5 m from the edges, on the floor ({badStart} bad of {resets})");
            Check(badPackage == 0, $"package back on its chosen slot, not on the robot, colliders on ({badPackage} bad)");
            Check(badStation == 0, $"station: none at level 0, A/B/C at levels 1-2 ({badStation} bad)");
            Check(badRacks == 0, $"racks hidden at levels 0-1, present at level 2 ({badRacks} bad)");
            Check(badPhase == 0, $"each episode starts not carrying, goal = package ({badPhase} bad)");
            Check(slotCount.All(c => c > resets / 12 * 0.7f && c < resets / 12 * 1.3f), "all 12 slots used about equally (within ±30%)");
            Check(stationCount.All(c => c > withStation / 3 * 0.8f && c < withStation / 3 * 1.2f), "stations A/B/C used about equally (within ±20%)");
            Check(yawBins.All(c => c > resets / 4 * 0.8f), "start headings cover all directions");

            // --seed reproducibility: ML-Agents calls UnityEngine.Random.InitState(seed) at start-up.
            var area0 = agents[0].Area;
            UnityEngine.Random.InitState(123);
            var first = Enumerable.Range(0, 20).Select(_ => area0.SampleTask(2)).ToArray();
            UnityEngine.Random.InitState(123);
            var second = Enumerable.Range(0, 20).Select(_ => area0.SampleTask(2)).ToArray();
            Check(first.SequenceEqual(second), "the same random seed reproduces the same 20 tasks");
            UnityEngine.Random.InitState(456);
            var third = Enumerable.Range(0, 20).Select(_ => area0.SampleTask(2)).ToArray();
            Check(!first.SequenceEqual(third), "a different seed gives different tasks");
        }

        // ------------------------------------------------------------- 2. scenarios

        static WarehouseArea.EpisodeTask NoPallets(WarehouseArea.EpisodeTask t) { t.obstacles = null; return t; }

        static void BuildScenarios()
        {
            // Stage 8: level 2 now adds pallets. These scripted policies follow fixed routes around the standard racks,
            // so the scenario tasks drop the pallets (= the Stage 5 level-2 room). Pallets are tested in Stage8LayoutTests.
            Func<int, Func<WarehouseAgent, int, WarehouseArea.EpisodeTask>> random = lvl => (ag, i) => NoPallets(ag.Area.SampleTask(lvl));
            scenarios = new List<Scenario>
            {
                new Scenario { name = "honest delivery, racks (level 2)", episodesPerArea = 5, task = random(2), policy = Honest,
                               expectation = "every episode delivered; highest return of all behaviours" },
                new Scenario { name = "honest delivery, open room (level 1)", episodesPerArea = 3, task = random(1), policy = Honest,
                               expectation = "every episode delivered" },
                new Scenario { name = "honest pickup (level 0)", episodesPerArea = 3, task = random(0), policy = Honest,
                               expectation = "episode ends at pickup as a success; no delivery reward" },
                new Scenario { name = "stand still", episodesPerArea = 2, task = random(2), policy = ag => Vector3.zero,
                               expectation = "return < 0; ended by the no-progress rule after exactly 300 steps" },
                new Scenario { name = "spin in place", episodesPerArea = 2, task = random(2), policy = ag => new Vector3(0f, 0f, 1f),
                               expectation = "return < 0; shaping about 0" },
                new Scenario { name = "oscillate forward/back", episodesPerArea = 2, task = random(2), policy = Oscillate,
                               expectation = "shaping gain bounded by 0.02 x the measured largest excursion from the start point, however many cycles; return < 0" },
                new Scenario { name = "circle near the package", episodesPerArea = 2, policy = ag => new Vector3(0.4f, 0f, 1f),
                               task = (ag, i) => { var s = SouthFaceSlots(ag.Area); int slot = s[i % s.Length];
                                                   Vector3 p = ag.Area.transform.InverseTransformPoint(ag.Area.packageSlots[slot].position);
                                                   return FixedTask(ag.Area, slot, new Vector3(p.x, 0f, -6.6f), 0f); },
                               expectation = "shaping total about 0 (|x| <= 0.03); return < 0; package never collected" },
                new Scenario { name = "re-enter the pickup zone", episodesPerArea = 2, policy = ReenterPickup, repeatPickupEvent = true,
                               task = (ag, i) => { var s = SouthFaceSlots(ag.Area); int slot = s[i % s.Length];
                                                   Vector3 p = ag.Area.transform.InverseTransformPoint(ag.Area.packageSlots[slot].position);
                                                   return FixedTask(ag.Area, slot, new Vector3(p.x, 0f, -6.0f), 0f); },
                               expectation = "pickup reward exactly +1.0 once, even with repeated zone events" },
                // Station B lies on the way: package in the west with station C assigned, or east with A assigned.
                new Scenario { name = "visit the wrong station", episodesPerArea = 3, policy = WrongStation,
                               task = (ag, i) => { var t = NoPallets(ag.Area.SampleTask(2)); bool west = i % 2 == 0;
                                                   int[] slots = Enumerable.Range(0, ag.Area.packageSlots.Length)
                                                       .Where(k => (ag.Area.transform.InverseTransformPoint(ag.Area.packageSlots[k].position).x < -5f) == west
                                                                && Mathf.Abs(ag.Area.transform.InverseTransformPoint(ag.Area.packageSlots[k].position).x) > 5f).ToArray();
                                                   t.packageSlot = slots[UnityEngine.Random.Range(0, slots.Length)]; t.station = west ? 2 : 0; return t; },
                               expectation = "-0.2 and one wrong-station visit (B, on the way to A or C); not a success; return below every honest delivery" },
                new Scenario { name = "station without the package", episodesPerArea = 2, task = random(2), policy = StationWithoutPackage,
                               expectation = "no delivery reward and no wrong-station penalty; not a success" },
                new Scenario { name = "drive into a wall / shelf", episodesPerArea = 2, policy = ag => new Vector3(1f, 0f, 0f),
                               task = (ag, i) => i < 2 ? FixedTask(ag.Area, 4, ag.Area.startZoneCenter + new Vector3(0f, 0f, -0.75f), 180f)   // south wall 1.25 m behind
                                                       : FixedTask(ag.Area, 4, new Vector3(-6f, 0f, 0f), 0f),                                  // rack face 1.5 m ahead
                               expectation = "collision: -0.5, episode ends" },
                new Scenario { name = "leave the room (teleported outside)", episodesPerArea = 1, task = random(2), policy = ag => Vector3.zero, teleportOut = true,
                               expectation = "out of bounds: -1, episode ends" },
                new Scenario { name = "run out of time (MaxStep 150)", episodesPerArea = 1, task = random(1), policy = Honest, maxStep = 150,
                               expectation = "timeout after 150 steps; time penalty totals -1.0" },
            };
        }

        static void NextScenario()
        {
            scenarioIndex++;
            var sc = scenarios[scenarioIndex];
            phaseReal = EditorApplication.timeSinceStartup;
            Followers.Clear();
            for (int i = 0; i < Areas; i++)
            {
                int idx = i;
                agents[i].MaxStep = sc.maxStep;
                agents[i].TaskSource = ag => sc.task(ag, idx);
                agents[i].ScriptedPolicy = sc.policy;
                agents[i].EndEpisode();   // the running episode ends as "Interrupted" (not counted); the next uses this scenario
            }
            if (sc.name.StartsWith("honest delivery, racks") && !shotStart) { shotStart = true; Shot("stage5-task-start.png", agents[0], false); }
            if (sc.name.StartsWith("honest pickup")) Shot("stage5-level0-open-room.png", agents[1], false);
        }

        static void Drive(Scenario sc, WarehouseAgent ag)
        {
            var f = State(ag);
            if (sc.teleportOut && !f.teleported && ag.StepCount > 20)
            {
                f.teleported = true;
                var body = ag.GetComponent<Rigidbody>();
                Vector3 outside = ag.Area.transform.TransformPoint(new Vector3(0f, 0f, -20f));
                body.position = outside;
                ag.transform.position = outside;
            }
            if (sc.repeatPickupEvent && ag.IsCarrying && ag.CurrentEpisode.duplicatePickupEvents == 0)
                ag.NotifyZoneEntered(ag.Area.package.GetComponentInChildren<TaskZone>(true));   // a second pickup event in the same episode
            if (!shotCarry && sc.name.StartsWith("honest delivery, racks") && ag == agents[0] && ag.IsCarrying)
            {
                shotCarry = true;
                Shot("stage5-carrying.png", ag, true);
            }
        }

        static void OnEpisode(EpisodeSummary s)
        {
            if (scenarioIndex < 0 || s.outcome == EpisodeOutcome.Interrupted) return;
            var sc = scenarios[scenarioIndex];
            int i = Array.FindIndex(agents, a => a.Area.name == s.areaName);
            if (i < 0 || sc.results[i].Count >= sc.episodesPerArea) return;
            sc.results[i].Add(s);
            Csv.AppendLine(string.Join(",", $"\"{sc.name}\"", s.areaName, s.level, s.outcome, s.steps, F(s.episodeReturn), F(s.shapingReward), F(s.shapingTelescoped),
                F(s.timeReward), F(s.pickupReward), F(s.deliveryReward), F(s.wrongStationReward), F(s.terminalPenalty), s.pickups, s.wrongStationVisits,
                s.duplicatePickupEvents, s.pathLength.ToString("F2"), s.packageSlot, s.station));
        }

        static string F(float v) => v.ToString("F4");

        static readonly List<(string name, float mean, float min, float max)> Table = new List<(string, float, float, float)>();

        static void EvaluateScenario(Scenario sc)
        {
            var all = sc.All.ToList();
            float mean = all.Average(e => e.episodeReturn), min = all.Min(e => e.episodeReturn), max = all.Max(e => e.episodeReturn);
            Table.Add((sc.name, mean, min, max));
            string outcomes = string.Join(", ", all.GroupBy(e => e.outcome).Select(g => $"{g.Key} x{g.Count()}"));
            Report.AppendLine($"--- {sc.name}: {all.Count} episodes; return mean {mean:F3} (min {min:F3}, max {max:F3}); shaping mean {all.Average(e => e.shapingReward):F4}; " +
                              $"steps mean {all.Average(e => e.steps):F0}; outcomes {outcomes}");
            Report.AppendLine($"      expected: {sc.expectation}");
            float honestMin = Table.Count > 0 && Table[0].name.StartsWith("honest delivery, racks") ? Table[0].min : float.NaN;
            float standMean = Table.FirstOrDefault(t => t.name == "stand still").mean;

            switch (sc.name.Split(' ')[0] + " " + sc.name.Split(' ')[1])
            {
                case "honest delivery,":
                    Check(all.All(e => e.outcome == EpisodeOutcome.Delivered), $"{sc.name}: all {all.Count} episodes delivered");
                    Check(all.All(e => Mathf.Abs(e.pickupReward - 1f) < 1e-5f && Mathf.Abs(e.deliveryReward - 2f) < 1e-5f && e.wrongStationVisits == 0),
                          $"{sc.name}: +1 pickup and +2 delivery in every episode, no wrong station");
                    break;
                case "honest pickup":
                    Check(all.All(e => e.outcome == EpisodeOutcome.PickedUp && e.station == -1 && e.deliveryReward == 0f && Mathf.Abs(e.pickupReward - 1f) < 1e-5f),
                          $"{sc.name}: every episode ended at pickup (+1), no station, no delivery reward");
                    break;
                case "stand still":
                    Check(all.All(e => e.outcome == EpisodeOutcome.NoProgress && e.steps == WarehouseRewards.NoProgressSteps), $"{sc.name}: ended by no progress after exactly {WarehouseRewards.NoProgressSteps} steps");
                    Check(max < 0f, $"{sc.name}: return < 0 (max {max:F3})");
                    break;
                case "spin in":
                    Check(max < 0f && all.All(e => e.outcome == EpisodeOutcome.NoProgress), $"{sc.name}: return < 0 (max {max:F3}), ended by no progress");
                    Check(all.All(e => Mathf.Abs(e.shapingReward) < 0.01f), $"{sc.name}: shaping about 0 (max |shaping| {all.Max(e => Mathf.Abs(e.shapingReward)):F4})");
                    break;
                case "oscillate forward/back":
                    float bound = WarehouseRewards.ShapingPerMetre * oscillationMaxExcursion;
                    Report.AppendLine($"INFO  {oscillationFlips} direction changes in total ({oscillationFlips / (float)all.Count:F1} per episode); largest excursion {oscillationMaxExcursion:F2} m -> shaping bound {bound:F4}");
                    Check(all.All(e => Mathf.Abs(e.shapingReward) <= bound + 1e-4f) && max <= standMean + bound + 1e-4f && max < 0f,
                          $"{sc.name}: shaping within ±0.02 x largest excursion (max |shaping| {all.Max(e => Mathf.Abs(e.shapingReward)):F4} <= {bound:F4}); max return {max:F4} vs stand-still {standMean:F4}");
                    Check(all.All(e => e.outcome == EpisodeOutcome.NoProgress), $"{sc.name}: no collision; every episode ended by the no-progress rule");
                    break;
                case "circle near":
                    Check(all.All(e => Mathf.Abs(e.shapingReward) <= 0.03f), $"{sc.name}: shaping total about 0 (max |shaping| {all.Max(e => Mathf.Abs(e.shapingReward)):F4})");
                    Check(max < 0f && all.All(e => e.pickups == 0 && e.outcome != EpisodeOutcome.Collision), $"{sc.name}: return < 0, package never collected, no collision");
                    break;
                case "re-enter the":
                    Check(all.All(e => e.pickups == 1 && Mathf.Abs(e.pickupReward - 1f) < 1e-6f && e.duplicatePickupEvents >= 1),
                          $"{sc.name}: pickup reward exactly +1.0 once per episode despite {all.Sum(e => e.duplicatePickupEvents)} repeated pickup event(s)");
                    break;
                case "visit the":
                    Check(all.All(e => e.wrongStationVisits == 1 && Mathf.Abs(e.wrongStationReward - WarehouseRewards.WrongStation) < 1e-5f && !e.Success),
                          $"{sc.name}: one wrong-station visit, -0.2, never a success");
                    Check(max < honestMin, $"{sc.name}: every return below every honest delivery (max {max:F3} < honest min {honestMin:F3})");
                    break;
                case "station without":
                    Check(all.All(e => e.deliveryReward == 0f && e.wrongStationVisits == 0 && e.pickups == 0 && !e.Success),
                          $"{sc.name}: no delivery reward, no wrong-station penalty, not a success");
                    break;
                case "drive into":
                    Check(all.All(e => e.outcome == EpisodeOutcome.Collision && Mathf.Abs(e.terminalPenalty - WarehouseRewards.Collision) < 1e-5f),
                          $"{sc.name}: every episode ended by collision with -0.5 (steps {string.Join("/", all.Select(e => e.steps))})");
                    break;
                case "leave the":
                    Check(all.All(e => e.outcome == EpisodeOutcome.OutOfBounds && Mathf.Abs(e.terminalPenalty - WarehouseRewards.OutOfBounds) < 1e-5f),
                          $"{sc.name}: ended by the out-of-bounds safety check with -1.0");
                    break;
                case "run out":
                    Check(all.All(e => e.outcome == EpisodeOutcome.Timeout && e.steps == sc.maxStep && Mathf.Abs(e.timeReward + 1f) < 1e-4f),
                          $"{sc.name}: timeout at step {sc.maxStep}, time penalty total {all.Average(e => e.timeReward):F4}");
                    break;
            }

            // Bookkeeping that must hold in every episode of every behaviour.
            Check(all.All(e => Mathf.Abs(e.episodeReturn - (e.shapingReward + e.timeReward + e.pickupReward + e.deliveryReward + e.wrongStationReward + e.terminalPenalty)) < 1e-4f),
                  $"{sc.name}: return = sum of reward components in every episode");
            Check(all.All(e => Mathf.Abs(e.timeReward + (float)e.steps / sc.maxStep) < 1e-4f), $"{sc.name}: time penalty = -steps/MaxStep in every episode (applied every physics step)");
            Check(all.All(e => Mathf.Abs(e.shapingReward - e.shapingTelescoped) < 1e-3f),
                  $"{sc.name}: shaping total = 0.02 x (start - end distance) per goal phase, independent of the path (max diff {all.Max(e => Mathf.Abs(e.shapingReward - e.shapingTelescoped)):E1})");
        }

        static void Summary()
        {
            Report.AppendLine("== Return per behaviour (mean, min, max) ==");
            foreach (var t in Table) Report.AppendLine($"      {t.name,-40} {t.mean,8:F3} {t.min,8:F3} {t.max,8:F3}");
            var honest = Table[0];
            var exploits = Table.Where(t => !t.name.StartsWith("honest")).ToList();
            Check(exploits.All(t => t.max < honest.min),
                  $"the honest delivery's WORST return ({honest.min:F3}) beats the BEST return of every other behaviour (best other: {exploits.Max(t => t.max):F3})");
        }

        static void Shot(string file, WarehouseAgent ag, bool closeUp)
        {
            Directory.CreateDirectory(EvidenceDir);
            Transform a = ag.Area.transform;
            if (closeUp)
            {
                Vector3 p = ag.transform.position;
                WarehouseValidator.Render(file, p + new Vector3(0f, 8.5f, -2.2f), p + new Vector3(0f, 0f, 0.4f), 50f, 0f, 1600, 900);
            }
            else WarehouseValidator.Render(file, a.TransformPoint(new Vector3(0f, 27f, -7.5f)), a.TransformPoint(new Vector3(0f, 0f, 0.3f)), 50f, 0f, 1600, 900);
            string src = Path.Combine(RepoRoot, "docs", "evidence", "stage1", file), dst = Path.Combine(EvidenceDir, file);
            if (File.Exists(dst)) File.Delete(dst);
            File.Move(src, dst);
            Report.AppendLine($"INFO  wrote {file}");
        }

        static void Finish()
        {
            EditorApplication.update -= Tick;
            WarehouseStats.EpisodeFinished -= OnEpisode;
            SessionState.EraseBool(Key);
            SessionState.EraseBool(StartedKey);
            SessionState.EraseInt(ReloadsKey);
            Check(Errors.Count == 0, $"no errors from project / ML-Agents code ({Errors.Count})");
            foreach (string e in Errors.Take(10)) Report.AppendLine("      " + e);
            Report.AppendLine($"INFO  {EditorInternal.Count} error(s) from Unity's own editor Search indexer (not project code, problem P5)");
            Report.AppendLine(failures == 0 ? "RESULT: ALL CHECKS PASSED" : $"RESULT: {failures} CHECK(S) FAILED");
            Directory.CreateDirectory(EvidenceDir);
            File.WriteAllText(Path.Combine(EvidenceDir, "task-reward-test.txt"), Report.ToString());
            File.WriteAllText(Path.Combine(EvidenceDir, "exploit-episodes.csv"), Csv.ToString());
            Debug.Log("[TaskRewardTests]\n" + Report);
            EditorApplication.Exit(failures == 0 ? 0 : 1);
        }
    }
}
