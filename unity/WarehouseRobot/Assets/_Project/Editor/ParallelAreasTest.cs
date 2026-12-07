using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Stage 6 evidence that the parallel areas are really independent environments (Play mode, no trainer).
///
/// Twelve areas run at once. Every robot is driven by its own random, untrained-looking policy (smoothly
/// changing random commands, a different random stream per area), so episodes end at different times and
/// for different reasons. The test records every episode end (area, simulated time, outcome, task) and checks:
///   - 12 areas and 12 agents exist, each agent belongs to its own area, areas are 50 m apart;
///   - every area completes several episodes on its own;
///   - episode ends are NOT synchronised: areas end at different times and after different numbers of episodes;
///   - tasks differ between areas (package slot / station drawn per area);
///   - every robot stays inside its own area (no robot drifts into another area).
/// Writes docs/evidence/stage6/parallel-areas-test.txt, parallel-episode-ends.csv and an overview screenshot.
/// Menu: RL Warehouse/Tests/Parallel Areas Test (Stage 6). Headless: -executeMethod ParallelAreasTest.PlayModeBatch
/// </summary>
public static class ParallelAreasTest
{
    const string Key = "ParallelAreasTest.Running";
    const string StartedKey = "ParallelAreasTest.PlayStarted";
    const string ReloadsKey = "ParallelAreasTest.ReloadsInPlay";
    const int Areas = 12;
    const int EpisodesPerArea = 4;
    static string RepoRoot => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
    static string EvidenceDir => Path.Combine(RepoRoot, "docs", "evidence", "stage6");

    [MenuItem("RL Warehouse/Tests/Parallel Areas Test (Stage 6)")]
    public static void Run()
    {
        // Same reload-safe start as the Stage 5 tests (problem P8): wait until the editor is idle.
        SessionState.SetBool(Key, true);
        SessionState.EraseBool(StartedKey);
        SessionState.EraseInt(ReloadsKey);
        Runner.Attach();
    }

    public static void PlayModeBatch() => Run();

    struct EndEvent
    {
        public int area;
        public float time;
        public EpisodeSummary s;
    }

    [InitializeOnLoad]
    static class Runner
    {
        static readonly StringBuilder Report = new StringBuilder();
        static readonly List<string> Errors = new List<string>();
        static readonly List<string> EditorInternal = new List<string>();
        static readonly List<EndEvent> Ends = new List<EndEvent>();
        static int failures, stage;
        static double loadedAt, startReal;
        static bool reloadedDuringPlay, shot;
        static WarehouseAgent[] agents;
        static Dictionary<string, int> areaIndex;
        static Vector3[] command, target;
        static System.Random[] rng;
        static float maxDistanceOutside;

