using System.Collections.Generic;
using System.IO;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Stage 0b tool: generates the SmokeTest scene from code and builds a macOS player for it.
/// Menu: RL Warehouse > Smoke Test. Headless: -executeMethod SmokeTestBuilder.BuildPlayerBatch
/// </summary>
public static class SmokeTestBuilder
{
    const string SceneDir = "Assets/_Project/SmokeTest";
    const string ScenePath = SceneDir + "/SmokeTest.unity";

    static string RepoRoot => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
    static string BuildPath => Path.Combine(RepoRoot, "builds", "smoke", "SmokeTest.app");

    [MenuItem("RL Warehouse/Smoke Test/Create Scene")]
    public static void CreateScene()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        // One training area: floor + agent + target, all under one root object.
        var area = new GameObject("SmokeArea");

        var floor = GameObject.CreatePrimitive(PrimitiveType.Plane); // 10 x 10 m
        floor.name = "Floor";
        floor.transform.SetParent(area.transform, false);

        var target = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        target.name = "Target";
        target.tag = "Finish";                 // built-in tag, detected by the ray sensor
        target.transform.SetParent(area.transform, false);
        target.transform.localPosition = new Vector3(3f, 0.5f, 3f);

        var agentGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
        agentGo.name = "Agent";
        agentGo.transform.SetParent(area.transform, false);
        agentGo.transform.localPosition = new Vector3(0f, 0.5f, 0f);

        var agent = agentGo.AddComponent<SmokeAgent>(); // also adds BehaviorParameters
        agent.target = target.transform;
        agent.MaxStep = 500;

        var bp = agentGo.GetComponent<BehaviorParameters>();
        bp.BehaviorName = "Smoke";
        bp.BrainParameters.VectorObservationSize = 3;
        bp.BrainParameters.ActionSpec = ActionSpec.MakeContinuous(3);

        var dr = agentGo.AddComponent<DecisionRequester>();
        dr.DecisionPeriod = 5;
        dr.TakeActionsBetweenDecisions = true;

        var rays = agentGo.AddComponent<RayPerceptionSensorComponent3D>();
        rays.SensorName = "Rays";
        rays.DetectableTags = new List<string> { "Finish" };
        rays.RaysPerDirection = 10;
        rays.MaxRayDegrees = 360f * 10f / 21f;     // 171.43 deg -> 21 distinct directions
        rays.RayLength = 12f;
        rays.SphereCastRadius = 0.25f;
        rays.ObservationStacks = 2;

        // Spawner that copies the area N times (N = --num-areas when training).
        var spawnerGo = new GameObject("AreaSpawner");
        var spawner = spawnerGo.AddComponent<AreaGridSpawner>();
        spawner.baseArea = area;
        spawner.spacing = 30f;
        spawner.columns = 4;

        Directory.CreateDirectory(SceneDir);
        EditorSceneManager.SaveScene(scene, ScenePath);
        Debug.Log($"[SmokeTestBuilder] Saved {ScenePath}");
    }

    [MenuItem("RL Warehouse/Smoke Test/Build Player")]
    public static bool BuildPlayer()
    {
        CreateScene();

        PlayerSettings.companyName = "RLWarehouse";
        PlayerSettings.productName = "WarehouseRobot";
        PlayerSettings.runInBackground = true;
        PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
        PlayerSettings.defaultScreenWidth = 640;
        PlayerSettings.defaultScreenHeight = 480;
        UnityEditor.OSXStandalone.UserBuildSettings.architecture = UnityEditor.Build.OSArchitecture.ARM64;

        Directory.CreateDirectory(Path.GetDirectoryName(BuildPath));
        var options = new BuildPlayerOptions
        {
            scenes = new[] { ScenePath },
            locationPathName = BuildPath,
            target = BuildTarget.StandaloneOSX,
            options = BuildOptions.None,
        };
        BuildReport report = BuildPipeline.BuildPlayer(options);
        var s = report.summary;
        Debug.Log($"[SmokeTestBuilder] Build result={s.result} errors={s.totalErrors} warnings={s.totalWarnings} " +
                  $"size={s.totalSize / (1024 * 1024)}MB time={s.totalTime} path={BuildPath}");
        return s.result == BuildResult.Succeeded;
    }

    /// <summary>
    /// Opens the SmokeTest scene and presses Play, the same as clicking the Play button.
    /// Used to test the Editor connection: start mlagents-learn first, then launch Unity with
    /// -executeMethod SmokeTestBuilder.OpenSceneAndPlay
    /// </summary>
    [MenuItem("RL Warehouse/Smoke Test/Open Scene And Play")]
    public static void OpenSceneAndPlay()
    {
        EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        EditorApplication.isPlaying = true;
    }

    /// <summary>Entry point for headless builds (exits Unity with 0 on success, 1 on failure).</summary>
    public static void BuildPlayerBatch()
    {
        bool ok = false;
        try { ok = BuildPlayer(); }
        catch (System.Exception e) { Debug.LogException(e); }
        EditorApplication.Exit(ok ? 0 : 1);
    }
}
