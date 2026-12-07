using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Stage 4 sensor tests. They call ML-Agents' own RayPerceptionSensor.Perceive with the robot's real
/// sensor settings, so they measure exactly what the robot will observe:
///   1. Configuration and observation sizes (147 per frame, 294 stacked, + 8 vector = 302).
///   2. Ray directions: 21 distinct directions, evenly spaced over 360 degrees.
///   3. Known-geometry probes in the warehouse: correct tag and distance for a shelf, the walls, the
///      package; station trigger zones are NOT hit; the robot never detects itself.
///   4. Coverage: test objects of the planned sizes at 36 angles x 1-12 m around the robot.
///   5. Ray screenshots (rays drawn as coloured lines, since gizmos are not rendered by cameras).
/// Output: docs/evidence/stage4/. Batch: -executeMethod SensorTests.RunAllBatch (needs graphics for screenshots).
/// </summary>
public static class SensorTests
{
    static string RepoRoot => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
    static string EvidenceDir => Path.Combine(RepoRoot, "docs", "evidence", "stage4");

    static readonly StringBuilder Report = new StringBuilder();
    static int failures;

    static void Check(bool ok, string what)
    {
        Report.AppendLine($"{(ok ? "PASS" : "FAIL")}  {what}");
        if (!ok) failures++;
    }

    [MenuItem("RL Warehouse/Tests/Sensor Tests (Stage 4)")]
    public static bool RunAll()
    {
        Report.Clear();
        failures = 0;
        Directory.CreateDirectory(EvidenceDir);

        EditorSceneManager.OpenScene(WarehouseBuilder.TrainingScenePath, OpenSceneMode.Single);
        var area = Object.FindObjectsByType<WarehouseArea>()[0];
        var robot = area.GetComponentInChildren<WarehouseAgent>().gameObject;
        var rays = robot.GetComponent<RayPerceptionSensorComponent3D>();

        Configuration(robot, rays);
        RayDirections(rays);
        WarehouseProbes(area, robot, rays);
        RayScreenshots(area, robot, rays);   // scene is not saved, so moving the robot here is harmless
        Coverage();

        Report.AppendLine(failures == 0 ? "RESULT: ALL CHECKS PASSED" : $"RESULT: {failures} CHECK(S) FAILED");
        File.WriteAllText(Path.Combine(EvidenceDir, "sensor-test.txt"), Report.ToString());
        Debug.Log("[SensorTests]\n" + Report);
        return failures == 0;
    }

    public static void RunAllBatch()
    {
        bool ok = false;
        try { ok = RunAll(); }
        catch (System.Exception e) { Debug.LogException(e); }
        EditorApplication.Exit(ok ? 0 : 1);
    }

    // ---------------------------------------------------------------------------------------
    static void Configuration(GameObject robot, RayPerceptionSensorComponent3D rays)
    {
        Report.AppendLine("== 1. Configuration and observation sizes ==");
        var input = rays.GetRayPerceptionInput();
        var tags = rays.DetectableTags;
        Report.AppendLine($"INFO  sensor '{rays.SensorName}': rays/direction {rays.RaysPerDirection}, max degrees {rays.MaxRayDegrees:F2}, " +
                          $"length {rays.RayLength} m, sphere radius {rays.SphereCastRadius} m, height {rays.StartVerticalOffset}/{rays.EndVerticalOffset} m, " +
                          $"stacks {rays.ObservationStacks}, tags [{string.Join(", ", tags)}]");
        Check(tags.SequenceEqual(WarehouseBuilder.DetectableTags), "detectable tags = Wall, Shelf, Obstacle, PatrolRobot, Package (in this order)");
        Check(input.Angles.Count == 21, $"21 rays ({input.Angles.Count})");
        Check((rays.RayLayerMask.value & (1 << WarehouseBuilder.ZonesLayerIndex)) == 0, "ray layer mask excludes the Zones layer (trigger volumes)");
        Check((rays.RayLayerMask.value & 1) != 0, "ray layer mask includes the Default layer");

        int perFrame = input.OutputSize();
        ISensor sensor = rays.CreateSensors()[0];
        int stacked = sensor.GetObservationSpec().Shape[0];
        int vector = robot.GetComponent<BehaviorParameters>().BrainParameters.VectorObservationSize;
        Check(perFrame == (5 + 2) * 21, $"ray values per frame = (5 tags + 2) x 21 rays = {perFrame}");
        Check(stacked == 294, $"ray observation after stacking 2 frames = {stacked}");
        Check(vector == WarehouseAgent.ObservationSize && vector == 8, $"vector observations = {vector}");
        Report.AppendLine($"INFO  total network input = {stacked} + {vector} = {stacked + vector}");
        Check(stacked + vector == 302, "total observation size 302 (matches the Stage 0 plan)");
    }

