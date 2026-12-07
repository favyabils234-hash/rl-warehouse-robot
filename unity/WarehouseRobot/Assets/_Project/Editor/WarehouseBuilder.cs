using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Builds the warehouse from code: materials, prefabs (rack, package, robot, warehouse room) and the
/// Training scene with 8 copies of the room (parallel environments). Re-running it rebuilds everything
/// the same way. In the course the scene is made by hand in the editor; generating it keeps every
/// size and position documented in one place.
///
/// Menu:     RL Warehouse > Build Warehouse
/// Headless: Unity -batchmode -projectPath ... -executeMethod WarehouseBuilder.BuildAllBatch
/// </summary>
public static class WarehouseBuilder
{
    // ---------- Asset locations ----------
    const string Root = "Assets/_Project";
    const string MaterialDir = Root + "/Materials";
    const string PrefabDir = Root + "/Prefabs";
    const string SceneDir = Root + "/Scenes";
    public const string TrainingScenePath = SceneDir + "/Training.unity";
    public const string AreaPrefabPath = PrefabDir + "/WarehouseArea.prefab";
    const string RackPrefabPath = PrefabDir + "/Rack.prefab";
    const string PackagePrefabPath = PrefabDir + "/Package.prefab";
    public const string RobotPrefabPath = PrefabDir + "/Robot.prefab";

    // ---------- Tags and layers ----------
    /// <summary>Tags the robot's ray sensor will be able to tell apart (Stage 4).</summary>
    public static readonly string[] DetectableTags = { "Wall", "Shelf", "Obstacle", "Package" };
    /// <summary>Tag of the learning robot itself (not something its own sensor needs to detect).</summary>
    public const string RobotTag = "Robot";
    /// <summary>Tag of the delivery station trigger zones.</summary>
    public const string StationTag = "Station";
    /// <summary>Trigger volumes go on this layer so the ray sensor can ignore them.</summary>
    public const string ZonesLayerName = "Zones";
    public const int ZonesLayerIndex = 8;

    // ---------- Layout (metres, area-local coordinates; origin = floor centre) ----------
    public const float Width = 24f;          // x extent of the room interior
    public const float Depth = 18f;          // z extent of the room interior
    const float WallHeight = 2.5f;
    const float WallThickness = 0.3f;

    const float RackLength = 5f;             // along x
    const float RackDepth = 2f;              // along z (double-sided rack)
    const float RackHeight = 2.4f;
    static readonly float[] RackColumnX = { -7.5f, 0f, 7.5f };   // 2.5 m aisles between racks
    static readonly float[] RackBandZ = { 2.5f, -2.5f };         // 3 m cross-aisle between bands

    const float SlotOffsetFromRackFace = 0.7f;                   // package sits in the aisle, in front of a shelf face
    const float PackageSize = 0.45f;
    /// <summary>Radius of the pickup trigger around the package (m): the robot's front reaches it ~0.4 m before touching the box.</summary>
    public const float PickupRadius = 0.6f;
    static readonly float[] StationX = { -8f, 0f, 8f };
    const float StationZ = 7.5f;
    static readonly string[] StationNames = { "A", "B", "C" };
    static readonly Vector3 StartZoneCenter = new Vector3(0f, 0f, -7f);
    static readonly Vector2 StartZoneSize = new Vector2(10f, 2.5f);

    public const float AreaSpacing = 50f;    // distance between copies (> 24 m room + 12 m ray length)
    public const int AreaCopies = 8;         // rooms in the Training scene (parallel environments)

    // Pallets (obstacles): 4 pallets, placed on 4 of these 8 spots at random every episode.
    // The spots are in open floor space, away from the package slots and stations; the check script
    // (ProjectChecks) verifies that every package slot and station stays reachable for every choice.
    public const int PalletCount = 4;
    static readonly Vector2 PalletSize = new Vector2(1.2f, 1.0f);
    static readonly Vector3[] PalletSpots =     // (x, z, yaw in degrees)
    {
        new Vector3(-3.75f, 5.3f, 0f), new Vector3(3.75f, 5.3f, 0f),     // north, between racks and stations
        new Vector3(-3.75f, -4.7f, 0f), new Vector3(3.75f, -4.7f, 0f),   // south, in front of the aisles
        new Vector3(-8.5f, -7f, 0f), new Vector3(8.5f, -7f, 0f),         // beside the start zone
        new Vector3(-11f, 5.5f, 0f), new Vector3(11f, 5.5f, 0f),         // north corners (side aisles stay open)
    };

