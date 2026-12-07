using UnityEngine;

/// <summary>
/// Describes and resets ONE warehouse training area: its size, the named places the task uses
/// (package slots, delivery stations, robot start zone), and, since Stage 5, the task of the
/// current episode (which slot holds the package, which station is assigned, which level).
///
/// Every copy of the area made by <see cref="AreaGridSpawner"/> has its own WarehouseArea,
/// which is what makes the copies independent training environments. The area never touches
/// another area's objects; the robot itself is placed by its <see cref="WarehouseAgent"/>.
///
/// Levels (curriculum parameter "level", plan §9):
///   0  open room (racks hidden), collect the package only
///   1  open room, collect and deliver
///   2  racks present, collect and deliver            (static obstacles added in Stage 8)
///   3  random layouts + full randomisation           (Stage 8)
///   4  + patrol robots                               (Stage 9)
/// </summary>
public class WarehouseArea : MonoBehaviour
{
    /// <summary>The task of one episode. Tests and the evaluation runner can build one by hand.</summary>
    [System.Serializable]
    public struct EpisodeTask
    {
        public int level;
        public Vector3 startLocal;   // robot position in this area's coordinates
        public float startYaw;       // degrees, 0 = facing the area's north (+z)
        public int packageSlot;      // index into packageSlots
        public int station;          // 0..2, or -1 at level 0 (no delivery)
    }

    public const int HighestImplementedLevel = 2;
    /// <summary>Distance kept between the robot centre and the start-zone edge (robot sweeps a 0.5 m circle when turning).</summary>
    public const float StartMargin = 0.5f;

    [Tooltip("Inside size of the walled room in metres (x = width, y = depth along z).")]
    public Vector2 interiorSize = new Vector2(24f, 18f);

    [Tooltip("Floor positions in front of shelf faces where a package can be placed.")]
    public Transform[] packageSlots;

    [Tooltip("This area's package (tag Package). Moved to a random slot every episode.")]
    public Transform package;

    [Tooltip("Where the package lives when it is not carried (the area root). Set by WarehouseBuilder.")]
    public Transform packageHome;

    [Tooltip("Height of the package centre above its slot (half the package size).")]
    public float packageLift = 0.225f;

    [Tooltip("Delivery stations A, B, C (each has a trigger on the Zones layer).")]
    public Transform[] deliveryStations;

    [Tooltip("Floor pads of stations A, B, C. The assigned one is shown bright, the others dimmed.")]
    public Renderer[] stationPads;

    [Tooltip("The storage racks. Hidden at levels 0-1 (open room).")]
    public GameObject[] racks;

    [Tooltip("Centre of the robot start zone, in this area's local coordinates.")]
    public Vector3 startZoneCenter = new Vector3(0f, 0f, -7f);

    [Tooltip("Size of the start zone in metres (x = width, y = depth along z).")]
    public Vector2 startZoneSize = new Vector2(10f, 2.5f);

    /// <summary>World-space centre of the start zone (follows the area when it is copied/moved).</summary>
    public Vector3 StartZoneWorldCenter => transform.TransformPoint(startZoneCenter);

    /// <summary>The current episode's task.</summary>
    public EpisodeTask CurrentTask { get; private set; }
    /// <summary>Index of the assigned station, or -1 when there is none (level 0).</summary>
    public int AssignedStation => CurrentTask.station;
    public Transform AssignedStationTransform => AssignedStation >= 0 ? deliveryStations[AssignedStation] : null;
    public bool RacksActive { get; private set; } = true;

    Collider[] packageColliders;    // solid box + pickup trigger
    Color[] padColors;
    MaterialPropertyBlock block;    // not serialized: null in every fresh copy until Init runs

    void Awake() => Init();

    void Init()
    {
        if (block != null) return;
        if (packageHome == null) packageHome = transform;
        packageColliders = package.GetComponentsInChildren<Collider>(true);
        block = new MaterialPropertyBlock();
        padColors = new Color[stationPads.Length];
        for (int i = 0; i < stationPads.Length; i++) padColors[i] = stationPads[i].sharedMaterial.color;
    }

    /// <summary>
    /// A random task for the given level, drawn with UnityEngine.Random (seeded by the trainer's --seed).
    /// Robot: anywhere in the start zone (0.5 m from its edges), any heading. Package: one of the 12
    /// tested slots (all reachable, Stage 1). Station: A, B or C from level 1.
    /// </summary>
    public EpisodeTask SampleTask(int level)
    {
        float hx = startZoneSize.x / 2f - StartMargin, hz = startZoneSize.y / 2f - StartMargin;
        return new EpisodeTask
        {
            level = level,
            startLocal = startZoneCenter + new Vector3(Random.Range(-hx, hx), 0f, Random.Range(-hz, hz)),
            startYaw = Random.Range(0f, 360f),
            packageSlot = Random.Range(0, packageSlots.Length),
            station = level >= 1 ? Random.Range(0, deliveryStations.Length) : -1,
        };
    }

    /// <summary>Sets up the area for a task: racks for the level, package back on its slot, station highlight.</summary>
    public void ApplyTask(EpisodeTask task)
    {
        Init();
        CurrentTask = task;
        SetRacksActive(task.level >= 2);
        ResetPackage(task.packageSlot);
        for (int i = 0; i < stationPads.Length; i++)
        {
            Color c = i == task.station ? padColors[i] : Color.Lerp(padColors[i], new Color(0.35f, 0.36f, 0.38f), 0.75f);
            stationPads[i].GetPropertyBlock(block);
            block.SetColor("_Color", c);
            stationPads[i].SetPropertyBlock(block);
        }
    }

    /// <summary>The package rides on the robot: its colliders are switched off so it neither blocks nor is seen by the rays.</summary>
    public void AttachPackage(Transform carrier, Vector3 localPosition)
    {
        Init();
        foreach (var c in packageColliders) c.enabled = false;
        package.SetParent(carrier, false);
        package.localPosition = localPosition;
        package.localRotation = Quaternion.identity;
    }

    /// <summary>True if a world position is inside the room (plus a margin) and near floor height.</summary>
    public bool Contains(Vector3 world, float margin)
    {
        Vector3 p = transform.InverseTransformPoint(world);
        return Mathf.Abs(p.x) <= interiorSize.x / 2f + margin && Mathf.Abs(p.z) <= interiorSize.y / 2f + margin && Mathf.Abs(p.y) < 1f;
    }

    void ResetPackage(int slot)
    {
        package.SetParent(packageHome, false);
        package.SetPositionAndRotation(packageSlots[slot].position + transform.up * packageLift, transform.rotation);
        foreach (var c in packageColliders) c.enabled = true;
    }

    void SetRacksActive(bool active)
    {
        if (RacksActive == active) return;
        foreach (var r in racks) r.SetActive(active);
        RacksActive = active;
    }

    void OnDrawGizmos()
    {
        // Start zone: green outline on the floor.
        Gizmos.color = new Color(0.2f, 1f, 0.3f, 0.9f);
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.DrawWireCube(startZoneCenter + Vector3.up * 0.05f,
                            new Vector3(startZoneSize.x, 0.1f, startZoneSize.y));
        Gizmos.matrix = Matrix4x4.identity;

        // Package slots: small cyan spheres.
        if (packageSlots != null)
        {
            Gizmos.color = Color.cyan;
            foreach (var slot in packageSlots)
                if (slot != null) Gizmos.DrawWireSphere(slot.position + Vector3.up * 0.25f, 0.3f);
        }
    }
}
