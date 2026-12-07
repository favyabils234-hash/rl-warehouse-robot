using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Rack layouts and static-obstacle rules (Stage 8), all in area-local metres (origin = floor centre,
/// +z = north, room interior 24 x 18 m). Pure data and geometry: no scene objects, so it is easy to test.
///
/// Layouts: 6 racks of 5 x 2 m in two east-west bands, always with a cross-aisle of at least 3 m
/// between the bands and aisles of at least 2 m between racks of a band. Layouts 0-2 are used in
/// training; layout 3 is HELD BACK and only used in evaluation (does the robot generalise?).
/// The package slots follow their rack: slot 2i is 0.7 m in front of rack i's north face, slot 2i+1
/// in front of its south face. Stations (north wall) and the start zone (south) never move.
///
/// Obstacles (pallets, tag Obstacle): 0-6 per episode from level 2, at random positions that keep
/// clear of racks, stations, the start zone, the task's package and each other. After placing them,
/// a grid search checks that the robot (inflated by its turning radius) can still drive from its
/// start to the package and on to the assigned station; otherwise the obstacles are drawn again.
/// </summary>
public static class WarehouseLayouts
{
    public const int TrainingLayoutCount = 3;
    public const int HeldBackLayout = 3;
    public const int LayoutCount = 4;

    public static readonly string[] Names = { "standard", "staggered", "wide-middle", "held-back offset" };

    /// <summary>Rack centres per layout, in the builder's rack order (north band west to east, then south band).</summary>
    public static readonly Vector2[][] RackCentres =
    {
        // 0 standard (Stages 1-7): columns x -7.5/0/7.5, bands z 2.5/-2.5; aisles 2.5 m, cross-aisle 3 m
        new[] { V(-7.5f, 2.5f), V(0f, 2.5f), V(7.5f, 2.5f), V(-7.5f, -2.5f), V(0f, -2.5f), V(7.5f, -2.5f) },
        // 1 staggered: bands z 3.0/-2.0, north band shifted west, south band east; aisles 2 m
        new[] { V(-8f, 3f), V(-1f, 3f), V(6f, 3f), V(-6f, -2f), V(1f, -2f), V(8f, -2f) },
        // 2 wide middle: bands z 3.5/-3.0 (4.5 m cross-aisle), columns x -7/0/7; aisles 2 m
        new[] { V(-7f, 3.5f), V(0f, 3.5f), V(7f, 3.5f), V(-7f, -3f), V(0f, -3f), V(7f, -3f) },
        // 3 HELD BACK: bands z 2.0/-3.0, north band shifted east, south band west; aisles 2.5 m, one rack end at a wall
        new[] { V(-6f, 2f), V(1.5f, 2f), V(9f, 2f), V(-9f, -3f), V(-1.5f, -3f), V(6f, -3f) },
    };

    public static readonly Vector2 RackSize = new Vector2(5f, 2f);
    public const float SlotOffset = 1.7f;              // rack half-depth 1 m + 0.7 m in front of the face

    public const int MaxObstacles = 6;
    public static readonly Vector2 PalletSize = new Vector2(1.2f, 1.0f);   // footprint before rotation
    public const float RobotClearance = 0.5f;         // robot centre keeps this far from solid things (0.7 m box turning)
    const float Cell = 0.25f;

    static Vector2 V(float x, float z) => new Vector2(x, z);

    public static Vector3 SlotLocal(int layout, int slot)
    {
        Vector2 r = RackCentres[layout][slot / 2];
        return new Vector3(r.x, 0f, r.y + (slot % 2 == 0 ? SlotOffset : -SlotOffset));
    }

    /// <summary>Axis-aligned rectangle (centre, half size) in the x/z plane.</summary>
    public struct Rect2
    {
        public Vector2 c, h;
        public Rect2(Vector2 centre, Vector2 halfSize) { c = centre; h = halfSize; }
        public bool Overlaps(Rect2 o, float margin) =>
            Mathf.Abs(c.x - o.c.x) < h.x + o.h.x + margin && Mathf.Abs(c.y - o.c.y) < h.y + o.h.y + margin;
        public float Distance(Vector2 p)
        {
            float dx = Mathf.Max(0f, Mathf.Abs(p.x - c.x) - h.x), dz = Mathf.Max(0f, Mathf.Abs(p.y - c.y) - h.y);
            return Mathf.Sqrt(dx * dx + dz * dz);
        }
    }

    /// <summary>Footprint of a pallet stored as (x, z, quarter turns 0/1).</summary>
    public static Rect2 PalletRect(Vector3 o) =>
        new Rect2(new Vector2(o.x, o.y), (o.z > 0.5f ? new Vector2(PalletSize.y, PalletSize.x) : PalletSize) / 2f);

    public static IEnumerable<Rect2> RackRects(int layout)
    {
        foreach (var r in RackCentres[layout]) yield return new Rect2(r, RackSize / 2f);
    }

    /// <summary>
    /// Draws obstacle positions (x, z, quarter turns) for a task with UnityEngine.Random.
    /// Returns an empty array when count is 0. Falls back to fewer obstacles only if 30 attempts fail.
    /// </summary>
    public static Vector3[] SampleObstacles(int layout, int count, Vector3 startLocal, int slot, Vector3 stationLocal,
                                            Vector3[] stationsLocal, Vector3 startZoneCentre, Vector2 startZoneSize,
                                            Vector2 interior, out int attempts)
    {
        attempts = 0;
        for (int n = count; n > 0; n--)
        {
            for (int attempt = 0; attempt < 30; attempt++)
            {
                attempts++;
                var list = new List<Vector3>();
                int guard = 0;
                while (list.Count < n && guard++ < 400)
                {
                    var o = new Vector3(Random.Range(-interior.x / 2f + 1f, interior.x / 2f - 1f),
                                        Random.Range(-interior.y / 2f + 1f, interior.y / 2f - 1f),
                                        Random.value < 0.5f ? 0f : 1f);
                    if (PlacementAllowed(layout, o, list, slot, stationsLocal, startZoneCentre, startZoneSize)) list.Add(o);
                }
                if (list.Count < n) continue;
                var arr = list.ToArray();
                if (TaskReachable(layout, arr, startLocal, SlotLocal(layout, slot), stationLocal, interior)) return arr;
            }
        }
        return new Vector3[0];
    }

    /// <summary>Static placement rules (before the reachability search).</summary>
    public static bool PlacementAllowed(int layout, Vector3 o, List<Vector3> others, int slot, Vector3[] stationsLocal,
                                        Vector3 startZoneCentre, Vector2 startZoneSize)
    {
        Rect2 p = PalletRect(o);
        foreach (var r in RackRects(layout)) if (p.Overlaps(r, 0.4f)) return false;                 // not against racks
        foreach (var s in stationsLocal) if (p.Overlaps(new Rect2(new Vector2(s.x, s.z), new Vector2(1.2f, 0.95f)), 1.0f)) return false;
        if (p.Overlaps(new Rect2(new Vector2(startZoneCentre.x, startZoneCentre.z), startZoneSize / 2f), 1.0f)) return false;
        Vector3 sl = SlotLocal(layout, slot);
        if (p.Distance(new Vector2(sl.x, sl.z)) < 1.5f) return false;                                 // package stays reachable
        foreach (var q in others) if (p.Overlaps(PalletRect(q), 0.6f)) return false;                 // no pallet clusters
        return true;
    }

    /// <summary>
    /// Grid search (0.25 m cells) for the robot centre: from the start to within 0.8 m of the package slot,
    /// and from there to the assigned station's centre. Walls, racks and pallets are inflated by RobotClearance.
    /// Station is ignored when stationLocal.y is NaN (level 0).
    /// </summary>
    public static bool TaskReachable(int layout, Vector3[] obstacles, Vector3 startLocal, Vector3 slotLocal,
                                     Vector3 stationLocal, Vector2 interior)
    {
        bool[,] free = FreeGrid(layout, obstacles, interior, out int nx, out int nz);
        bool[,] reached = Flood(free, Cell2(startLocal, interior), nx, nz);
        if (!AnyReachedNear(reached, slotLocal, 0.8f, interior, nx, nz)) return false;
        if (float.IsNaN(stationLocal.y)) return true;
        Vector2Int st = Cell2(stationLocal, interior);
        return st.x >= 0 && st.x < nx && st.y >= 0 && st.y < nz && reached[st.x, st.y];
    }

    public static bool[,] FreeGrid(int layout, Vector3[] obstacles, Vector2 interior, out int nx, out int nz)
    {
        nx = Mathf.RoundToInt(interior.x / Cell);
        nz = Mathf.RoundToInt(interior.y / Cell);
        var solids = new List<Rect2>(RackRects(layout));
        if (obstacles != null) foreach (var o in obstacles) solids.Add(PalletRect(o));
        var free = new bool[nx, nz];
        for (int i = 0; i < nx; i++)
            for (int j = 0; j < nz; j++)
            {
                var p = new Vector2(-interior.x / 2f + (i + 0.5f) * Cell, -interior.y / 2f + (j + 0.5f) * Cell);
                bool ok = Mathf.Abs(p.x) <= interior.x / 2f - RobotClearance && Mathf.Abs(p.y) <= interior.y / 2f - RobotClearance;
                for (int k = 0; ok && k < solids.Count; k++) if (solids[k].Distance(p) < RobotClearance) ok = false;
                free[i, j] = ok;
            }
        return free;
    }

    static Vector2Int Cell2(Vector3 local, Vector2 interior) =>
        new Vector2Int(Mathf.FloorToInt((local.x + interior.x / 2f) / Cell), Mathf.FloorToInt((local.z + interior.y / 2f) / Cell));

    static bool[,] Flood(bool[,] free, Vector2Int s, int nx, int nz)
    {
        var reached = new bool[nx, nz];
        if (s.x < 0 || s.y < 0 || s.x >= nx || s.y >= nz || !free[s.x, s.y]) return reached;
        var q = new Queue<Vector2Int>();
        q.Enqueue(s);
        reached[s.x, s.y] = true;
        while (q.Count > 0)
        {
            var c = q.Dequeue();
            for (int d = 0; d < 4; d++)
            {
                int x = c.x + (d == 0 ? 1 : d == 1 ? -1 : 0), z = c.y + (d == 2 ? 1 : d == 3 ? -1 : 0);
                if (x < 0 || z < 0 || x >= nx || z >= nz || !free[x, z] || reached[x, z]) continue;
                reached[x, z] = true;
                q.Enqueue(new Vector2Int(x, z));
            }
        }
        return reached;
    }

    static bool AnyReachedNear(bool[,] reached, Vector3 local, float radius, Vector2 interior, int nx, int nz)
    {
        for (int i = 0; i < nx; i++)
            for (int j = 0; j < nz; j++)
            {
                if (!reached[i, j]) continue;
                float x = -interior.x / 2f + (i + 0.5f) * Cell, z = -interior.y / 2f + (j + 0.5f) * Cell;
                if ((x - local.x) * (x - local.x) + (z - local.z) * (z - local.z) <= radius * radius) return true;
            }
        return false;
    }
}
