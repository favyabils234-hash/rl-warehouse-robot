using UnityEngine;

/// <summary>
/// Describes ONE warehouse training area: its size and the named places the task uses
/// (package slots, delivery stations, robot start zone).
///
/// Stage 1 scope: data and Scene-view gizmos only. Resetting the area at the start of each
/// episode (choosing a package slot, a station, a start pose) is added in Stage 5, and
/// obstacles / layouts / patrol robots in Stages 8–9.
///
/// Every copy of the area made by <see cref="AreaGridSpawner"/> has its own WarehouseArea,
/// which is what makes the copies independent training environments.
/// </summary>
public class WarehouseArea : MonoBehaviour
{
    [Tooltip("Inside size of the walled room in metres (x = width, y = depth along z).")]
    public Vector2 interiorSize = new Vector2(24f, 18f);

    [Tooltip("Floor positions in front of shelf faces where a package can be placed.")]
    public Transform[] packageSlots;

    [Tooltip("This area's package (tag Package). Stage 5 moves it to a random slot each episode.")]
    public Transform package;

    [Tooltip("Delivery stations A, B, C (each has a trigger on the Zones layer).")]
    public Transform[] deliveryStations;

    [Tooltip("Centre of the robot start zone, in this area's local coordinates.")]
    public Vector3 startZoneCenter = new Vector3(0f, 0f, -7f);

    [Tooltip("Size of the start zone in metres (x = width, y = depth along z).")]
    public Vector2 startZoneSize = new Vector2(10f, 2.5f);

    /// <summary>World-space centre of the start zone (follows the area when it is copied/moved).</summary>
    public Vector3 StartZoneWorldCenter => transform.TransformPoint(startZoneCenter);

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
