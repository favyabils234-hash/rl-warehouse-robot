using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Unity.MLAgents;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Automatic checks of the Training scene (edit mode, a few seconds). Each group matches a rubric point:
///   1. the scene: 8 rooms (parallel environments), each robot set up with ML-Agents (actions, sensors),
///   2. every package slot and station is reachable for every possible choice of pallet spots,
///   3. the randomisation really varies the package slot, station, pallets and start position.
/// Also renders two screenshots. Output: docs/evidence/checks.txt (+ .png files).
/// Menu: RL Warehouse > Run Project Checks.  Headless: -executeMethod ProjectChecks.RunBatch
/// </summary>
public static class ProjectChecks
{
    const float RobotRadius = 0.5f;   // the 0.7 m robot needs about 0.5 m around its centre to turn
    const float Cell = 0.25f;         // grid size for the reachability search
    static readonly StringBuilder Report = new StringBuilder();
    static int failures;
    static string EvidenceDir => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", "docs", "evidence"));

    static void Check(bool ok, string what)
    {
        Report.AppendLine($"{(ok ? "PASS" : "FAIL")}  {what}");
        if (!ok) failures++;
    }

    [MenuItem("RL Warehouse/Run Project Checks")]
    public static bool Run()
    {
        Report.Clear();
        failures = 0;
        EditorSceneManager.OpenScene(WarehouseBuilder.TrainingScenePath, OpenSceneMode.Single);
        var areas = Object.FindObjectsByType<WarehouseArea>().OrderBy(a => a.name).ToArray();

        // ---- 1. Scene and ML-Agents setup ----
        Report.AppendLine("== 1. Scene and agents ==");
        Check(areas.Length == WarehouseBuilder.AreaCopies, $"{areas.Length} warehouse rooms in the scene (parallel environments)");
        var agents = areas.Select(a => a.GetComponentInChildren<WarehouseAgent>()).ToArray();
        Check(agents.All(ag => ag != null) && agents.Select((ag, i) => ag.area == areas[i]).All(x => x),
              "every room has its own robot, linked to its own room");
        foreach (var ag in agents.Take(1))
        {
            var bp = ag.GetComponent<BehaviorParameters>();
            var spec = bp.BrainParameters.ActionSpec;
            Check(bp.BehaviorName == WarehouseBuilder.BehaviorName, $"behavior name '{bp.BehaviorName}' (same in every room -> one shared policy)");
            Check(spec.NumContinuousActions == 3 && spec.NumDiscreteActions == 0, "3 continuous actions (forward, sideways, turn), 0 discrete");
            Check(bp.BrainParameters.VectorObservationSize == 5, "5 vector observations (carrying, goal x/z, speed x/z)");
            var rays = ag.GetComponent<RayPerceptionSensorComponent3D>();
            Check(rays != null && rays.RaysPerDirection == 10 && rays.DetectableTags.Count == 4,
                  "ray sensor: 21 rays, tags " + string.Join("/", rays.DetectableTags));
            Check(ag.GetComponent<DecisionRequester>() != null && ag.MaxStep == 2000, "decision requester present; MaxStep 2000 (40 s)");
            Check(ag.GetComponent<Rigidbody>() != null && ag.GetComponents<Collider>().Length == 1, "robot has a Rigidbody and one collider");
        }
        float minGap = float.MaxValue;
        foreach (var a in areas) foreach (var b in areas) if (a != b) minGap = Mathf.Min(minGap, Vector3.Distance(a.transform.position, b.transform.position));
        Check(minGap >= 40f, $"rooms are {minGap:F0} m apart (> room size + ray length, so they cannot see each other)");

        // ---- 2. Reachability with every choice of 4 pallet spots out of 8 ----
        Report.AppendLine("== 2. Reachability (robot radius 0.5 m, every pallet combination) ==");
        var area = areas[0];
        var combos = Combinations(area.palletSpots.Length, area.pallets.Length).ToList();
        int bad = 0;
        foreach (var combo in combos)
        {
            for (int i = 0; i < area.pallets.Length; i++)
                area.pallets[i].SetPositionAndRotation(area.palletSpots[combo[i]].position, area.palletSpots[combo[i]].rotation);
            Physics.SyncTransforms();
            var reached = Reachable(area, out Vector3 origin, out int nx, out int nz);
            bool ok = area.packageSlots.All(s => Near(reached, s.position, 0.8f, origin, nx, nz))
                   && area.stations.All(s => Near(reached, s.position, 0.3f, origin, nx, nz));
            if (!ok && bad++ < 3) Report.AppendLine($"INFO  blocked with pallet spots {string.Join(",", combo)}");
        }
        Check(bad == 0, $"all 12 package slots and 3 stations reachable from the start in all {combos.Count} pallet combinations ({bad} bad)");

        // ---- 3. Randomisation ----
        Report.AppendLine("== 3. Randomisation (1000 resets) ==");
        Random.InitState(1);
        var slotHits = new int[area.packageSlots.Length];
        var stationHits = new int[area.stations.Length];
        var spotHits = new int[area.palletSpots.Length];
        int startOutside = 0;
        for (int k = 0; k < 1000; k++)
        {
            area.ResetArea(true, area.pallets.Length);
            int slot = System.Array.FindIndex(area.packageSlots, s => Vector3.Distance(s.position + Vector3.up * 0.225f, area.package.position) < 0.01f);
            if (slot >= 0) slotHits[slot]++;
            stationHits[area.targetStation]++;
            foreach (var p in area.pallets)
                spotHits[System.Array.FindIndex(area.palletSpots, s => Vector3.Distance(s.position, p.position) < 0.01f)]++;
            Vector3 d = area.RandomStartPosition() - area.startZoneCenter;
            if (Mathf.Abs(d.x) > area.startZoneSize.x / 2f || Mathf.Abs(d.z) > area.startZoneSize.y / 2f) startOutside++;
        }
        Report.AppendLine($"INFO  package slot counts {string.Join(" ", slotHits)}; station counts {string.Join(" ", stationHits)}; pallet spot counts {string.Join(" ", spotHits)}");
        Check(slotHits.All(c => c > 40), "all 12 package slots are used");
        Check(stationHits.All(c => c > 250), "all 3 stations are assigned (about 1/3 each)");
        Check(spotHits.All(c => c > 350), "all 8 pallet spots are used (4 of 8 each time, about 500 each)");
        Check(startOutside == 0, "random start positions stay inside the start zone");
        area.ResetArea(false, 0);
        Check(area.pallets.All(p => !p.gameObject.activeSelf) && !area.racks.activeSelf, "ResetArea(false, 0) hides the racks and all pallets (first curriculum lesson: open room)");
        area.ResetArea(true, 2);
        Check(area.racks.activeSelf && area.pallets.Count(p => p.gameObject.activeSelf) == 2, "ResetArea(true, 2) shows the racks and exactly 2 pallets");

        // ---- Screenshots ----
        Random.InitState(7);
        foreach (var a in areas) a.ResetArea(true, a.pallets.Length);
        Directory.CreateDirectory(EvidenceDir);
        Render("warehouse-room.png", area.transform.position + new Vector3(0f, 16f, -19f), area.transform.position + new Vector3(0f, 0f, -1f));
        Render("warehouse-8-rooms.png", new Vector3(75f, 110f, -60f), new Vector3(75f, 0f, 25f));

        Report.AppendLine(failures == 0 ? "RESULT: ALL CHECKS PASSED" : $"RESULT: {failures} CHECK(S) FAILED");
        File.WriteAllText(Path.Combine(EvidenceDir, "checks.txt"), Report.ToString());
        Debug.Log("[ProjectChecks]\n" + Report);
        return failures == 0;
    }

