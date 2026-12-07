using System.IO;
using Unity.MLAgents.Areas;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Stage 6 comparison with ML-Agents' own TrainingAreaReplicator (decision D4 chose our AreaGridSpawner).
/// Makes a copy of the Training scene in which AreaGridSpawner is replaced by TrainingAreaReplicator
/// (same area, same 50 m spacing) plus an AreaCensus that logs what was created, and builds it as a
/// separate player: builds/replicator/ReplicatorCheck.app. The Training scene itself is not changed.
/// Headless: -executeMethod ReplicatorCheckBuilder.BuildBatch
/// </summary>
public static class ReplicatorCheckBuilder
{
    const string ScenePath = "Assets/_Project/Scenes/ReplicatorCheck.unity";
    static string RepoRoot => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
    public static string BuildPath => Path.Combine(RepoRoot, "builds", "replicator", "ReplicatorCheck.app");

    [MenuItem("RL Warehouse/Build Replicator Check Player (Stage 6)")]
    public static bool Build()
    {
        var scene = EditorSceneManager.OpenScene(WarehouseBuilder.TrainingScenePath, OpenSceneMode.Single);
        var spawner = Object.FindAnyObjectByType<AreaGridSpawner>();
        GameObject baseArea = spawner.baseArea;
        Object.DestroyImmediate(spawner.gameObject);

        var replicator = new GameObject("AreaReplicator").AddComponent<TrainingAreaReplicator>();
        replicator.baseArea = baseArea;
        replicator.numAreas = 1;                         // replaced by --num-areas when a trainer is connected
        replicator.separation = WarehouseBuilder.AreaSpacing;
        replicator.buildOnly = true;                     // the replicator's default
        new GameObject("AreaCensus").AddComponent<AreaCensus>();

        EditorSceneManager.SaveScene(scene, ScenePath);  // "save as": Training.unity stays unchanged on disk
        AssetDatabase.SaveAssets();

        Directory.CreateDirectory(Path.GetDirectoryName(BuildPath));
        BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { ScenePath },
            locationPathName = BuildPath,
            target = BuildTarget.StandaloneOSX,
            options = BuildOptions.None,
        });
        var s = report.summary;
        Debug.Log($"[ReplicatorCheckBuilder] result={s.result} errors={s.totalErrors} size={s.totalSize / (1024 * 1024)}MB");
        EditorSceneManager.OpenScene(WarehouseBuilder.TrainingScenePath, OpenSceneMode.Single);
        return s.result == BuildResult.Succeeded;
    }

    public static void BuildBatch()
    {
        bool ok = false;
        try { ok = Build(); }
        catch (System.Exception e) { Debug.LogException(e); }
        EditorApplication.Exit(ok ? 0 : 1);
    }
}
