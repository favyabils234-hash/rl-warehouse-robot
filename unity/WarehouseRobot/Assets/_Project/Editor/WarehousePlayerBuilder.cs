using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// Builds a macOS player of the Training scene for training with mlagents-learn --env
/// (needed for --num-envs, i.e. several Unity processes, and for --no-graphics).
/// Output: builds/warehouse/WarehouseTraining.app (gitignored).
/// Headless: -executeMethod WarehousePlayerBuilder.BuildTrainingPlayerBatch
/// </summary>
public static class WarehousePlayerBuilder
{
    static string RepoRoot => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
    public static string BuildPath => Path.Combine(RepoRoot, "builds", "warehouse", "WarehouseTraining.app");

    [MenuItem("RL Warehouse/Build Training Player")]
    public static bool BuildTrainingPlayer()
    {
        // Same player settings as the verified Stage 0b smoke build.
        PlayerSettings.companyName = "RLWarehouse";
        PlayerSettings.productName = "WarehouseRobot";
        PlayerSettings.runInBackground = true;
        PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
        PlayerSettings.defaultScreenWidth = 640;
        PlayerSettings.defaultScreenHeight = 480;
        UnityEditor.OSXStandalone.UserBuildSettings.architecture = UnityEditor.Build.OSArchitecture.ARM64;

        Directory.CreateDirectory(Path.GetDirectoryName(BuildPath));
        BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { WarehouseBuilder.TrainingScenePath },
            locationPathName = BuildPath,
            target = BuildTarget.StandaloneOSX,
            options = BuildOptions.None,
        });
        var s = report.summary;
        Debug.Log($"[WarehousePlayerBuilder] result={s.result} errors={s.totalErrors} warnings={s.totalWarnings} " +
                  $"size={s.totalSize / (1024 * 1024)}MB time={s.totalTime}");
        return s.result == BuildResult.Succeeded;
    }

    public static void BuildTrainingPlayerBatch()
    {
        bool ok = false;
        try { ok = BuildTrainingPlayer(); }
        catch (System.Exception e) { Debug.LogException(e); }
        EditorApplication.Exit(ok ? 0 : 1);
    }
}
