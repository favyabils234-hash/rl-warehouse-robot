using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Debug = UnityEngine.Debug;

/// <summary>
/// Stage 8 tests: rack layouts and random pallets (edit mode, no training).
///
/// The sampler in <see cref="WarehouseLayouts"/> checks reachability on its own 2D rectangle model.
/// This test checks the result independently with the REAL colliders in the scene: it applies each task
/// to the area, then flood-fills a 0.25 m grid of robot-sized capsules (Physics.OverlapCapsule, the same
/// method as the Stage 1 validator) from the robot start to the package and on to the assigned station.
///
/// Writes docs/evidence/stage8/layout-test.txt, reachability maps and screenshots.
/// Run: Unity -batchmode -projectPath unity/WarehouseRobot -executeMethod Stage8LayoutTests.RunBatch -logFile -
/// </summary>
public static class Stage8LayoutTests
{
    const float RobotRadius = 0.5f;   // same as WarehouseValidator / WarehouseLayouts.RobotClearance
    const float GridCell = 0.25f;
    const float PickupReach = 0.8f;   // robot centre within this of the slot counts as reaching the package

    static string RepoRoot => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
    static string EvidenceDir => Path.Combine(RepoRoot, "docs", "evidence", "stage8");

    static readonly StringBuilder Report = new StringBuilder();
    static int failures;

    static void Check(bool ok, string what)
    {
        Report.AppendLine($"{(ok ? "PASS" : "FAIL")}  {what}");
        if (!ok) failures++;
    }

    [MenuItem("RL Warehouse/Tests/Stage 8 Layout + Obstacle Tests")]
    public static bool Run()
    {
        Report.Clear();
        failures = 0;
        Directory.CreateDirectory(EvidenceDir);
        EditorSceneManager.OpenScene(WarehouseBuilder.TrainingScenePath, OpenSceneMode.Single);
        var area = Object.FindObjectsByType<WarehouseArea>().First();
        Report.AppendLine($"Stage 8 layout and obstacle test, area '{area.name}', interior {area.interiorSize.x} x {area.interiorSize.y} m");

        // Layout 0 must be exactly the Stage 1-7 room (so earlier models and tests see the same world).
        var builtSlots = area.packageSlots.Select(s => s.localPosition).ToArray();
        var builtRacks = area.racks.Select(r => r.transform.localPosition).ToArray();
        Check(Enumerable.Range(0, builtSlots.Length).All(s => (builtSlots[s] - WarehouseLayouts.SlotLocal(0, s)).sqrMagnitude < 1e-6f),
              "layout 0 package slots = the slots built in Stage 1 (12 of 12)");
        Check(Enumerable.Range(0, builtRacks.Length).All(i => Mathf.Abs(builtRacks[i].x - WarehouseLayouts.RackCentres[0][i].x) < 1e-4f
                                                            && Mathf.Abs(builtRacks[i].z - WarehouseLayouts.RackCentres[0][i].y) < 1e-4f),
              "layout 0 rack positions = the racks built in Stage 1 (6 of 6)");
        Check(area.obstaclePool != null && area.obstaclePool.Length == WarehouseLayouts.MaxObstacles
              && area.obstaclePool.All(p => p != null && p.CompareTag("Obstacle") && p.GetComponent<BoxCollider>() != null),
              $"area has {WarehouseLayouts.MaxObstacles} pooled pallets, each tagged Obstacle with one box collider");

        LayoutTests(area);
        SamplingTests(area);
        Screenshots(area);

        // Leave the scene as built (level 0 look) and do not save it.
        area.ApplyTask(new WarehouseArea.EpisodeTask { level = 0, packageSlot = 0, station = -1, obstacles = null });
        Report.AppendLine(failures == 0 ? "RESULT: ALL CHECKS PASSED" : $"RESULT: {failures} CHECK(S) FAILED");
        File.WriteAllText(Path.Combine(EvidenceDir, "layout-test.txt"), Report.ToString());
        Debug.Log("[Stage8LayoutTests]\n" + Report);
        return failures == 0;
    }

    public static void RunBatch()
    {
        bool ok = false;
        try { ok = Run(); }
        catch (System.Exception e) { Debug.LogException(e); }
        EditorApplication.Exit(ok ? 0 : 1);
    }

    // ------------------------------------------------------------------ 1. each layout, empty