    // ---------------------------------------------------------------------------------------
    static void RayDirections(RayPerceptionSensorComponent3D rays)
    {
        Report.AppendLine("== 2. Ray directions ==");
        // ML-Agents angle convention: 90 deg = forward, 90 - x = towards the right.
        var headings = rays.GetRayPerceptionInput().Angles.Select(a => Mathf.Repeat(90f - a, 360f)).OrderBy(h => h).ToList();
        Report.AppendLine($"INFO  headings (deg clockwise from forward): {string.Join(", ", headings.Select(h => h.ToString("F2", CultureInfo.InvariantCulture)))}");
        var gaps = new List<float>();
        for (int i = 0; i < headings.Count; i++)
            gaps.Add(Mathf.Repeat(headings[(i + 1) % headings.Count] - headings[i], 360f));
        float expected = 360f / 21f;
        Check(headings.Distinct().Count() == 21, "21 distinct ray directions (no duplicate ray at the back)");
        Check(gaps.All(g => Mathf.Abs(g - expected) < 0.01f), $"all 21 gaps = {expected:F2} deg (min {gaps.Min():F2}, max {gaps.Max():F2}), including the gap behind the robot");
    }

    // ---------------------------------------------------------------------------------------
    static RayPerceptionOutput.RayOutput[] Perceive(GameObject robot, RayPerceptionSensorComponent3D rays, Vector3 position, float yaw)
    {
        robot.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
        Physics.SyncTransforms();
        return RayPerceptionSensor.Perceive(rays.GetRayPerceptionInput(), false).RayOutputs;
    }

    static int IndexOfHeading(RayPerceptionSensorComponent3D rays, float headingClockwise)
    {
        var angles = rays.GetRayPerceptionInput().Angles;
        for (int i = 0; i < angles.Count; i++)
            if (Mathf.Abs(Mathf.DeltaAngle(Mathf.Repeat(90f - angles[i], 360f), headingClockwise)) < 0.01f) return i;
        return -1;
    }

    static string Describe(RayPerceptionOutput.RayOutput r, List<string> tags) =>
        !r.HasHit ? "no hit" : $"{(r.HitTaggedObject ? tags[r.HitTagIndex] : "untagged")} at {r.HitFraction * WarehouseBuilder.RayLength:F3} m ({r.HitGameObject.name})";

    static void CheckRay(string what, RayPerceptionOutput.RayOutput r, List<string> tags, string tag, float expectedDistance)
    {
        float d = r.HitFraction * WarehouseBuilder.RayLength;
        Check(r.HasHit && r.HitTaggedObject && tags[r.HitTagIndex] == tag && Mathf.Abs(d - expectedDistance) < 0.02f,
              $"{what}: {Describe(r, tags)}; expected {tag} at {expectedDistance:F3} m");
    }

    static void WarehouseProbes(WarehouseArea area, GameObject robot, RayPerceptionSensorComponent3D rays)
    {
        Report.AppendLine("== 3. Known-geometry probes in the warehouse (distances = travel of the 0.25 m sphere centre) ==");
        var tags = rays.DetectableTags;
        int forward = IndexOfHeading(rays, 0f);
        float back = 180f - 360f / 42f;   // the two rays nearest to straight back are 8.57 deg either side of it
        int backLeft = IndexOfHeading(rays, 180f + 360f / 42f), backRight = IndexOfHeading(rays, back);
        float r = WarehouseBuilder.SphereCastRadius;

        // a) Start pose facing north: middle rack face at z = -3.5, robot at z = -7.
        var o = Perceive(robot, rays, area.StartZoneWorldCenter, 0f);
        CheckRay("start pose, forward ray", o[forward], tags, "Shelf", 3.5f - r);
        // Rays 8.57 deg off straight back reach the south wall plane (2 m behind) after (2 - r) / cos(8.57).
        float backDist = (2f - r) / Mathf.Cos(360f / 42f * Mathf.Deg2Rad);
        CheckRay("start pose, back-right ray (171.43 deg)", o[backRight], tags, "Wall", backDist);
        CheckRay("start pose, back-left ray (188.57 deg)", o[backLeft], tags, "Wall", backDist);
        CheckNoSelfHits("start pose", o, robot);
        Report.AppendLine("INFO  start pose, all rays: " + string.Join(" | ", o.Select(x => Describe(x, tags))));

        // b) In front of station B facing north: its trigger box spans z 6.55-8.45; the wall face is z = 9.
        o = Perceive(robot, rays, area.transform.TransformPoint(new Vector3(0f, 0f, 5f)), 0f);
        CheckRay("in front of station B, forward ray passes through the trigger zone", o[forward], tags, "Wall", 9f - 5f - r);
        CheckNoSelfHits("station B", o, robot);

        // c) Facing the package at slot 0 (x = -7.5, z = 4.2, 0.45 m box): near face at z = 4.425.
        Vector3 pkg = area.package.position;
        o = Perceive(robot, rays, new Vector3(pkg.x, 0f, 6f), 180f);
        CheckRay("facing the package from 1.8 m, forward ray", o[forward], tags, "Package", 6f - (pkg.z + 0.225f) - r);
        CheckNoSelfHits("package", o, robot);

        // d) Aisle crossing (x = -3.75, z = 0): four racks around, nothing else close.
        o = Perceive(robot, rays, area.transform.TransformPoint(new Vector3(-3.75f, 0f, 0f)), 0f);
        int shelfHits = o.Count(x => x.HasHit && x.HitTaggedObject && tags[x.HitTagIndex] == "Shelf");
        Check(shelfHits >= 8, $"aisle crossing: {shelfHits} of 21 rays see shelves (racks on all four diagonals)");
        CheckNoSelfHits("aisle crossing", o, robot);
    }