        static Runner()
        {
            if (!SessionState.GetBool(Key, false)) return;
            if (SessionState.GetBool(StartedKey, false))
            {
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
            if (startReal == 0) startReal = now;

            switch (stage)
            {
                case 0:
                    if (now - startReal < 2.0) return;
                    Setup();
                    stage = 1;
                    break;
                case 1:
                    TrackBounds();
                    if (!shot && Time.fixedTime > 20f) { Overview(); shot = true; }
                    bool done = Enumerable.Range(0, Areas).All(i => Ends.Count(e => e.area == i) >= EpisodesPerArea);
                    if (done || now - startReal > 600)
                    {
                        if (!done) Check(false, $"every area finished {EpisodesPerArea} episodes within 10 minutes");
                        Time.timeScale = 1f;
                        Evaluate();
                        Finish();
                    }
                    break;
            }
        }

        static void Setup()
        {
            agents = Object.FindObjectsByType<WarehouseAgent>().OrderBy(a => a.Area.transform.position.z)
                           .ThenBy(a => a.Area.transform.position.x).ToArray();
            var areas = Object.FindObjectsByType<WarehouseArea>();
            Report.AppendLine($"== Stage 6: {Areas} parallel areas, random policy per area, no trainer ==");
            Check(areas.Length == Areas && agents.Length == Areas, $"{Areas} areas and {Areas} agents in Play mode ({areas.Length}, {agents.Length})");
            Check(agents.All(a => a.Area != null && a.transform.IsChildOf(a.Area.transform)), "every agent belongs to (is inside) its own area");
            Check(agents.Select(a => a.Area).Distinct().Count() == agents.Length, "no two agents share an area");
            float minGap = float.MaxValue;
            for (int i = 0; i < areas.Length; i++)
                for (int j = i + 1; j < areas.Length; j++)
                    minGap = Mathf.Min(minGap, Vector3.Distance(areas[i].transform.position, areas[j].transform.position));
            Check(minGap >= WarehouseBuilder.Width + 12f, $"closest two areas are {minGap:F1} m apart (>= room width 24 m + ray length 12 m)");

            areaIndex = new Dictionary<string, int>();
            command = new Vector3[Areas];
            target = new Vector3[Areas];
            rng = new System.Random[Areas];
            for (int i = 0; i < Areas; i++)
            {
                areaIndex[agents[i].Area.name] = i;
                rng[i] = new System.Random(1000 + i);   // a different random stream per area
                int k = i;
                agents[i].ScriptedPolicy = _ => RandomCommand(k);
                agents[i].EndEpisode();                  // start everyone from a fresh random task
            }
            Ends.Clear();
            WarehouseStats.EpisodeFinished += OnEpisode;
            Time.timeScale = 20f;
            Time.maximumDeltaTime = 1f;
        }

        /// <summary>Random command that drifts toward a new random target command every ~1 s (smooth, like an untrained policy).</summary>
        static Vector3 RandomCommand(int i)
        {
            var r = rng[i];
            if (r.NextDouble() < 0.1)   // about once per second at 10 decisions/s
                target[i] = new Vector3((float)(r.NextDouble() * 2 - 1), (float)(r.NextDouble() * 2 - 1), (float)(r.NextDouble() * 2 - 1));
            command[i] = Vector3.Lerp(command[i], target[i], 0.3f);
            return command[i];
        }

        static void OnEpisode(EpisodeSummary s)
        {
            if (!areaIndex.TryGetValue(s.areaName, out int i)) return;
            if (s.outcome == EpisodeOutcome.Interrupted) return;   // the EndEpisode() calls in Setup
            Ends.Add(new EndEvent { area = i, time = Time.fixedTime, s = s });
        }

        static void TrackBounds()
        {
            foreach (var a in agents)
            {
                // Distance outside the robot's OWN area (0 while inside). An out-of-bounds episode ends at 0.5 m.
                Vector3 local = a.Area.transform.InverseTransformPoint(a.transform.position);
                float dx = Mathf.Max(0f, Mathf.Abs(local.x) - WarehouseBuilder.Width / 2f);
                float dz = Mathf.Max(0f, Mathf.Abs(local.z) - WarehouseBuilder.Depth / 2f);
                maxDistanceOutside = Mathf.Max(maxDistanceOutside, Mathf.Sqrt(dx * dx + dz * dz));
            }
        }

        static void Evaluate()
        {
            WarehouseStats.EpisodeFinished -= OnEpisode;
            var csv = new StringBuilder("area,end_time_s,steps,outcome,level,package_slot,station,return\n");
            foreach (var e in Ends.OrderBy(e => e.time))
                csv.AppendLine($"{e.area},{e.time:F2},{e.s.steps},{e.s.outcome},{e.s.level},{e.s.packageSlot},{e.s.station},{e.s.episodeReturn:F3}");
            Directory.CreateDirectory(EvidenceDir);
            File.WriteAllText(Path.Combine(EvidenceDir, "parallel-episode-ends.csv"), csv.ToString());

            Report.AppendLine();
            Report.AppendLine("INFO  per area: episodes ended | end times (simulated s) | outcomes");
            for (int i = 0; i < Areas; i++)
            {
                var mine = Ends.Where(e => e.area == i).OrderBy(e => e.time).ToList();
                Report.AppendLine($"INFO  area {i,2}: {mine.Count,2} | {string.Join(" ", mine.Select(e => e.time.ToString("F1")))} | " +
                                  string.Join(" ", mine.Select(e => e.s.outcome)));
            }
            Report.AppendLine();

            Check(Enumerable.Range(0, Areas).All(i => Ends.Count(e => e.area == i) >= EpisodesPerArea),
                  $"every area finished at least {EpisodesPerArea} episodes on its own ({Ends.Count} episode ends in total)");

            // Not synchronised: how many episode ends happened at exactly the same physics step as an end in another area?
            int sameStep = Ends.Count(e => Ends.Any(o => o.area != e.area && Mathf.Abs(o.time - e.time) < 0.001f));
            Check(sameStep <= Ends.Count / 10, $"episode ends are not synchronised: {sameStep} of {Ends.Count} ends coincide with an end in another area at the same physics step (<= 10%)");
            float firstEndSpread = Enumerable.Range(0, Areas).Select(i => Ends.Where(e => e.area == i).Min(e => e.time)).DefaultIfEmpty(0).Max()
                                 - Enumerable.Range(0, Areas).Select(i => Ends.Where(e => e.area == i).Min(e => e.time)).DefaultIfEmpty(0).Min();
            Check(firstEndSpread > 1f, $"first episode ends are spread over {firstEndSpread:F1} s of simulated time (> 1 s)");
            var counts = Enumerable.Range(0, Areas).Select(i => Ends.Count(e => e.area == i)).ToArray();
            Check(counts.Distinct().Count() > 1, $"areas completed different numbers of episodes in the same time ({string.Join(", ", counts)})");
            var lengths = Ends.Select(e => e.s.steps).ToArray();
            Check(lengths.Distinct().Count() >= lengths.Length / 2, $"episode lengths differ ({lengths.Distinct().Count()} distinct lengths in {lengths.Length} episodes, {lengths.Min()}-{lengths.Max()} steps)");
            var outcomes = Ends.GroupBy(e => e.s.outcome).Select(g => $"{g.Key} {g.Count()}");
            Report.AppendLine($"INFO  outcomes: {string.Join(", ", outcomes)}");
            var firstTasks = Enumerable.Range(0, Areas).Select(i => Ends.Where(e => e.area == i).OrderBy(e => e.time).First().s)
                                       .Select(s => (s.packageSlot, s.station)).ToArray();
            Check(firstTasks.Distinct().Count() >= 6, $"areas get different tasks: {firstTasks.Distinct().Count()} distinct (slot, station) pairs among the {Areas} first episodes");
            Check(maxDistanceOutside <= WarehouseRewards.OutOfBoundsMargin + 0.3f,
                  $"no robot drifted into another area: max distance outside its own room {maxDistanceOutside:F2} m (episode ends at {WarehouseRewards.OutOfBoundsMargin} m)");
        }

        static void Overview()
        {
            Directory.CreateDirectory(EvidenceDir);
            // Areas are laid out 4 per row, 50 m apart: rows at z = 0, 50, 100.
            float spanX = 3 * WarehouseBuilder.AreaSpacing, spanZ = 2 * WarehouseBuilder.AreaSpacing;
            var centre = new Vector3(spanX / 2f, 0f, spanZ / 2f);
            WarehouseValidator.Render("stage6-twelve-areas.png", centre + new Vector3(0f, 150f, -95f), centre, 50f, 0f, 1920, 1080);
            string src = Path.Combine(RepoRoot, "docs", "evidence", "stage1", "stage6-twelve-areas.png");
            string dst = Path.Combine(EvidenceDir, "stage6-twelve-areas.png");
            if (File.Exists(dst)) File.Delete(dst);
            File.Move(src, dst);
            Report.AppendLine($"INFO  wrote stage6-twelve-areas.png at simulated time {Time.fixedTime:F1} s");
        }

        static void Finish()
        {
            EditorApplication.update -= Tick;
            SessionState.EraseBool(Key);
            SessionState.EraseBool(StartedKey);
            SessionState.EraseInt(ReloadsKey);
            Check(Errors.Count == 0, $"no errors from project / ML-Agents code ({Errors.Count})");
            foreach (string e in Errors.Take(10)) Report.AppendLine("      " + e);
            Report.AppendLine($"INFO  {EditorInternal.Count} error(s) from Unity's own editor Search indexer (not project code, problem P5)");
            Report.AppendLine(failures == 0 ? "RESULT: ALL CHECKS PASSED" : $"RESULT: {failures} CHECK(S) FAILED");
            Directory.CreateDirectory(EvidenceDir);
            File.WriteAllText(Path.Combine(EvidenceDir, "parallel-areas-test.txt"), Report.ToString());
            Debug.Log("[ParallelAreasTest]\n" + Report);
            EditorApplication.Exit(failures == 0 ? 0 : 1);
        }
    }
}