    static void LayoutTests(WarehouseArea area)
    {
        Report.AppendLine();
        Report.AppendLine("== 1. Rack layouts without pallets (physics capsule grid, robot radius 0.5 m) ==");
        for (int L = 0; L < WarehouseLayouts.LayoutCount; L++)
        {
            area.ApplyTask(new WarehouseArea.EpisodeTask { level = 2, layout = L, packageSlot = 0, station = 0, obstacles = null,
                                                           startLocal = area.startZoneCenter });
            Physics.SyncTransforms();
            string tag = $"layout {L} ({WarehouseLayouts.Names[L]}{(L == WarehouseLayouts.HeldBackLayout ? ", held back" : "")})";

            var rackBounds = area.racks.SelectMany(r => r.GetComponentsInChildren<Collider>()).Where(c => !c.isTrigger)
                                 .Select(c => c.bounds).ToList();
            Bounds room = new Bounds(area.transform.position + Vector3.up, new Vector3(area.interiorSize.x, 10f, area.interiorSize.y));
            Check(rackBounds.All(b => room.Contains(b.min + Vector3.up * 0.01f) && room.Contains(b.max - Vector3.up * 0.01f)),
                  $"{tag}: all rack colliders inside the room");

            bool[,] free = FreeGrid(area, out Vector3 origin, out int nx, out int nz);
            bool[,] reached = Flood(free, ToCell(area.StartZoneWorldCenter, origin), nx, nz);
            int freeN = 0, reachedN = 0;
            for (int i = 0; i < nx; i++) for (int j = 0; j < nz; j++) { if (free[i, j]) freeN++; if (reached[i, j]) reachedN++; }
            int slotsOk = area.packageSlots.Count(s => ReachedNear(reached, s.position, PickupReach, origin, nx, nz));
            int stationsOk = area.deliveryStations.Count(s => { var c = ToCell(s.position, origin); return InGrid(c, nx, nz) && reached[c.x, c.y]; });
            Check(reachedN == freeN, $"{tag}: every free cell reachable from the start ({reachedN}/{freeN}, no enclosed pockets)");
            Check(slotsOk == area.packageSlots.Length, $"{tag}: package slots reachable {slotsOk}/{area.packageSlots.Length}");
            Check(stationsOk == area.deliveryStations.Length, $"{tag}: stations reachable {stationsOk}/{area.deliveryStations.Length}");
            Check(WarehouseLayouts.TaskReachable(L, null, area.startZoneCenter, WarehouseLayouts.SlotLocal(L, 0),
                                                  area.deliveryStations[0].localPosition, area.interiorSize),
                  $"{tag}: the sampler's own grid model agrees (slot 0, station A reachable)");
            // Package slots must not be inside or touching a rack.
            Check(area.packageSlots.All(s => rackBounds.All(b => b.SqrDistance(s.position + Vector3.up * 0.3f) > 0.4f * 0.4f)),
                  $"{tag}: every package slot is >= 0.4 m from rack colliders");
            File.WriteAllText(Path.Combine(EvidenceDir, $"reachability-layout{L}.txt"), MapText(area, free, reached, origin, nx, nz, tag));
        }
    }

    // ------------------------------------------------------------------ 2. sampled tasks with pallets

