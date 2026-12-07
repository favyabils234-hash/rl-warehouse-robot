using System;
using System.IO;
using System.Linq;
using System.Text;
using Unity.InferenceEngine;
using Unity.MLAgents.Policies;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Tests a trained model (.onnx from mlagents-learn) in Unity, without training: all 8 robots drive with the
/// model (mean action, no randomness) until every robot has finished the requested number of episodes, then
/// the success, collision and timeout rates are written to evaluation/NAME.txt. With -evalVideo the first
/// room is filmed in real time (the demo video for the submission).
///
///   Unity -batchmode -projectPath unity/WarehouseRobot -executeMethod EvaluateModel.RunBatch
///         -evalModel results/E0_baseline/WarehouseRobot.onnx -evalName E0 [-evalEpisodes 25] [-evalVideo evaluation/demo.mp4]
/// </summary>
public static class EvaluateModel
{
    const string ModelAssetPath = "Assets/_Project/Models/Eval/EvalModel.onnx";
    const string Key = "EvaluateModel.Args";
    const string StartedKey = "EvaluateModel.Started";
    static string RepoRoot => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));

    [Serializable]
    class Settings { public string model, name, video; public int episodesPerRobot = 25; public bool deterministic; }

    public static void RunBatch()
    {
        var s = new Settings();
        string[] a = Environment.GetCommandLineArgs();
        for (int i = 0; i < a.Length - 1; i++)
        {
            if (a[i] == "-evalModel") s.model = a[i + 1];
            if (a[i] == "-evalName") s.name = a[i + 1];
            if (a[i] == "-evalEpisodes") s.episodesPerRobot = int.Parse(a[i + 1]);
            if (a[i] == "-evalVideo") s.video = a[i + 1];
        }
        s.deterministic = Array.IndexOf(a, "-evalDeterministic") >= 0;   // default: sample actions, as in training
        string modelPath = Path.Combine(RepoRoot, s.model ?? "");
        if (string.IsNullOrEmpty(s.name) || !File.Exists(modelPath))
        {
            Debug.LogError($"[EvaluateModel] need -evalName and an existing -evalModel ({modelPath})");
            EditorApplication.Exit(1);
            return;
        }
        // The Inference Engine loads models as Unity assets, so copy the .onnx into the project first.
        string dst = Path.Combine(RepoRoot, "unity", "WarehouseRobot", ModelAssetPath);
        Directory.CreateDirectory(Path.GetDirectoryName(dst));
        File.Copy(modelPath, dst, true);
        AssetDatabase.ImportAsset(ModelAssetPath, ImportAssetOptions.ForceUpdate);

        SessionState.SetString(Key, JsonUtility.ToJson(s));   // survives the script reload when Play mode starts
        SessionState.EraseBool(StartedKey);
        Runner.Attach();
    }

    // Lives across the script reload that happens when Play mode starts.
    [InitializeOnLoad]
    static class Runner
    {
        static Settings settings;
        static double loadedAt, playStart;
        static WarehouseAgent[] agents;
        static int errors;

        static Runner()
        {
            if (!string.IsNullOrEmpty(SessionState.GetString(Key, ""))) Attach();
        }

        internal static void Attach()
        {
            settings = JsonUtility.FromJson<Settings>(SessionState.GetString(Key, "{}"));
            loadedAt = EditorApplication.timeSinceStartup;
            Application.logMessageReceived += (msg, stack, type) =>
            {
                if ((type == LogType.Error || type == LogType.Exception) && !stack.Contains("UnityEditor.Search.")) errors++;
            };
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
        }

        static void Tick()
        {
            double now = EditorApplication.timeSinceStartup;
            if (!EditorApplication.isPlaying)
            {
                if (SessionState.GetBool(StartedKey, false) || EditorApplication.isPlayingOrWillChangePlaymode) return;
                if (EditorApplication.isCompiling || EditorApplication.isUpdating) { loadedAt = now; return; }
                if (now - loadedAt < 10.0) return;   // let the editor finish importing before Play
                EditorSceneManager.OpenScene(WarehouseBuilder.TrainingScenePath, OpenSceneMode.Single);
                SessionState.SetBool(StartedKey, true);
                EditorApplication.isPlaying = true;
                return;
            }
            if (playStart == 0) playStart = now;
            if (agents == null)
            {
                if (now - playStart < 2.0) return;
                Setup();
                return;
            }
            if (agents.All(ag => ag.episodes >= settings.episodesPerRobot)) Finish();
            else if (now - playStart > 3600) { Debug.LogError("[EvaluateModel] did not finish within 1 hour"); Quit(1); }
        }

        static void Setup()
        {
            var model = AssetDatabase.LoadAssetAtPath<ModelAsset>(ModelAssetPath);
            agents = Object.FindObjectsByType<WarehouseAgent>().OrderBy(ag => ag.area.name).ToArray();
            foreach (var ag in agents)
            {
                ag.GetComponent<BehaviorParameters>().DeterministicInference = settings.deterministic;
                ag.SetModel(WarehouseBuilder.BehaviorName, model, InferenceDevice.Default);
                ag.EndEpisode();                         // start a fresh episode with the model
                ag.episodes = ag.successes = ag.collisions = 0;
            }
            bool video = !string.IsNullOrEmpty(settings.video);
            Time.timeScale = video ? 1f : 20f;           // real time for the video, fast otherwise
            if (video) DemoCapture.Begin(agents[0], Path.Combine(RepoRoot, settings.video));
            Debug.Log($"[EvaluateModel] {settings.name}: {agents.Length} robots x {settings.episodesPerRobot} episodes");
        }

        static void Finish()
        {
            DemoCapture.End();
            int n = agents.Sum(ag => ag.episodes), ok = agents.Sum(ag => ag.successes), hit = agents.Sum(ag => ag.collisions);
            var sb = new StringBuilder();
            sb.AppendLine($"Evaluation: {settings.name}");
            sb.AppendLine($"model      {settings.model}");
            sb.AppendLine($"episodes   {n} ({agents.Length} robots, at least {settings.episodesPerRobot} each, {(settings.deterministic ? "deterministic (mean) actions" : "sampled actions as in training")}, 4 pallets)");
            sb.AppendLine($"success    {ok}/{n} = {100.0 * ok / n:F1} %");
            sb.AppendLine($"collision  {hit}/{n} = {100.0 * hit / n:F1} %");
            sb.AppendLine($"timeout    {n - ok - hit}/{n} = {100.0 * (n - ok - hit) / n:F1} %");
            sb.AppendLine($"errors     {errors}");
            Directory.CreateDirectory(Path.Combine(RepoRoot, "evaluation"));
            File.WriteAllText(Path.Combine(RepoRoot, "evaluation", settings.name + ".txt"), sb.ToString());
            Debug.Log("[EvaluateModel]\n" + sb);
            Quit(errors == 0 ? 0 : 1);
        }

        static void Quit(int code)
        {
            EditorApplication.update -= Tick;
            SessionState.EraseString(Key);
            SessionState.EraseBool(StartedKey);
            EditorApplication.Exit(code);
        }
    }
}
