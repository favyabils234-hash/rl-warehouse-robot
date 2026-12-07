using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Stage 1 tests for the generated warehouse. All results are written as text files into
/// docs/evidence/stage1/ so they can be shown at the defence.
///
///   ValidateBatch    – structure checks + reachability (can the robot reach every slot and station?)
///   ScreenshotsBatch – renders the area from several angles to PNG
///   PlayModeBatch    – enters Play mode with 4 areas, checks they spawn apart with no errors
/// </summary>
public static class WarehouseValidator
{
    // Robot footprint used for clearance checks: the Stage 2 robot is 0.7 x 0.7 m, so when it
    // rotates it sweeps a circle of radius ~0.5 m.
    const float RobotRadius = 0.5f;
    const float GridCell = 0.25f;

    static string RepoRoot => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
    static string EvidenceDir => Path.Combine(RepoRoot, "docs", "evidence", "stage1");

    // =====================================================================================
    // 1. Structure + reachability
    // =====================================================================================

    [MenuItem("RL Warehouse/Tests/Validate Warehouse (Stage 1)")]
    public static bool Validate()
    {
        EditorSceneManager.OpenScene(WarehouseBuilder.TrainingScenePath, OpenSceneMode.Single);
        Physics.SyncTransforms();

        var report = new StringBuilder();
        int failures = 0;
        void Check(bool ok, string what)
        {
            report.AppendLine($"{(ok ? "PASS" : "FAIL")}  {what}");
            if (!ok) failures++;
        }

        // Tags and layers exist in the project.
        string[] projectTags = UnityEditorInternal.InternalEditorUtility.tags;
        foreach (string tag in WarehouseBuilder.DetectableTags)
            Check(projectTags.Contains(tag), $"tag '{tag}' exists");
        Check(projectTags.Contains(WarehouseBuilder.RobotTag), $"tag '{WarehouseBuilder.RobotTag}' exists");
        Check(LayerMask.NameToLayer(WarehouseBuilder.ZonesLayerName) == WarehouseBuilder.ZonesLayerIndex,
              $"layer '{WarehouseBuilder.ZonesLayerName}' is layer {WarehouseBuilder.ZonesLayerIndex}");

        var areas = Object.FindObjectsByType<WarehouseArea>();
        Check(areas.Length == 1, $"exactly one WarehouseArea in the saved scene (found {areas.Length})");
        if (areas.Length == 0) return Finish(report, failures, "validation.txt");
        WarehouseArea area = areas[0];
        Transform root = area.transform;

        // Object counts.
        int walls = root.GetComponentsInChildren<Collider>().Count(c => c.CompareTag("Wall"));
        int racks = root.GetComponentsInChildren<Collider>().Count(c => c.CompareTag("Shelf"));
        int packages = root.GetComponentsInChildren<Collider>().Count(c => c.CompareTag("Package"));
        Check(walls == 4, $"4 wall colliders (found {walls})");
        Check(racks == 6, $"6 rack colliders (found {racks})");
        Check(packages == 1, $"1 package (found {packages})");
        Check(area.packageSlots != null && area.packageSlots.Length == 12, $"12 package slots (found {area.packageSlots?.Length})");
        Check(area.deliveryStations != null && area.deliveryStations.Length == 3, $"3 delivery stations (found {area.deliveryStations?.Length})");
        Check(AssetDatabase.LoadAssetAtPath<GameObject>(WarehouseBuilder.AreaPrefabPath) != null, "WarehouseArea prefab saved");

        // Every solid collider is either the floor or carries a sensor tag; every trigger is on the Zones layer.
        var solid = root.GetComponentsInChildren<Collider>().Where(c => !c.isTrigger).ToList();
        var untagged = solid.Where(c => c.name != "Floor" && !c.CompareTag(WarehouseBuilder.RobotTag)
                                        && !WarehouseBuilder.DetectableTags.Contains(c.tag)).ToList();
        Check(untagged.Count == 0, $"all {solid.Count} solid colliders are Floor, Robot or a sensor tag ({untagged.Count} untagged: {string.Join(", ", untagged.Select(c => c.name))})");
        var triggers = root.GetComponentsInChildren<Collider>().Where(c => c.isTrigger).ToList();
        // Since Stage 5: 3 station triggers + 1 pickup trigger around the package, each marked with a TaskZone.
        Check(triggers.All(c => c.gameObject.layer == WarehouseBuilder.ZonesLayerIndex),
              $"all {triggers.Count} triggers on the Zones layer (ignored by the ray sensor)");
        var zones = triggers.Select(c => c.GetComponent<TaskZone>()).ToList();
        Check(triggers.Count == 4 && zones.Count(z => z != null && z.kind == TaskZone.Kind.Station) == 3
                                  && zones.Count(z => z != null && z.kind == TaskZone.Kind.Pickup) == 1,
              $"3 station triggers + 1 pickup trigger, each with a TaskZone (found {triggers.Count} triggers)");

        // Renderer count (performance note, not a pass/fail).
        int renderers = root.GetComponentsInChildren<Renderer>().Length;
        report.AppendLine($"INFO  {renderers} renderers and {solid.Count} solid colliders per area");

        // Narrowest gap between neighbouring racks along x (the aisles).
        var rackBounds = root.GetComponentsInChildren<Collider>().Where(c => c.CompareTag("Shelf")).Select(c => c.bounds).ToList();
        float narrowest = float.MaxValue;
        foreach (var a in rackBounds)
            foreach (var b in rackBounds)
                if (a != b && Mathf.Abs(a.center.z - b.center.z) < 0.01f && b.center.x > a.center.x)
                    narrowest = Mathf.Min(narrowest, b.min.x - a.max.x);
        Check(narrowest >= 2.0f, $"narrowest aisle between racks = {narrowest:F2} m (robot needs 2 x {RobotRadius} m + margin)");

        // Reachability: flood-fill over a 0.25 m grid of positions where the robot fits.
        bool[,] free = BuildFreeGrid(area, out Vector3 origin, out int nx, out int nz);
        Vector2Int start = ToCell(area.StartZoneWorldCenter, origin);
        bool[,] reached = FloodFill(free, start, nx, nz);
        int freeCount = 0, reachedCount = 0;
        for (int i = 0; i < nx; i++) for (int j = 0; j < nz; j++) { if (free[i, j]) freeCount++; if (reached[i, j]) reachedCount++; }
        report.AppendLine($"INFO  grid {nx}x{nz} cells of {GridCell} m: {freeCount} free, {reachedCount} reachable from the start zone");
        Check(InGrid(start, nx, nz) && free[start.x, start.y], "start zone centre is free");
        Check(reachedCount == freeCount, "every free cell is reachable (no enclosed pockets)");
        foreach (Transform slot in area.packageSlots)
        {
            Vector2Int c = ToCell(slot.position, origin);
            Check(InGrid(c, nx, nz) && reached[c.x, c.y], $"{slot.name} reachable with clearance {RobotRadius} m");
        }
        foreach (Transform st in area.deliveryStations)
        {
            Vector2Int c = ToCell(st.position, origin);
            Check(InGrid(c, nx, nz) && reached[c.x, c.y], $"{st.name} reachable with clearance {RobotRadius} m");
        }

        File.WriteAllText(Path.Combine(EvidenceDir, "reachability-map.txt"), GridToText(free, reached, nx, nz, area, origin));
        return Finish(report, failures, "validation.txt");
    }