    static void CheckNoSelfHits(string where, RayPerceptionOutput.RayOutput[] o, GameObject robot)
    {
        int self = o.Count(x => x.HasHit && x.HitGameObject != null && x.HitGameObject.transform.IsChildOf(robot.transform));
        Check(self == 0, $"{where}: no ray hits the robot's own body ({self})");
    }

    // ---------------------------------------------------------------------------------------
    // Coverage: is an object of a given width seen by at least one ray, at every angle, up to which distance?
    struct Proxy { public string name, tag; public Vector3 size; }

    static void Coverage()
    {
        Report.AppendLine("== 4. Coverage: test objects of planned sizes at 36 angles (every 10 deg) x 1.0-12.0 m (0.5 m steps) ==");
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var robot = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(WarehouseBuilder.RobotPrefabPath));
        var rays = robot.GetComponent<RayPerceptionSensorComponent3D>();
        var tags = rays.DetectableTags;

        var proxies = new[]
        {
            new Proxy { name = "patrol robot (Stage 9), 0.8 x 0.8 x 0.6 m", tag = "PatrolRobot", size = new Vector3(0.8f, 0.6f, 0.8f) },
            new Proxy { name = "pallet with goods (Stage 8), 1.2 x 1.2 x 1.0 m", tag = "Obstacle", size = new Vector3(1.2f, 1.0f, 1.2f) },
            new Proxy { name = "package, 0.45 m cube", tag = "Package", size = Vector3.one * 0.45f },
        };
        var csv = new StringBuilder("object,distance_m,angles_detected,angles_total\n");
        foreach (var p in proxies)
        {
            var obj = GameObject.CreatePrimitive(PrimitiveType.Cube);
            obj.tag = p.tag;
            obj.transform.localScale = p.size;
            float guaranteed = 0f;
            bool stillFull = true;
            var line = new StringBuilder();
            for (float d = 1f; d <= 12.001f; d += 0.5f)
            {
                int seen = 0;
                for (int a = 0; a < 360; a += 10)
                {
                    Vector3 dir = Quaternion.Euler(0f, a, 0f) * Vector3.forward;
                    obj.transform.position = dir * d + Vector3.up * (p.size.y / 2f);
                    obj.transform.rotation = Quaternion.LookRotation(-dir);   // a face looks at the robot -> visible width = size.x
                    var o = Perceive(robot, rays, Vector3.zero, 0f);
                    if (o.Any(x => x.HasHit && x.HitTaggedObject && tags[x.HitTagIndex] == p.tag)) seen++;
                }
                csv.AppendLine($"{p.tag},{d.ToString("F1", CultureInfo.InvariantCulture)},{seen},36");
                line.Append($"{d:F1}m:{seen * 100 / 36}% ");
                if (stillFull && seen == 36) guaranteed = d; else stillFull = false;
            }
            Object.DestroyImmediate(obj);
            // Geometric expectation: neighbouring rays are 17.14 deg apart, so a gap of 2 d sin(8.57 deg) = 0.298 d
            // between ray centre-lines; the 0.25 m sphere adds 0.5 m of width -> detected for sure while w + 0.5 >= 0.298 d.
            float predicted = (p.size.x + 2f * WarehouseBuilder.SphereCastRadius) / (2f * Mathf.Sin(360f / 42f * Mathf.Deg2Rad));
            Report.AppendLine($"INFO  {p.name}: detected at all 36 angles up to {guaranteed:F1} m (geometric prediction {predicted:F1} m)");
            Report.AppendLine($"      {line}");
            if (p.tag != "Package")
                Check(guaranteed >= 4f, $"{p.tag}: 100% detection at every angle within 4 m (achieved up to {guaranteed:F1} m)");
            else
                Check(guaranteed >= 3f, $"{p.tag}: 100% detection at every angle within 3 m (achieved up to {guaranteed:F1} m)");
        }
        File.WriteAllText(Path.Combine(EvidenceDir, "ray-coverage.csv"), csv.ToString());
    }

    // ---------------------------------------------------------------------------------------
    static readonly Dictionary<string, Color> TagColors = new Dictionary<string, Color>
    {
        { "Wall", new Color(1f, 0.25f, 0.25f) }, { "Shelf", new Color(1f, 0.6f, 0f) }, { "Obstacle", Color.magenta },
        { "PatrolRobot", Color.cyan }, { "Package", new Color(0.1f, 1f, 0.3f) },
    };

    static void RayScreenshots(WarehouseArea area, GameObject robot, RayPerceptionSensorComponent3D rays)
    {
        Report.AppendLine("== 5. Ray screenshots ==");
        Vector3 pkg = area.package.position;
        DrawAndRender(robot, rays, area.StartZoneWorldCenter, 0f, "stage4-rays-start.png",
                      area.StartZoneWorldCenter + new Vector3(0f, 14f, -4f), area.StartZoneWorldCenter + new Vector3(0f, 0f, 2f));
        DrawAndRender(robot, rays, area.transform.TransformPoint(new Vector3(-3.75f, 0f, 0f)), 30f, "stage4-rays-aisle-crossing.png",
                      area.transform.TransformPoint(new Vector3(-3.75f, 16f, -6f)), area.transform.TransformPoint(new Vector3(-3.75f, 0f, 0f)));
        DrawAndRender(robot, rays, new Vector3(pkg.x + 0.4f, 0f, 6f), 190f, "stage4-rays-package.png",
                      new Vector3(pkg.x + 3f, 6f, 8.3f), new Vector3(pkg.x, 0f, 4.8f));
        Report.AppendLine("INFO  colours: red = Wall, orange = Shelf, green = Package, white = no hit within 12 m");
    }

    static void DrawAndRender(GameObject robot, RayPerceptionSensorComponent3D rays, Vector3 pos, float yaw, string file, Vector3 camPos, Vector3 lookAt)
    {
        var tags = rays.DetectableTags;
        var outputs = Perceive(robot, rays, pos, yaw);
        var root = new GameObject("RayLines");
        var mat = new Material(Shader.Find("Sprites/Default"));
        foreach (var r in outputs)
        {
            Vector3 a = r.StartPositionWorld, b = r.EndPositionWorld;
            Vector3 end = r.HasHit ? a + (b - a) * r.HitFraction : b;
            Color c = r.HasHit && r.HitTaggedObject ? TagColors[tags[r.HitTagIndex]] : new Color(1f, 1f, 1f, 0.8f);
            var lr = new GameObject("Ray").AddComponent<LineRenderer>();
            lr.transform.SetParent(root.transform);
            lr.sharedMaterial = mat;
            lr.positionCount = 2;
            lr.SetPositions(new[] { a, end });
            lr.startWidth = lr.endWidth = 0.06f;
            lr.startColor = lr.endColor = c;
            if (r.HasHit)
            {
                var dot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Object.DestroyImmediate(dot.GetComponent<Collider>());
                dot.transform.SetParent(root.transform);
                dot.transform.position = end;
                dot.transform.localScale = Vector3.one * 0.2f;
                var dm = new Material(Shader.Find("Unlit/Color")) { color = c };
                dot.GetComponent<Renderer>().sharedMaterial = dm;
            }
        }
        WarehouseValidator.Render(file, camPos, lookAt, 55f);
        string from = Path.Combine(RepoRoot, "docs", "evidence", "stage1", file), to = Path.Combine(EvidenceDir, file);
        if (File.Exists(to)) File.Delete(to);
        File.Move(from, to);
        Object.DestroyImmediate(root);
        Report.AppendLine($"INFO  wrote {file}");
    }
}