    public static void RunBatch()
    {
        bool ok = false;
        try { ok = Run(); } catch (System.Exception e) { Debug.LogException(e); }
        EditorApplication.Exit(ok ? 0 : 1);
    }

    // Breadth-first search over a 0.25 m grid: which robot-centre positions can be reached from the start zone?
    // A cell is free when a robot-sized capsule there touches no solid collider (package and robot ignored).
    static bool[,] Reachable(WarehouseArea area, out Vector3 origin, out int nx, out int nz)
    {
        nx = 96; nz = 72;   // 24 m x 18 m room
        origin = area.transform.position - new Vector3(12f, 0f, 9f);
        var free = new bool[nx, nz];
        for (int i = 0; i < nx; i++)
            for (int j = 0; j < nz; j++)
            {
                Vector3 p = origin + new Vector3((i + 0.5f) * Cell, 0f, (j + 0.5f) * Cell);
                free[i, j] = Physics.OverlapCapsule(p + Vector3.up * 0.55f, p + Vector3.up * 1.1f, RobotRadius, ~0, QueryTriggerInteraction.Ignore)
                                    .All(h => h.CompareTag("Package") || h.CompareTag(WarehouseBuilder.RobotTag));
            }
        var reached = new bool[nx, nz];
        Vector3 s0 = area.transform.TransformPoint(area.startZoneCenter) - origin;
        var queue = new Queue<Vector2Int>();
        var start = new Vector2Int((int)(s0.x / Cell), (int)(s0.z / Cell));
        if (free[start.x, start.y]) { reached[start.x, start.y] = true; queue.Enqueue(start); }
        Vector2Int[] steps = { Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right };
        while (queue.Count > 0)
        {
            var c = queue.Dequeue();
            foreach (var st in steps)
            {
                var n = c + st;
                if (n.x < 0 || n.y < 0 || n.x >= nx || n.y >= nz || !free[n.x, n.y] || reached[n.x, n.y]) continue;
                reached[n.x, n.y] = true;
                queue.Enqueue(n);
            }
        }
        return reached;
    }

    static bool Near(bool[,] reached, Vector3 world, float r, Vector3 origin, int nx, int nz)
    {
        for (int i = 0; i < nx; i++)
            for (int j = 0; j < nz; j++)
                if (reached[i, j])
                {
                    Vector3 p = origin + new Vector3((i + 0.5f) * Cell, 0f, (j + 0.5f) * Cell);
                    if ((p.x - world.x) * (p.x - world.x) + (p.z - world.z) * (p.z - world.z) <= r * r) return true;
                }
        return false;
    }

    static IEnumerable<int[]> Combinations(int n, int k)
    {
        var c = Enumerable.Range(0, k).ToArray();
        while (true)
        {
            yield return (int[])c.Clone();
            int i = k - 1;
            while (i >= 0 && c[i] == n - k + i) i--;
            if (i < 0) yield break;
            c[i]++;
            for (int j = i + 1; j < k; j++) c[j] = c[j - 1] + 1;
        }
    }

    static void Render(string file, Vector3 position, Vector3 lookAt)
    {
        var go = new GameObject("ScreenshotCamera");
        var cam = go.AddComponent<Camera>();
        cam.transform.position = position;
        cam.transform.LookAt(lookAt);
        cam.fieldOfView = 55f;
        var rt = new RenderTexture(1600, 900, 24) { antiAliasing = 4 };
        cam.targetTexture = rt;
        cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(1600, 900, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0);
        File.WriteAllBytes(Path.Combine(EvidenceDir, file), tex.EncodeToPNG());
        RenderTexture.active = null;
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(tex);
        Object.DestroyImmediate(go);
    }
}