    public static void ValidateBatch() => EditorApplication.Exit(Validate() ? 0 : 1);

    /// <summary>A cell is free if a robot-sized vertical capsule there touches no solid collider (packages ignored).</summary>
    static bool[,] BuildFreeGrid(WarehouseArea area, out Vector3 origin, out int nx, out int nz)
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
                Vector3 bottom = p + Vector3.up * (RobotRadius + 0.05f);   // capsule starts 5 cm above the floor
                Vector3 top = p + Vector3.up * (RobotRadius + 0.6f);
                var hits = Physics.OverlapCapsule(bottom, top, RobotRadius, ~0, QueryTriggerInteraction.Ignore);
                // The package and the robot itself are not obstacles for this test.
                free[i, j] = hits.All(h => h.CompareTag("Package") || h.CompareTag(WarehouseBuilder.RobotTag));
            }
        return free;
    }

    static bool[,] FloodFill(bool[,] free, Vector2Int start, int nx, int nz)
    {
        var reached = new bool[nx, nz];
        if (!InGrid(start, nx, nz) || !free[start.x, start.y]) return reached;
        var queue = new Queue<Vector2Int>();
        queue.Enqueue(start);
        reached[start.x, start.y] = true;
        Vector2Int[] steps = { Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right };
        while (queue.Count > 0)
        {
            Vector2Int c = queue.Dequeue();
            foreach (var s in steps)
            {
                Vector2Int n = c + s;
                if (InGrid(n, nx, nz) && free[n.x, n.y] && !reached[n.x, n.y])
                {
                    reached[n.x, n.y] = true;
                    queue.Enqueue(n);
                }
            }
        }
        return reached;
    }

    static Vector2Int ToCell(Vector3 world, Vector3 origin) =>
        new Vector2Int(Mathf.FloorToInt((world.x - origin.x) / GridCell), Mathf.FloorToInt((world.z - origin.z) / GridCell));

    static bool InGrid(Vector2Int c, int nx, int nz) => c.x >= 0 && c.y >= 0 && c.x < nx && c.y < nz;

    /// <summary>ASCII map, north at the top: '.' reachable, '#' blocked, 'P' slot, letters = stations, 'S' start.</summary>
    static string GridToText(bool[,] free, bool[,] reached, int nx, int nz, WarehouseArea area, Vector3 origin)
    {
        var marks = new Dictionary<Vector2Int, char>();
        foreach (Transform s in area.packageSlots) marks[ToCell(s.position, origin)] = 'P';
        foreach (Transform s in area.deliveryStations) marks[ToCell(s.position, origin)] = s.name[s.name.Length - 1];
        marks[ToCell(area.StartZoneWorldCenter, origin)] = 'S';
        var sb = new StringBuilder();
        sb.AppendLine($"Robot-centre reachability map ({GridCell} m cells, robot radius {RobotRadius} m). North at top.");
        sb.AppendLine(". = robot centre can be here and is reachable   # = blocked   P = package slot   A/B/C = stations   S = start");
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

    static bool Finish(StringBuilder report, int failures, string fileName)
    {
        report.AppendLine(failures == 0 ? "RESULT: ALL CHECKS PASSED" : $"RESULT: {failures} CHECK(S) FAILED");
        Directory.CreateDirectory(EvidenceDir);
        File.WriteAllText(Path.Combine(EvidenceDir, fileName), report.ToString());
        Debug.Log("[WarehouseValidator]\n" + report);
        return failures == 0;
    }

    // =====================================================================================
    // 2. Screenshots (edit mode)
    // =====================================================================================

    [MenuItem("RL Warehouse/Tests/Render Screenshots (Stage 1)")]
    public static void Screenshots()
    {
        EditorSceneManager.OpenScene(WarehouseBuilder.TrainingScenePath, OpenSceneMode.Single);
        Directory.CreateDirectory(EvidenceDir);
        Render("stage1-overview.png", new Vector3(0f, 19f, -21f), new Vector3(0f, 0f, -1f), 55f);
        Render("stage1-from-east.png", new Vector3(20f, 11f, -2f), new Vector3(0f, 0f, 0f), 55f);
        Render("stage1-aisle-robot-height.png", new Vector3(-3.75f, 1.0f, -8.3f), new Vector3(-3.75f, 0.8f, 8f), 70f);
        Render("stage1-stations.png", new Vector3(0f, 4f, -0.5f), new Vector3(0f, 0.5f, 8f), 60f);
        Render("stage1-top-down.png", new Vector3(0f, 30f, 0f), new Vector3(0f, 0f, 0.001f), 40f, orthographicSize: 10f);
    }

    public static void ScreenshotsBatch()
    {
        try { Screenshots(); EditorApplication.Exit(0); }
        catch (System.Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
    }

    internal static void Render(string file, Vector3 position, Vector3 lookAt, float fov, float orthographicSize = 0f, int width = 1600, int height = 900)
    {
        var go = new GameObject("ScreenshotCamera");
        var cam = go.AddComponent<Camera>();
        cam.transform.position = position;
        cam.transform.LookAt(lookAt);
        cam.fieldOfView = fov;
        if (orthographicSize > 0f) { cam.orthographic = true; cam.orthographicSize = orthographicSize; }
        var rt = new RenderTexture(width, height, 24) { antiAliasing = 4 };
        cam.targetTexture = rt;
        cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
        tex.Apply();
        File.WriteAllBytes(Path.Combine(EvidenceDir, file), tex.EncodeToPNG());
        RenderTexture.active = null;
        cam.targetTexture = null;
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(tex);
        Object.DestroyImmediate(go);
        Debug.Log($"[WarehouseValidator] wrote {file}");
    }

    // =====================================================================================
    // 3. Play-mode test: 4 independent areas, no errors
    // =====================================================================================
    // Entering Play mode reloads all scripts, which wipes static variables. SessionState survives
    // that reload, so the test stores its progress there and PlayModeTestRunner picks it up.

    internal const string PlayTestKey = "WarehouseValidator.PlayTest";
    internal const int PlayTestAreas = 4;

    public static void PlayModeBatch()
    {
        EditorSceneManager.OpenScene(WarehouseBuilder.TrainingScenePath, OpenSceneMode.Single);
        // Without a trainer, AreaGridSpawner uses fallbackNumAreas. Change it in memory only (scene not saved).
        Object.FindAnyObjectByType<AreaGridSpawner>().fallbackNumAreas = PlayTestAreas;
        SessionState.SetBool(PlayTestKey, true);
        EditorApplication.isPlaying = true;
    }

    [InitializeOnLoad]
    static class PlayModeTestRunner
    {
        static readonly List<string> Errors = new List<string>();
        static readonly List<string> EditorInternalErrors = new List<string>();  // Unity's own editor tools, not our code
        static double startTime = -1;

        static PlayModeTestRunner()
        {
            if (!SessionState.GetBool(PlayTestKey, false)) return;
            Application.logMessageReceived += (msg, stack, type) =>
            {
                if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
                // Known Unity 6.6 editor bug: the Search indexer throws once on startup (see problem log P5).
                if (stack.Contains("UnityEditor.Search.")) EditorInternalErrors.Add($"{type}: {msg.Split('\n')[0]}");
                else Errors.Add($"{type}: {msg}\n{stack}");
            };
            EditorApplication.update += Tick;
        }

        static void Tick()
        {
            if (!EditorApplication.isPlaying) return;
            if (startTime < 0) startTime = EditorApplication.timeSinceStartup;
            if (EditorApplication.timeSinceStartup - startTime < 5.0) return;   // let a few seconds of play run

            EditorApplication.update -= Tick;
            SessionState.EraseBool(PlayTestKey);

            var report = new StringBuilder();
            int failures = 0;
            void Check(bool ok, string what) { report.AppendLine($"{(ok ? "PASS" : "FAIL")}  {what}"); if (!ok) failures++; }

            var areas = Object.FindObjectsByType<WarehouseArea>()
                              .OrderBy(a => a.name).ToArray();
            Check(areas.Length == PlayTestAreas, $"{PlayTestAreas} areas exist in Play mode (found {areas.Length})");
            foreach (var a in areas) report.AppendLine($"INFO  {a.name} at {a.transform.position}");
            float minDistance = float.MaxValue;
            for (int i = 0; i < areas.Length; i++)
                for (int j = i + 1; j < areas.Length; j++)
                    minDistance = Mathf.Min(minDistance, Vector3.Distance(areas[i].transform.position, areas[j].transform.position));
            Check(areas.Length < 2 || minDistance >= WarehouseBuilder.Width + 12f,
                  $"closest two areas are {minDistance:F1} m apart (>= room width 24 m + ray length 12 m)");
            Check(areas.Select(a => a.packageSlots.Length).All(n => n == 12), "every copy has its own 12 package slots");
            Check(areas.Select(a => a.packageSlots[0]).Distinct().Count() == areas.Length,
                  "slots belong to their own copy (no shared references between areas)");
            Check(Errors.Count == 0, $"no errors or exceptions from project / ML-Agents code during Play ({Errors.Count})");
            foreach (string e in Errors) report.AppendLine("      " + e);
            report.AppendLine($"INFO  {EditorInternalErrors.Count} error(s) from Unity's own editor Search indexer (not project code):");
            foreach (string e in EditorInternalErrors) report.AppendLine("      " + e);

            // Wide screenshot of all areas.
            Directory.CreateDirectory(EvidenceDir);
            float span = (PlayTestAreas - 1) * WarehouseBuilder.AreaSpacing;
            Render("stage1-parallel-areas.png", new Vector3(span / 2f, 55f, -55f), new Vector3(span / 2f, 0f, 0f), 60f, 0f, 1920, 800);

            Finish(report, failures, "playmode-test.txt");
            EditorApplication.Exit(failures == 0 ? 0 : 1);
        }
    }
}