    // ---------- Colours ----------
    static readonly Color Concrete = new Color(0.40f, 0.41f, 0.43f);
    static readonly Color WallGrey = new Color(0.80f, 0.82f, 0.84f);
    static readonly Color SafetyYellow = new Color(1.00f, 0.80f, 0.10f);
    static readonly Color MarkingWhite = new Color(0.92f, 0.92f, 0.92f);
    static readonly Color RackBlue = new Color(0.12f, 0.30f, 0.70f);
    static readonly Color RackOrange = new Color(0.95f, 0.45f, 0.10f);
    static readonly Color Cardboard = new Color(0.66f, 0.48f, 0.30f);
    static readonly Color PackageTeal = new Color(0.00f, 0.72f, 0.62f);
    static readonly Color[] StationColors =
    {
        new Color(0.85f, 0.20f, 0.20f),   // A red
        new Color(0.20f, 0.75f, 0.30f),   // B green
        new Color(0.60f, 0.30f, 0.85f),   // C purple
    };

    static readonly Dictionary<string, Material> MaterialCache = new Dictionary<string, Material>();

    // =====================================================================================

    [MenuItem("RL Warehouse/Build Warehouse")]
    public static void BuildAll()
    {
        EnsureTagsAndLayers();
        MaterialCache.Clear();
        Directory.CreateDirectory(MaterialDir);
        Directory.CreateDirectory(PrefabDir);
        Directory.CreateDirectory(SceneDir);

        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        GameObject rackPrefab = BuildRackPrefab();
        GameObject packagePrefab = BuildPackagePrefab();
        GameObject robotPrefab = BuildRobotPrefab();
        GameObject area = BuildArea(rackPrefab, packagePrefab, robotPrefab);

        // Save the whole area as a prefab and keep the scene object linked to it.
        PrefabUtility.SaveAsPrefabAssetAndConnect(area, AreaPrefabPath, InteractionMode.AutomatedAction);

        // Parallel environments, as in the course: copies of the room prefab in the scene (4 x 2 grid).
        // All robots share the Behavior Name "WarehouseRobot", so they all train one policy.
        var areaPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(AreaPrefabPath);
        area.name = "WarehouseArea_0";
        for (int i = 1; i < AreaCopies; i++)
        {
            var copy = (GameObject)PrefabUtility.InstantiatePrefab(areaPrefab);
            copy.name = $"WarehouseArea_{i}";
            copy.transform.position = new Vector3((i % 4) * AreaSpacing, 0f, (i / 4) * AreaSpacing);
        }

        SetUpCameraAndLight();

        EditorSceneManager.SaveScene(scene, TrainingScenePath);
        AssetDatabase.SaveAssets();
        Debug.Log($"[WarehouseBuilder] Saved {TrainingScenePath} and {AreaPrefabPath}");
    }