    static void SamplingTests(WarehouseArea area)
    {
        Report.AppendLine();
        Report.AppendLine("== 2. Sampled tasks with pallets ==");

        // Fast statistics over many draws (sampler only).
        var groups = new (string name, int level, int layoutOverride, int n)[]
        {
            ("level 2 (standard racks + pallets)", 2, -1, 3000),
            ("level 3 (random training layout + pallets)", 3, -1, 3000),
            ("held-back layout 3 + pallets (evaluation)", 2, WarehouseLayouts.HeldBackLayout, 1000),
        };
        Random.InitState(8080);
        var levelLow = Enumerable.Range(0, 400).Select(i => area.SampleTask(i % 2)).ToArray();
        Check(levelLow.All(t => t.layout == 0 && (t.obstacles == null || t.obstacles.Length == 0)),
              "levels 0-1 (400 draws): standard layout, never pallets");

        foreach (var g in groups)
        {
            var hist = new int[WarehouseLayouts.MaxObstacles + 1];
            var layoutHist = new int[WarehouseLayouts.LayoutCount];
            int badRule = 0, badModel = 0, maxAttempts = 0, fallbacks = 0;
            long attemptsTotal = 0;
            var sw = Stopwatch.StartNew();
            var tasks = new WarehouseArea.EpisodeTask[g.n];
            for (int k = 0; k < g.n; k++)
            {
                var t = area.SampleTask(g.level, g.layoutOverride);
                tasks[k] = t;
                attemptsTotal += area.LastObstacleAttempts;
                maxAttempts = Mathf.Max(maxAttempts, area.LastObstacleAttempts);
                if (area.LastObstacleAttempts > 30) fallbacks++;
            }
            sw.Stop();
            var stations = area.deliveryStations.Select(s => s.localPosition).ToArray();
            foreach (var t in tasks)
            {
                hist[t.obstacles.Length]++;
                layoutHist[t.layout]++;
                for (int i = 0; i < t.obstacles.Length; i++)
                {
                    var others = t.obstacles.Where((_, j) => j != i).ToList();
                    if (!WarehouseLayouts.PlacementAllowed(t.layout, t.obstacles[i], others, t.packageSlot, stations,
                                                           area.startZoneCenter, area.startZoneSize)) badRule++;
                }
                if (!WarehouseLayouts.TaskReachable(t.layout, t.obstacles, t.startLocal, WarehouseLayouts.SlotLocal(t.layout, t.packageSlot),
                                                    area.deliveryStations[t.station].localPosition, area.interiorSize)) badModel++;
            }
            double mean = tasks.Average(t => t.obstacles.Length);
            Report.AppendLine($"INFO  {g.name}: {g.n} tasks, pallet counts 0..6 = {string.Join(" ", hist)}, mean {mean:F2} (requested mean 3.00)");
            Report.AppendLine($"INFO  {g.name}: layouts 0..3 = {string.Join(" ", layoutHist)}; sampler attempts mean {(double)attemptsTotal / g.n:F2}, " +
                              $"max {maxAttempts}; fell back to fewer pallets in {fallbacks}; {1000.0 * sw.Elapsed.TotalMilliseconds / g.n:F0} us per task");
            Check(hist.All(c => c > 0), $"{g.name}: every pallet count 0-6 occurs");
            Check(mean > 2.7, $"{g.name}: mean pallet count {mean:F2} close to the requested 3.0 (> 2.7)");
            Check(badRule == 0, $"{g.name}: every pallet obeys the placement rules ({badRule} bad)");
            Check(badModel == 0, $"{g.name}: every task solvable in the sampler's grid model ({badModel} bad)");
            if (g.layoutOverride >= 0)
                Check(layoutHist[g.layoutOverride] == g.n, $"{g.name}: all tasks use layout {g.layoutOverride}");
            else if (g.level >= 3)
                Check(layoutHist[WarehouseLayouts.HeldBackLayout] == 0 && layoutHist.Take(3).All(c => c > g.n / 3 * 0.85f),
                      $"{g.name}: training layouts 0-2 used about equally, held-back layout 3 never");
            else
                Check(layoutHist[0] == g.n, $"{g.name}: always the standard layout");
            Check(1000.0 * sw.Elapsed.TotalMilliseconds / g.n < 20000, $"{g.name}: sampling < 20 ms per reset");

            PhysicsCheck(area, g.name, tasks.Take(g.n == 1000 ? 150 : 200).ToArray());
        }

        // Reproducibility with the ML-Agents seed.
        Random.InitState(321);
        var a = Enumerable.Range(0, 30).Select(_ => area.SampleTask(3)).ToArray();
        Random.InitState(321);
        var b = Enumerable.Range(0, 30).Select(_ => area.SampleTask(3)).ToArray();
        Random.InitState(322);
        var c = Enumerable.Range(0, 30).Select(_ => area.SampleTask(3)).ToArray();
        Check(a.SequenceEqual(b), "the same seed reproduces the same 30 level-3 tasks, pallets included");
        Check(!a.SequenceEqual(c), "a different seed gives different tasks");
    }

