using Unity.MLAgents;
using UnityEngine;

/// <summary>
/// Creates N independent copies of a training area, laid out on a flat grid.
///
/// Where N comes from:
///   - When the Python trainer is connected, N = Academy.Instance.NumAreas, which is the
///     value of the trainer's --num-areas command-line flag (sent to Unity in the handshake).
///   - Otherwise (pressing Play without a trainer, or running a trained model), N = fallbackNumAreas.
///
/// Why not ML-Agents' built-in TrainingAreaReplicator? It reads the same value, but it stacks
/// areas in a 3D cube (some areas float above others) and, by default, only runs in builds.
/// This spawner keeps every area on the ground in rows, in both the Editor and builds.
///
/// Every copy is a full, independent environment: its own agent, objects and episode resets.
/// All agents share one Behavior Name, so they all feed experience into ONE shared policy.
/// </summary>
[DefaultExecutionOrder(-100)] // run before the agents' own Awake/OnEnable
public class AreaGridSpawner : MonoBehaviour
{
    [Tooltip("The training area that already exists in the scene. It counts as area 0.")]
    public GameObject baseArea;

    [Tooltip("How many areas to create when no trainer is connected.")]
    [Min(1)] public int fallbackNumAreas = 1;

    [Tooltip("Distance between area centres in metres. Must be larger than an area plus the sensor range.")]
    public float spacing = 50f;

    [Tooltip("Areas per row before starting a new row.")]
    [Min(1)] public int columns = 4;

    /// <summary>How many areas exist after Awake (including the base area).</summary>
    public int NumAreas { get; private set; }

    void Awake()
    {
        // Touching Academy.Instance starts ML-Agents and, if a trainer is waiting, connects to it.
        bool trainerConnected = Academy.Instance.IsCommunicatorOn;
        NumAreas = trainerConnected
            ? Mathf.Max(1, Academy.Instance.NumAreas)
            : Mathf.Max(1, fallbackNumAreas);

        string baseName = baseArea.name;
        for (int i = 1; i < NumAreas; i++)
        {
            int col = i % columns;
            int row = i / columns;
            Vector3 position = baseArea.transform.position + new Vector3(col * spacing, 0f, row * spacing);
            GameObject copy = Instantiate(baseArea, position, baseArea.transform.rotation, baseArea.transform.parent);
            copy.name = $"{baseName}_{i}";
        }
        baseArea.name = $"{baseName}_0";

        Debug.Log($"[AreaGridSpawner] trainerConnected={trainerConnected} numAreas={NumAreas}");
        // Also visible in TensorBoard, as proof of how many areas were running.
        Academy.Instance.StatsRecorder.Add("Areas/Count", NumAreas, StatAggregationMethod.MostRecent);
    }
}