    /// <summary>Headless entry point: exit code 0 on success, 1 on any exception.</summary>
    public static void BuildAllBatch()
    {
        try { BuildAll(); EditorApplication.Exit(0); }
        catch (System.Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
    }

    // ---------- Project settings ----------

    /// <summary>Adds our tags and the Zones layer to ProjectSettings/TagManager.asset if missing.</summary>
    public static void EnsureTagsAndLayers()
    {
        var tagManager = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
        SerializedProperty tags = tagManager.FindProperty("tags");
        foreach (string tag in DetectableTags.Append(RobotTag).Append(StationTag))
        {
            bool exists = false;
            for (int i = 0; i < tags.arraySize; i++)
                if (tags.GetArrayElementAtIndex(i).stringValue == tag) exists = true;
            if (!exists)
            {
                tags.InsertArrayElementAtIndex(tags.arraySize);
                tags.GetArrayElementAtIndex(tags.arraySize - 1).stringValue = tag;
            }
        }
        SerializedProperty layers = tagManager.FindProperty("layers");
        SerializedProperty zones = layers.GetArrayElementAtIndex(ZonesLayerIndex);
        if (string.IsNullOrEmpty(zones.stringValue)) zones.stringValue = ZonesLayerName;
        else if (zones.stringValue != ZonesLayerName)
            throw new System.Exception($"Layer {ZonesLayerIndex} is already used by '{zones.stringValue}'.");
        tagManager.ApplyModifiedPropertiesWithoutUndo();
    }

    // ---------- Prefabs ----------

    /// <summary>
    /// A double-sided storage rack: ONE solid box collider (tag Shelf) for physics and sensing,
    /// plus collider-free visual parts (uprights, shelf boards, boxes). One collider keeps physics cheap
    /// and gives the ray sensor a clean, predictable shape.
    /// </summary>
    static GameObject BuildRackPrefab()
    {
        var rack = new GameObject("Rack") { tag = "Shelf" };
        var col = rack.AddComponent<BoxCollider>();
        col.center = new Vector3(0f, RackHeight / 2f, 0f);
        col.size = new Vector3(RackLength, RackHeight, RackDepth);

        Material blue = GetMaterial("RackUpright", RackBlue, 0.6f, 0.5f);
        Material orange = GetMaterial("RackBeam", RackOrange, 0.3f, 0.4f);
        Material card = GetMaterial("Cardboard", Cardboard, 0f, 0.1f);

        // Uprights at both ends and the middle, front and back.
        foreach (float x in new[] { -RackLength / 2f + 0.05f, 0f, RackLength / 2f - 0.05f })
            foreach (float z in new[] { -RackDepth / 2f + 0.05f, RackDepth / 2f - 0.05f })
                Visual(PrimitiveType.Cube, "Upright", rack.transform, new Vector3(x, RackHeight / 2f, z),
                       new Vector3(0.1f, RackHeight, 0.1f), blue);

        // Three shelf levels with boxes on both sides. Fixed seed -> every build looks identical.
        var rng = new System.Random(7);
        float[] levels = { 0.1f, 0.9f, 1.7f };
        foreach (float y in levels)
        {
            Visual(PrimitiveType.Cube, "Shelf", rack.transform, new Vector3(0f, y, 0f),
                   new Vector3(RackLength, 0.06f, RackDepth), orange);
            foreach (float side in new[] { -0.5f, 0.5f })
            {
                float x = -RackLength / 2f + 0.25f;
                while (x < RackLength / 2f - 0.6f)
                {
                    float w = 0.45f + (float)rng.NextDouble() * 0.35f;
                    float h = 0.35f + (float)rng.NextDouble() * 0.30f;
                    if (rng.NextDouble() > 0.2) // leave some gaps so it looks used
                        Visual(PrimitiveType.Cube, "Box", rack.transform,
                               new Vector3(x + w / 2f, y + 0.03f + h / 2f, side),   // centre of each 1 m half
                               new Vector3(w, h, 0.8f), card);
                    x += w + 0.08f;
                }
            }
        }

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(rack, RackPrefabPath);
        Object.DestroyImmediate(rack);
        return prefab;
    }

    /// <summary>
    /// The package the robot must collect: a solid 0.45 m box, tag Package, with a pickup trigger sphere
    /// (also tag Package) on the Zones layer around it. Driving into the sphere collects the package.
    /// </summary>
    static GameObject BuildPackagePrefab()
    {
        var package = GameObject.CreatePrimitive(PrimitiveType.Cube);
        package.name = "Package";
        package.tag = "Package";
        package.transform.localScale = Vector3.one * PackageSize;
        package.GetComponent<Renderer>().sharedMaterial = GetMaterial("Package", PackageTeal, 0f, 0.3f);
        // Two tape stripes so it reads as a parcel, not a plain cube (visual only).
        Material tape = GetMaterial("PackageTape", SafetyYellow, 0f, 0.4f);
        Visual(PrimitiveType.Cube, "Tape", package.transform, Vector3.zero, new Vector3(1.01f, 1.01f, 0.15f), tape);
        Visual(PrimitiveType.Cube, "Tape", package.transform, Vector3.zero, new Vector3(0.15f, 1.01f, 1.01f), tape);

        var pickup = new GameObject("PickupZone") { layer = ZonesLayerIndex, tag = "Package" };
        pickup.transform.SetParent(package.transform, false);
        var sphere = pickup.AddComponent<SphereCollider>();
        sphere.isTrigger = true;
        sphere.radius = PickupRadius / PackageSize;   // the parent is scaled by PackageSize

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(package, PackagePrefabPath);
        Object.DestroyImmediate(package);
        return prefab;
    }

    /// <summary>
    /// The learning robot: a 0.7 x 0.7 m omnidirectional base. ONE box collider (tag Robot, no friction)
    /// on a Rigidbody moved by WarehouseAgent; everything else is collider-free decoration. The collider
    /// floats 5 cm above the floor (Y position is frozen), so the floor never causes friction.
    /// </summary>
    static GameObject BuildRobotPrefab()
    {
        var robot = new GameObject("Robot") { tag = RobotTag };
        var col = robot.AddComponent<BoxCollider>();
        col.center = new Vector3(0f, 0.25f, 0f);
        col.size = new Vector3(0.7f, 0.4f, 0.7f);
        var noFriction = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>($"{MaterialDir}/RobotNoFriction.physicMaterial");
        if (noFriction == null)
        {
            noFriction = new PhysicsMaterial("RobotNoFriction");
            AssetDatabase.CreateAsset(noFriction, $"{MaterialDir}/RobotNoFriction.physicMaterial");
        }
        noFriction.staticFriction = 0f;
        noFriction.dynamicFriction = 0f;
        noFriction.frictionCombine = PhysicsMaterialCombine.Minimum;
        noFriction.bounciness = 0f;
        col.sharedMaterial = noFriction;

        var body = robot.AddComponent<Rigidbody>();
        body.mass = 30f;
        body.useGravity = false;   // it drives on a flat floor; height and tilt are locked
        body.constraints = RigidbodyConstraints.FreezePositionY | RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        AddAgentComponents(robot);

        Material chassis = GetMaterial("RobotChassis", new Color(0.18f, 0.19f, 0.21f), 0.4f, 0.5f);
        Material deck = GetMaterial("RobotDeck", SafetyYellow, 0.1f, 0.5f);
        Material rubber = GetMaterial("RobotRubber", new Color(0.05f, 0.05f, 0.05f), 0f, 0.2f);
        Material eye = GetMaterial("RobotFrontLight", new Color(0.2f, 0.7f, 1f), 0f, 0.8f);
        eye.EnableKeyword("_EMISSION");
        eye.SetColor("_EmissionColor", new Color(0.2f, 0.7f, 1f) * 1.5f);
        Material led = GetMaterial("RobotStatusLed", new Color(0.2f, 1f, 0.3f), 0f, 0.8f);

        Visual(PrimitiveType.Cube, "Chassis", robot.transform, new Vector3(0f, 0.22f, 0f), new Vector3(0.66f, 0.26f, 0.7f), chassis);
        Visual(PrimitiveType.Cube, "Deck", robot.transform, new Vector3(0f, 0.37f, 0f), new Vector3(0.64f, 0.04f, 0.64f), deck);
        Visual(PrimitiveType.Cube, "Bumper", robot.transform, new Vector3(0f, 0.14f, 0.36f), new Vector3(0.7f, 0.08f, 0.04f), rubber);
        Visual(PrimitiveType.Cube, "FrontLight", robot.transform, new Vector3(0f, 0.27f, 0.352f), new Vector3(0.36f, 0.05f, 0.01f), eye);
        Visual(PrimitiveType.Cylinder, "Lidar", robot.transform, new Vector3(0f, 0.42f, 0.18f), new Vector3(0.18f, 0.03f, 0.18f), chassis);
        Visual(PrimitiveType.Sphere, "StatusLed", robot.transform, new Vector3(0f, 0.41f, -0.22f), Vector3.one * 0.07f, led);
        foreach (float x in new[] { -0.34f, 0.34f })
            foreach (float z in new[] { -0.24f, 0.24f })
            {
                var wheel = Visual(PrimitiveType.Cylinder, "Wheel", robot.transform, new Vector3(x, 0.1f, z), new Vector3(0.2f, 0.03f, 0.2f), rubber);
                wheel.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            }

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(robot, RobotPrefabPath);
        Object.DestroyImmediate(robot);
        return prefab;
    }

    /// <summary>
    /// ML-Agents components on the robot (the same components as in the course examples):
    ///   Behavior Parameters: name "WarehouseRobot" (shared by every copy -> one policy),
    ///   5 vector observations + the ray sensor, 3 continuous actions, Default behaviour type
    ///   (trainer when connected, otherwise model, otherwise keyboard heuristic).
    ///   Ray Perception Sensor 3D: 21 rays all around the robot.
    ///   Decision Requester: a new decision every 5 physics steps (10 per second).
    /// </summary>
    static void AddAgentComponents(GameObject robot)
    {
        var agent = robot.AddComponent<WarehouseAgent>();       // also adds BehaviorParameters
        agent.MaxStep = 2000;                                   // 2000 physics steps = 40 seconds

        var bp = robot.GetComponent<BehaviorParameters>();
        bp.BehaviorName = BehaviorName;
        bp.BehaviorType = BehaviorType.Default;
        bp.BrainParameters.VectorObservationSize = 5;           // see WarehouseAgent.CollectObservations
        bp.BrainParameters.NumStackedVectorObservations = 1;
        bp.BrainParameters.ActionSpec = ActionSpec.MakeContinuous(3);   // forward, sideways, turn

        // Each ray reports which of the 4 tags it hit (or nothing) and how far: (4 + 2) x 21 = 126 values.
        var rays = robot.AddComponent<RayPerceptionSensorComponent3D>();
        rays.SensorName = "WarehouseRays";
        rays.DetectableTags = DetectableTags.ToList();
        rays.RaysPerDirection = 10;                             // 2 x 10 + 1 = 21 rays
        rays.MaxRayDegrees = 180f * 20f / 21f;                  // 21 rays evenly spread over 360 degrees
        rays.SphereCastRadius = 0.25f;
        rays.RayLength = 12f;
        rays.RayLayerMask = ~((1 << ZonesLayerIndex) | (1 << 2));   // ignore trigger zones and "Ignore Raycast"
        rays.StartVerticalOffset = 0.3f;                        // at the height of the robot body
        rays.EndVerticalOffset = 0.3f;

        var dr = robot.AddComponent<DecisionRequester>();
        dr.DecisionPeriod = 5;
        dr.TakeActionsBetweenDecisions = true;
    }

    public const string BehaviorName = "WarehouseRobot";

    // ---------- The area ----------

    static GameObject BuildArea(GameObject rackPrefab, GameObject packagePrefab, GameObject robotPrefab)
    {
        var area = new GameObject("WarehouseArea");
        var areaComponent = area.AddComponent<WarehouseArea>();
        areaComponent.startZoneCenter = StartZoneCenter;
        areaComponent.startZoneSize = StartZoneSize - new Vector2(1f, 1f);   // robot centre stays 0.5 m inside the outline

        BuildFloorAndWalls(area.transform);

        // Racks: 2 bands x 3 columns.
        var racks = new GameObject("Racks").transform;
        areaComponent.racks = racks.gameObject;
        racks.SetParent(area.transform, false);
        var rackObjects = new List<GameObject>();
        int rackIndex = 0;
        foreach (float z in RackBandZ)
            foreach (float x in RackColumnX)
            {
                var rack = (GameObject)PrefabUtility.InstantiatePrefab(rackPrefab, racks);
                rack.name = $"Rack_{rackIndex++}";
                rack.transform.localPosition = new Vector3(x, 0f, z);
                rackObjects.Add(rack);
                // Yellow safety outline on the floor around the rack.
                AddSafetyOutline(rack.transform, Vector3.zero, RackLength + 0.6f, RackDepth + 0.6f, SafetyYellow);
            }

        // Package slots: one in front of each long face of each rack (12 total), all in open aisles.
        var slotsRoot = new GameObject("PackageSlots").transform;
        slotsRoot.SetParent(area.transform, false);
        var slots = new List<Transform>();
        foreach (float z in RackBandZ)
            foreach (float x in RackColumnX)
                foreach (float face in new[] { 1f, -1f })
                {
                    var slot = new GameObject($"Slot_{slots.Count:00}").transform;
                    slot.SetParent(slotsRoot, false);
                    slot.localPosition = new Vector3(x, 0f, z + face * (RackDepth / 2f + SlotOffsetFromRackFace));
                    slots.Add(slot);
                }
        areaComponent.packageSlots = slots.ToArray();

        // One package, shown at slot 0 in the editor. WarehouseArea moves it to a random slot every episode.
        var package = (GameObject)PrefabUtility.InstantiatePrefab(packagePrefab, area.transform);
        package.transform.position = slots[0].position + Vector3.up * (PackageSize / 2f);
        areaComponent.package = package.transform;

        // Pallets (obstacles) and the floor spots they can stand on.
        var obstaclesRoot = new GameObject("Obstacles").transform;
        obstaclesRoot.SetParent(area.transform, false);
        var spots = new List<Transform>();
        foreach (Vector3 p in PalletSpots)
        {
            var spot = new GameObject($"PalletSpot_{spots.Count}").transform;
            spot.SetParent(obstaclesRoot, false);
            spot.localPosition = new Vector3(p.x, 0f, p.y);
            spot.localRotation = Quaternion.Euler(0f, p.z, 0f);
            spots.Add(spot);
        }
        var pallets = new List<Transform>();
        for (int i = 0; i < PalletCount; i++)
        {
            Transform pallet = BuildPallet(obstaclesRoot, i);
            pallet.SetPositionAndRotation(spots[i].position, spots[i].rotation);
            pallets.Add(pallet);
        }
        areaComponent.pallets = pallets.ToArray();
        areaComponent.palletSpots = spots.ToArray();

        // Delivery stations A, B, C along the north wall.
        var stationsRoot = new GameObject("DeliveryStations").transform;
        stationsRoot.SetParent(area.transform, false);
        var stations = new List<Transform>();
        for (int i = 0; i < StationX.Length; i++)
            stations.Add(BuildStation(stationsRoot, i));
        areaComponent.stations = stations.ToArray();
        areaComponent.stationPads = stations.Select(st => st.Find("Pad").GetComponent<Renderer>()).ToArray();

        // The robot: one per room, in the start zone facing north. WarehouseAgent randomises its start every episode.
        var robot = (GameObject)PrefabUtility.InstantiatePrefab(robotPrefab, area.transform);
        robot.transform.localPosition = StartZoneCenter;
        robot.transform.localRotation = Quaternion.identity;
        // Tie the agent to THIS area (a reference inside the area prefab, so every copy points to its own area).
        var agentSettings = new SerializedObject(robot.GetComponent<WarehouseAgent>());
        agentSettings.FindProperty("area").objectReferenceValue = areaComponent;
        agentSettings.ApplyModifiedPropertiesWithoutUndo();

        // Start zone: white outline + label on the floor.
        AddSafetyOutline(area.transform, StartZoneCenter, StartZoneSize.x, StartZoneSize.y, MarkingWhite);
        FloorLabel(area.transform, "START", StartZoneCenter + new Vector3(0f, 0f, -0.2f), MarkingWhite, 0.25f);

        return area;
    }

    /// <summary>
    /// A loaded pallet (obstacle): 1.2 x 1.0 m footprint, 1.1 m high, one box collider, tag Obstacle,
    /// so the ray sensor sees it as an obstacle and touching it ends the episode as a collision.
    /// </summary>
    static Transform BuildPallet(Transform parent, int index)
    {
        Vector2 f = PalletSize;
        const float height = 1.1f, baseHeight = 0.14f;
        var pallet = new GameObject($"Pallet_{index}") { tag = "Obstacle" };
        pallet.transform.SetParent(parent, false);
        var col = pallet.AddComponent<BoxCollider>();
        col.center = new Vector3(0f, height / 2f, 0f);
        col.size = new Vector3(f.x, height, f.y);

        Material wood = GetMaterial("PalletWood", new Color(0.55f, 0.40f, 0.24f), 0f, 0.2f);
        Material card = GetMaterial("Cardboard", Cardboard, 0f, 0.1f);
        Material wrap = GetMaterial("StretchWrap", new Color(0.85f, 0.88f, 0.92f), 0f, 0.7f);
        Visual(PrimitiveType.Cube, "Base", pallet.transform, new Vector3(0f, baseHeight / 2f, 0f), new Vector3(f.x, baseHeight, f.y), wood);
        float boxH = (height - baseHeight) / 2f;
        for (int layer = 0; layer < 2; layer++)
            for (int ix = 0; ix < 2; ix++)
                for (int iz = 0; iz < 2; iz++)
                    Visual(PrimitiveType.Cube, "Box", pallet.transform,
                           new Vector3((ix - 0.5f) * f.x / 2f, baseHeight + boxH * (layer + 0.5f), (iz - 0.5f) * f.y / 2f),
                           new Vector3(f.x / 2f - 0.04f, boxH - 0.03f, f.y / 2f - 0.04f), card);
        // Thin wrap band around the load, so pallets look different from the racks' loose boxes.
        Visual(PrimitiveType.Cube, "Wrap", pallet.transform, new Vector3(0f, baseHeight + boxH, 0f),
               new Vector3(f.x + 0.01f, 0.25f, f.y + 0.01f), wrap);
        return pallet.transform;
    }

    static void BuildFloorAndWalls(Transform area)
    {
        var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.name = "Floor";
        floor.transform.SetParent(area, false);
        floor.transform.localPosition = new Vector3(0f, -0.1f, 0f);   // top surface at y = 0
        floor.transform.localScale = new Vector3(Width + 2 * WallThickness, 0.2f, Depth + 2 * WallThickness);
        floor.GetComponent<Renderer>().sharedMaterial = GetMaterial("Concrete", Concrete, 0f, 0.25f);

        Material wallMat = GetMaterial("Wall", WallGrey, 0f, 0.1f);
        var walls = new GameObject("Walls").transform;
        walls.SetParent(area, false);
        float hx = Width / 2f + WallThickness / 2f, hz = Depth / 2f + WallThickness / 2f;
        Wall(walls, "Wall_North", new Vector3(0f, WallHeight / 2f, hz), new Vector3(Width + 2 * WallThickness, WallHeight, WallThickness), wallMat);
        Wall(walls, "Wall_South", new Vector3(0f, WallHeight / 2f, -hz), new Vector3(Width + 2 * WallThickness, WallHeight, WallThickness), wallMat);
        Wall(walls, "Wall_East", new Vector3(hx, WallHeight / 2f, 0f), new Vector3(WallThickness, WallHeight, Depth), wallMat);
        Wall(walls, "Wall_West", new Vector3(-hx, WallHeight / 2f, 0f), new Vector3(WallThickness, WallHeight, Depth), wallMat);

        // Yellow stripe along the bottom of each wall (visual only).
        Material yellow = GetMaterial("SafetyYellow", SafetyYellow, 0f, 0.3f);
        foreach (Transform w in walls)
        {
            Vector3 s = w.localScale;
            Visual(PrimitiveType.Cube, "Kickplate", area, new Vector3(w.localPosition.x, 0.15f, w.localPosition.z),
                   new Vector3(s.x + 0.02f, 0.3f, s.z + 0.02f), yellow);
        }
    }

    static void Wall(Transform parent, string name, Vector3 pos, Vector3 size, Material mat)
    {
        var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
        wall.name = name;
        wall.tag = "Wall";
        wall.transform.SetParent(parent, false);
        wall.transform.localPosition = pos;
        wall.transform.localScale = size;
        wall.GetComponent<Renderer>().sharedMaterial = mat;
    }

    /// <summary>
    /// A delivery station: coloured floor pad, a sign on the wall, and a trigger volume on the
    /// Zones layer with tag Station (WarehouseAgent.OnTriggerEnter checks which station it is).
    /// </summary>
    static Transform BuildStation(Transform parent, int index)
    {
        Color color = StationColors[index];
        var station = new GameObject($"Station_{StationNames[index]}").transform;
        station.SetParent(parent, false);
        station.localPosition = new Vector3(StationX[index], 0f, StationZ);

        Material mat = GetMaterial($"Station_{StationNames[index]}", color, 0f, 0.3f);
        Visual(PrimitiveType.Cube, "Pad", station, new Vector3(0f, 0.01f, 0f), new Vector3(2.5f, 0.02f, 2f), mat);
        AddSafetyOutline(station, Vector3.zero, 2.7f, 2.2f, MarkingWhite);

        // Sign on the north wall: coloured panel with the station letter.
        float wallInnerZ = Depth / 2f - StationZ;  // distance from station centre to wall face
        Visual(PrimitiveType.Cube, "Sign", station, new Vector3(0f, 1.8f, wallInnerZ - 0.03f), new Vector3(1.2f, 0.8f, 0.04f), mat);
        var letter = new GameObject("Letter");
        letter.transform.SetParent(station, false);
        letter.transform.localPosition = new Vector3(0f, 1.8f, wallInnerZ - 0.06f);
        AddText(letter, StationNames[index], Color.white, 0.12f);

        var zone = new GameObject("Zone") { layer = ZonesLayerIndex, tag = StationTag };
        zone.transform.SetParent(station, false);
        var trigger = zone.AddComponent<BoxCollider>();
        trigger.isTrigger = true;
        trigger.center = new Vector3(0f, 0.5f, 0f);
        trigger.size = new Vector3(2.4f, 1f, 1.9f);
        return station;
    }

    // ---------- Floor markings (visual only, no colliders) ----------

    static void AddSafetyOutline(Transform parent, Vector3 center, float sizeX, float sizeZ, Color color)
    {
        Material mat = GetMaterial(color == SafetyYellow ? "SafetyYellow" : "MarkingWhite", color, 0f, 0.3f);
        const float t = 0.08f, h = 0.012f;
        Visual(PrimitiveType.Cube, "Line", parent, center + new Vector3(0f, h / 2f, sizeZ / 2f), new Vector3(sizeX, h, t), mat);
        Visual(PrimitiveType.Cube, "Line", parent, center + new Vector3(0f, h / 2f, -sizeZ / 2f), new Vector3(sizeX, h, t), mat);
        Visual(PrimitiveType.Cube, "Line", parent, center + new Vector3(sizeX / 2f, h / 2f, 0f), new Vector3(t, h, sizeZ), mat);
        Visual(PrimitiveType.Cube, "Line", parent, center + new Vector3(-sizeX / 2f, h / 2f, 0f), new Vector3(t, h, sizeZ), mat);
    }

    static void FloorLabel(Transform parent, string text, Vector3 pos, Color color, float size)
    {
        var label = new GameObject($"Label_{text}");
        label.transform.SetParent(parent, false);
        label.transform.localPosition = pos + Vector3.up * 0.02f;
        label.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);  // lie flat, readable from the south
        AddText(label, text, color, size);
    }