    /// <summary>Applies tasks to the scene and checks them with real colliders.</summary>
    static void PhysicsCheck(WarehouseArea area, string name, WarehouseArea.EpisodeTask[] tasks)
    {
        int unreachPkg = 0, unreachStation = 0, overlap = 0, inZone = 0, notBlocking = 0, wrongActive = 0, pallets = 0;
        Bounds start = new Bounds(area.StartZoneWorldCenter, new Vector3(area.startZoneSize.x, 4f, area.startZoneSize.y));
        foreach (var t in tasks)
        {
            area.ApplyTask(t);
            Physics.SyncTransforms();
            int n = t.obstacles.Length;
            if (area.obstaclePool.Count(p => p.gameObject.activeInHierarchy) != n) wrongActive++;
            for (int i = 0; i < n; i++)
            {
                pallets++;
                var box = area.obstaclePool[i].GetComponent<BoxCollider>();
                Vector3 centre = box.transform.TransformPoint(box.center) + Vector3.up * 0.05f;
                Vector3 half = Vector3.Scale(box.size, box.transform.lossyScale) / 2f - Vector3.up * 0.05f;
                var hits = Physics.OverlapBox(centre, half, box.transform.rotation, ~0, QueryTriggerInteraction.Ignore);
                if (hits.Any(h => h != box && !h.CompareTag(WarehouseBuilder.RobotTag) && !h.CompareTag("Package"))) overlap++;
                var zoneHits = Physics.OverlapBox(centre, half, box.transform.rotation, ~0, QueryTriggerInteraction.Collide)
                                      .Where(h => h.isTrigger && h.GetComponentInParent<TaskZone>() != null
                                                  && h.GetComponentInParent<TaskZone>().kind != TaskZone.Kind.Pickup);
                if (zoneHits.Any() || start.Intersects(box.bounds)) inZone++;
                Vector3 p = box.transform.position;
                if (!Physics.OverlapCapsule(p + Vector3.up * 0.55f, p + Vector3.up * 1.1f, RobotRadius, ~0, QueryTriggerInteraction.Ignore)
                        .Contains(box)) notBlocking++;
            }
            bool[,] free = FreeGrid(area, out Vector3 origin, out int nx, out int nz);
            bool[,] reached = Flood(free, ToCell(area.transform.TransformPoint(t.startLocal), origin), nx, nz);
            if (!ReachedNear(reached, area.packageSlots[t.packageSlot].position, PickupReach, origin, nx, nz)) unreachPkg++;
            var sc = ToCell(area.deliveryStations[t.station].position, origin);
            if (!InGrid(sc, nx, nz) || !reached[sc.x, sc.y]) unreachStation++;
        }
        Report.AppendLine($"INFO  {name}: physics check of {tasks.Length} applied tasks with {pallets} pallets");
        Check(wrongActive == 0, $"{name}: exactly the task's pallets are active ({wrongActive} bad)");
        Check(overlap == 0, $"{name}: no pallet collider overlaps a rack, wall or another pallet ({overlap} bad)");
        Check(inZone == 0, $"{name}: no pallet on a delivery station or in the start zone ({inZone} bad)");
        Check(notBlocking == 0, $"{name}: every pallet is solid for a robot-sized capsule ({notBlocking} bad)");
        Check(unreachPkg == 0, $"{name}: package reachable from the robot start with real colliders ({unreachPkg} of {tasks.Length} not)");
        Check(unreachStation == 0, $"{name}: assigned station reachable with real colliders ({unreachStation} of {tasks.Length} not)");
    }

    // ------------------------------------------------------------------ 3. screenshots

    static void Screenshots(WarehouseArea area)
    {
        Random.InitState(4242);
        for (int L = 0; L < WarehouseLayouts.LayoutCount; L++)
        {
            WarehouseArea.EpisodeTask t;
            int guard = 0;
            do t = area.SampleTask(2, L); while (t.obstacles.Length < 5 && guard++ < 50);
            area.ApplyTask(t);
            Vector3 c = area.transform.position;
            Render($"stage8-layout{L}-top.png", c + new Vector3(0f, 30f, 0f), c + new Vector3(0f, 0f, 0.001f), 40f, 10f);
            if (L == 0 || L == WarehouseLayouts.HeldBackLayout)
                Render($"stage8-layout{L}-perspective.png", c + new Vector3(0f, 16f, -19f), c + new Vector3(0f, 0f, -1f), 55f, 0f);
            Report.AppendLine($"INFO  screenshot layout {L}: {t.obstacles.Length} pallets, package slot {t.packageSlot}, station {"ABC"[t.station]}");
        }
    }

