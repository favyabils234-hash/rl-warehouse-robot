using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Unity.InferenceEngine;
using Unity.MLAgents;
using Unity.MLAgents.Policies;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Evaluates a trained policy (.onnx exported by mlagents-learn) in Unity, without a trainer.
///
/// The evaluation set is FIXED: N tasks (start pose, package slot, station) are drawn once from a seeded
/// random generator for the chosen level, so every model is tested on exactly the same tasks. The tasks are
/// handed out to the parallel areas in order; each task is recorded exactly once, whichever area runs it
/// (so long episodes still running at the end are not left out). Actions are the policy's mean action
/// (deterministic inference) unless -evalStochastic is given. The real agent, physics and reward code run.
///
/// Command line (batch mode):
///   Unity -batchmode -projectPath unity/WarehouseRobot -executeMethod PolicyEvaluation.RunBatch
///     -evalModel results/RUN/WarehouseRobot.onnx -evalName NAME -evalLevel 1 -evalEpisodes 200
///     [-evalSeed 12345] [-evalAreas 8] [-evalStochastic] [-evalLayout 3]   (Stage 8: force a rack layout)
/// Output: evaluation/NAME.csv (one row per episode) and evaluation/NAME-summary.txt; exit code 0 / 1.
/// </summary>
public static class PolicyEvaluation
{
    const string Key = "PolicyEvaluation.Running";
    const string StartedKey = "PolicyEvaluation.PlayStarted";
    const string ReloadsKey = "PolicyEvaluation.ReloadsInPlay";
    const string ArgsKey = "PolicyEvaluation.Args";
    const string ModelAssetPath = "Assets/_Project/Models/Eval/EvalModel.onnx";
    static string RepoRoot => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));

    [Serializable]
    class Settings
    {
        public string model, name;
        public int level = 1, episodes = 200, seed = 12345, areas = 8, layout = -1;   // layout -1 = as the level draws it
        public bool stochastic;
    }

    public static void RunBatch()
    {
        var s = new Settings();
        string[] a = Environment.GetCommandLineArgs();
        for (int i = 0; i < a.Length - 1; i++)
        {
            switch (a[i])
            {
                case "-evalModel": s.model = a[i + 1]; break;
                case "-evalName": s.name = a[i + 1]; break;
                case "-evalLevel": s.level = int.Parse(a[i + 1]); break;
                case "-evalEpisodes": s.episodes = int.Parse(a[i + 1]); break;
                case "-evalSeed": s.seed = int.Parse(a[i + 1]); break;
                case "-evalAreas": s.areas = int.Parse(a[i + 1]); break;
                case "-evalLayout": s.layout = int.Parse(a[i + 1]); break;   // Stage 8: e.g. 3 = held-back layout
            }
        }
        s.stochastic = a.Contains("-evalStochastic");
        if (string.IsNullOrEmpty(s.model) || string.IsNullOrEmpty(s.name))
        {
            Debug.LogError("[PolicyEvaluation] -evalModel and -evalName are required");
            EditorApplication.Exit(1);
            return;
        }
        string modelPath = Path.IsPathRooted(s.model) ? s.model : Path.Combine(RepoRoot, s.model);
        if (!File.Exists(modelPath))
        {
            Debug.LogError($"[PolicyEvaluation] model not found: {modelPath}");
            EditorApplication.Exit(1);
            return;
        }
        // Import the model as a Unity asset (the Inference Engine runs .onnx files through its importer).
        string dst = Path.Combine(RepoRoot, "unity", "WarehouseRobot", ModelAssetPath);
        Directory.CreateDirectory(Path.GetDirectoryName(dst));
        File.Copy(modelPath, dst, true);
        AssetDatabase.ImportAsset(ModelAssetPath, ImportAssetOptions.ForceUpdate);

        SessionState.SetString(ArgsKey, JsonUtility.ToJson(s));
        SessionState.SetBool(Key, true);
        SessionState.EraseBool(StartedKey);
        SessionState.EraseInt(ReloadsKey);
        Runner.Attach();
    }

    [InitializeOnLoad]
    static class Runner
    {
        static readonly List<string> Errors = new List<string>();
        static Settings settings;
        static double loadedAt, startReal;
        static bool reloadedDuringPlay;
        static int stage;
        static WarehouseAgent[] agents;
        static WarehouseArea.EpisodeTask[] tasks;
        static EpisodeSummary?[] results;
        static Dictionary<string, int> currentTask;   // area name -> index of the task it is running (-1 = filler)
        static int nextTask;
        static System.Random filler;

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
            settings = JsonUtility.FromJson<Settings>(SessionState.GetString(ArgsKey, "{}"));
            loadedAt = EditorApplication.timeSinceStartup;
            EditorApplication.update -= Tick;
            Application.logMessageReceived += (msg, stack, type) =>
            {
                if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
                if (stack.Contains("UnityEditor.Search.")) return;   // Unity editor indexer, P5
                Errors.Add($"{type}: {msg.Split('\n')[0]}");
            };
            EditorApplication.update += Tick;
        }

        static void Tick()
        {
            double now = EditorApplication.timeSinceStartup;
            if (!EditorApplication.isPlaying)
            {
                if (SessionState.GetBool(StartedKey, false) || EditorApplication.isPlayingOrWillChangePlaymode) return;
                if (EditorApplication.isCompiling || EditorApplication.isUpdating) { loadedAt = now; return; }
                if (now - loadedAt < 10.0) return;   // wait for an idle editor before Play (P8)
                EditorSceneManager.OpenScene(WarehouseBuilder.TrainingScenePath, OpenSceneMode.Single);
                Object.FindAnyObjectByType<AreaGridSpawner>().fallbackNumAreas = settings.areas;   // in memory only
                SessionState.SetBool(StartedKey, true);
                EditorApplication.isPlaying = true;
                return;
            }
            if (reloadedDuringPlay) { Fail("a script reload (domain reload) happened during Play mode (P8)"); return; }
            if (startReal == 0) startReal = now;

            if (stage == 0)
            {
                if (now - startReal < 2.0) return;
                Setup();
                stage = 1;
                return;
            }
            if (results.All(r => r.HasValue)) { Finish(); return; }
            if (now - startReal > 3600) Fail("evaluation did not finish within 1 hour");
        }

        static void Setup()
        {
            var model = AssetDatabase.LoadAssetAtPath<ModelAsset>(ModelAssetPath);
            if (model == null) { Fail($"could not load {ModelAssetPath} as a model"); return; }
            agents = Object.FindObjectsByType<WarehouseAgent>().OrderBy(a => a.Area.name).ToArray();

            // The fixed evaluation set: same seed + level => same tasks, for every model.
            var saved = UnityEngine.Random.state;
            UnityEngine.Random.InitState(settings.seed);
            tasks = Enumerable.Range(0, settings.episodes).Select(_ => agents[0].Area.SampleTask(settings.level, settings.layout)).ToArray();
            UnityEngine.Random.state = saved;
            results = new EpisodeSummary?[settings.episodes];
            currentTask = new Dictionary<string, int>();
            filler = new System.Random(settings.seed + 1);
            nextTask = 0;

            WarehouseStats.EpisodeFinished += OnEpisode;
            foreach (var a in agents)
            {
                a.GetComponent<BehaviorParameters>().DeterministicInference = !settings.stochastic;
                a.SetModel(WarehouseAgent.BehaviorNameValue, model, InferenceDevice.Default);
                a.TaskSource = NextTask;
                currentTask[a.Area.name] = -1;
                a.EndEpisode();   // the warm-up episode ends unrecorded; the first evaluation task starts
            }
            Time.timeScale = 20f;
            Time.maximumDeltaTime = 1f;
            Debug.Log($"[PolicyEvaluation] {settings.name}: {settings.episodes} tasks, level {settings.level}, seed {settings.seed}, " +
                      $"{agents.Length} areas, {(settings.stochastic ? "stochastic" : "deterministic")} actions");
        }

        static WarehouseArea.EpisodeTask NextTask(WarehouseAgent agent)
        {
            if (nextTask < tasks.Length)
            {
                currentTask[agent.Area.name] = nextTask;
                return tasks[nextTask++];
            }
            // All evaluation tasks handed out: keep this robot busy with unrecorded filler tasks.
            currentTask[agent.Area.name] = -1;
            UnityEngine.Random.InitState(filler.Next());
            return agent.Area.SampleTask(settings.level, settings.layout);
        }

        static void OnEpisode(EpisodeSummary s)
        {
            if (currentTask == null || !currentTask.TryGetValue(s.areaName, out int i) || i < 0) return;
            if (!results[i].HasValue) results[i] = s;
        }

        static void Finish()
        {
            EditorApplication.update -= Tick;
            WarehouseStats.EpisodeFinished -= OnEpisode;
            Time.timeScale = 1f;
            var r = results.Select(x => x.Value).ToList();
            var ci = CultureInfo.InvariantCulture;
            var csv = new StringBuilder("task,level,outcome,success,steps,seconds,return,pickups,wrong_station_visits,path_m,package_slot,station,start_x,start_z,start_yaw,layout,obstacles\n");
            for (int i = 0; i < r.Count; i++)
            {
                var e = r[i];
                csv.AppendLine(string.Join(",", i, e.level, e.outcome, e.Success ? 1 : 0, e.steps,
                    (e.steps * Time.fixedDeltaTime).ToString("F2", ci), e.episodeReturn.ToString("F4", ci), e.pickups,
                    e.wrongStationVisits, e.pathLength.ToString("F2", ci), e.packageSlot, e.station,
                    e.startLocal.x.ToString("F2", ci), e.startLocal.z.ToString("F2", ci), e.startYaw.ToString("F1", ci), e.layout, e.obstacleCount));
            }

            int n = r.Count, ok = r.Count(e => e.Success);
            double p = (double)ok / n, z = 1.96;
            double centre = (p + z * z / (2 * n)) / (1 + z * z / n);
            double half = z * Math.Sqrt(p * (1 - p) / n + z * z / (4.0 * n * n)) / (1 + z * z / n);
            string Rate(EpisodeOutcome o) => $"{100.0 * r.Count(e => e.outcome == o) / n:F1} %";
            var okEps = r.Where(e => e.Success).ToList();
            var sum = new StringBuilder();
            sum.AppendLine($"Policy evaluation: {settings.name}");
            sum.AppendLine($"model            {settings.model}");
            sum.AppendLine($"level            {settings.level}");
            sum.AppendLine($"layout           {(settings.layout >= 0 ? settings.layout + " (forced)" : "as drawn by the level")}; layouts used {string.Join(" ", Enumerable.Range(0, WarehouseLayouts.LayoutCount).Select(L => $"{L}:{r.Count(e => e.layout == L)}"))}");
            sum.AppendLine($"tasks            {n} (fixed set, seed {settings.seed}), run in {agents.Length} parallel areas");
            sum.AppendLine($"actions          {(settings.stochastic ? "stochastic (sampled)" : "deterministic (mean action)")}");
            sum.AppendLine($"success          {ok}/{n} = {100.0 * p:F1} % (95 % Wilson interval {100 * (centre - half):F1}-{100 * (centre + half):F1} %)");
            if (settings.level >= 1) sum.AppendLine($"package collected {100.0 * r.Count(e => e.pickups > 0) / n:F1} %");
            sum.AppendLine($"outcomes         delivered {Rate(EpisodeOutcome.Delivered)}, picked up (level 0) {Rate(EpisodeOutcome.PickedUp)}, collision {Rate(EpisodeOutcome.Collision)}, " +
                           $"no progress {Rate(EpisodeOutcome.NoProgress)}, timeout {Rate(EpisodeOutcome.Timeout)}, out of bounds {Rate(EpisodeOutcome.OutOfBounds)}");
            if (okEps.Count > 0)
            {
                var secs = okEps.Select(e => e.steps * Time.fixedDeltaTime).OrderBy(x => x).ToList();
                sum.AppendLine($"time to success  mean {secs.Average():F2} s, median {secs[secs.Count / 2]:F2} s, max {secs.Last():F2} s (simulated)");
                sum.AppendLine($"path (success)   mean {okEps.Average(e => e.pathLength):F2} m");
            }
            sum.AppendLine($"return           mean {r.Average(e => e.episodeReturn):F3}, min {r.Min(e => e.episodeReturn):F3}, max {r.Max(e => e.episodeReturn):F3}");
            if (settings.level >= 2)
                sum.AppendLine("success by pallet count " + string.Join(", ", Enumerable.Range(0, WarehouseLayouts.MaxObstacles + 1)
                    .Where(k => r.Any(e => e.obstacleCount == k)).Select(k => $"{k}: {r.Count(e => e.obstacleCount == k && e.Success)}/{r.Count(e => e.obstacleCount == k)}")));
            sum.AppendLine($"wrong-station visits per episode {r.Average(e => e.wrongStationVisits):F3}");
            sum.AppendLine($"errors from project / ML-Agents code: {Errors.Count}");
            foreach (string e in Errors.Take(5)) sum.AppendLine("  " + e);

            string dir = Path.Combine(RepoRoot, "evaluation");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, settings.name + ".csv"), csv.ToString());
            File.WriteAllText(Path.Combine(dir, settings.name + "-summary.txt"), sum.ToString());
            Debug.Log("[PolicyEvaluation]\n" + sum);
            Cleanup();
            EditorApplication.Exit(Errors.Count == 0 ? 0 : 1);
        }

        static void Fail(string why)
        {
            EditorApplication.update -= Tick;
            Debug.LogError("[PolicyEvaluation] FAILED: " + why);
            Cleanup();
            EditorApplication.Exit(1);
        }

        static void Cleanup()
        {
            SessionState.EraseBool(Key);
            SessionState.EraseBool(StartedKey);
            SessionState.EraseInt(ReloadsKey);
            SessionState.EraseString(ArgsKey);
        }
    }
}