    static void AddText(GameObject go, string text, Color color, float characterSize)
    {
        var tm = go.AddComponent<TextMesh>();
        tm.text = text;
        tm.anchor = TextAnchor.MiddleCenter;
        tm.alignment = TextAlignment.Center;
        tm.characterSize = characterSize;
        tm.fontSize = 64;
        tm.color = color;
        Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        tm.font = font;
        go.GetComponent<MeshRenderer>().sharedMaterial = GetTextMaterial(font);
    }

    // ---------- Scene setup ----------

    static void SetUpCameraAndLight()
    {
        Camera cam = Camera.main;
        cam.transform.position = new Vector3(0f, 19f, -21f);
        cam.transform.rotation = Quaternion.Euler(45f, 0f, 0f);
        cam.fieldOfView = 55f;

        foreach (var light in Object.FindObjectsByType<Light>())
            if (light.type == LightType.Directional)
            {
                light.transform.rotation = Quaternion.Euler(55f, -35f, 0f);
                light.intensity = 1.1f;
                light.shadows = LightShadows.Soft;
            }
    }

    // ---------- Helpers ----------

    /// <summary>Creates a primitive used only for looks: its collider is removed.</summary>
    static GameObject Visual(PrimitiveType type, string name, Transform parent, Vector3 localPos, Vector3 localScale, Material mat)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = localScale;
        go.GetComponent<Renderer>().sharedMaterial = mat;
        return go;
    }

    /// <summary>
    /// The font's default material draws text on top of everything (no depth test), so labels showed
    /// through shelves and walls. Our small TextDepthTested shader uses the font texture with a normal depth test.
    /// </summary>
    static Material GetTextMaterial(Font font)
    {
        const string name = "TextDepthTested";
        if (MaterialCache.TryGetValue(name, out Material cached)) return cached;
        string path = $"{MaterialDir}/{name}.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(Shader.Find("RLWarehouse/TextDepthTested"));
            AssetDatabase.CreateAsset(mat, path);
        }
        mat.mainTexture = font.material.mainTexture;
        EditorUtility.SetDirty(mat);
        MaterialCache[name] = mat;
        return mat;
    }

    /// <summary>Loads or creates a Standard-shader material asset (so scenes and prefabs can reference it).</summary>
    static Material GetMaterial(string name, Color color, float metallic, float smoothness)
    {
        if (MaterialCache.TryGetValue(name, out Material cached)) return cached;
        string path = $"{MaterialDir}/{name}.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(Shader.Find("Standard"));
            AssetDatabase.CreateAsset(mat, path);
        }
        mat.color = color;
        mat.SetFloat("_Metallic", metallic);
        mat.SetFloat("_Glossiness", smoothness);
        EditorUtility.SetDirty(mat);
        MaterialCache[name] = mat;
        return mat;
    }
}