    static void Render(string file, Vector3 position, Vector3 lookAt, float fov, float ortho)
    {
        var go = new GameObject("ScreenshotCamera");
        var cam = go.AddComponent<Camera>();
        cam.transform.position = position;
        cam.transform.LookAt(lookAt);
        cam.fieldOfView = fov;
        if (ortho > 0f) { cam.orthographic = true; cam.orthographicSize = ortho; }
        var rt = new RenderTexture(1600, 900, 24) { antiAliasing = 4 };
        cam.targetTexture = rt;
        cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(1600, 900, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0);
        tex.Apply();
        File.WriteAllBytes(Path.Combine(EvidenceDir, file), tex.EncodeToPNG());
        RenderTexture.active = null;
        cam.targetTexture = null;
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(tex);
        Object.DestroyImmediate(go);
    }

    // ------------------------------------------------------------------ grid helpers (physics based)

    static bool[,] FreeGrid(WarehouseArea area, out Vector3 origin, out int nx, out int nz)
    {
        Vector2 size = area.interiorSize;
        origin = area.transform.position - new Vector3(size.x / 2f, 0f, size.y / 2f);
        nx = Mathf.RoundToInt(size.x / GridCell);
        nz = Mathf.RoundToInt(size.y / GridCell);
        var free = new bool[nx, nz];
        for (int i = 0; i < nx; i++)
            for (int j = 0; j < nz; j++)
            {
                Vector3 p = origin + new Vector3((i + 0.5f) * GridCell, 0f, (j + 0.5f) * GridCell);
                var hits = Physics.OverlapCapsule(p + Vector3.up * (RobotRadius + 0.05f), p + Vector3.up * (RobotRadius + 0.6f),
                                                  RobotRadius, ~0, QueryTriggerInteraction.Ignore);
                free[i, j] = hits.All(h => h.CompareTag("Package") || h.CompareTag(WarehouseBuilder.RobotTag));
            }
        return free;
    }

    static bool[,] Flood(bool[,] free, Vector2Int s, int nx, int nz)
    {
        var reached = new bool[nx, nz];
        if (!InGrid(s, nx, nz) || !free[s.x, s.y]) return reached;
        var q = new Queue<Vector2Int>();
        q.Enqueue(s);
        reached[s.x, s.y] = true;
        Vector2Int[] steps = { Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right };
        while (q.Count > 0)
        {
            var c = q.Dequeue();
            foreach (var d in steps)
            {
                var n = c + d;
                if (InGrid(n, nx, nz) && free[n.x, n.y] && !reached[n.x, n.y]) { reached[n.x, n.y] = true; q.Enqueue(n); }
            }
        }
        return reached;
    }

    static bool ReachedNear(bool[,] reached, Vector3 world, float r, Vector3 origin, int nx, int nz)
    {
        for (int i = 0; i < nx; i++)
            for (int j = 0; j < nz; j++)
            {
                if (!reached[i, j]) continue;
                Vector3 p = origin + new Vector3((i + 0.5f) * GridCell, 0f, (j + 0.5f) * GridCell);
                float dx = p.x - world.x, dz = p.z - world.z;
                if (dx * dx + dz * dz <= r * r) return true;
            }
        return false;
    }

    static Vector2Int ToCell(Vector3 world, Vector3 origin) =>
        new Vector2Int(Mathf.FloorToInt((world.x - origin.x) / GridCell), Mathf.FloorToInt((world.z - origin.z) / GridCell));

    static bool InGrid(Vector2Int c, int nx, int nz) => c.x >= 0 && c.y >= 0 && c.x < nx && c.y < nz;

    static string MapText(WarehouseArea area, bool[,] free, bool[,] reached, Vector3 origin, int nx, int nz, string title)
    {
        var marks = new Dictionary<Vector2Int, char>();
        foreach (Transform s in area.packageSlots) marks[ToCell(s.position, origin)] = 'P';
        foreach (Transform s in area.deliveryStations) marks[ToCell(s.position, origin)] = s.name[s.name.Length - 1];
        marks[ToCell(area.StartZoneWorldCenter, origin)] = 'S';
        var sb = new StringBuilder();
        sb.AppendLine($"{title}: robot-centre reachability ({GridCell} m cells, radius {RobotRadius} m), north at top.");
        sb.AppendLine(". reachable   # blocked   ? free but unreachable   P package slot   A/B/C stations   S start");
        for (int j = nz - 1; j >= 0; j--)
        {
            for (int i = 0; i < nx; i++)
            {
                var c = new Vector2Int(i, j);
                sb.Append(marks.TryGetValue(c, out char m) ? m : reached[i, j] ? '.' : free[i, j] ? '?' : '#');
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }
}
