using UnityEngine;

/// <summary>
/// Marks a trigger volume that matters for the task:
///   Pickup  : the sphere around this area's package. Driving into it collects the package.
///   Station : the volume over delivery station A, B or C. Driving into the ASSIGNED one while
///             carrying the package delivers it; another one while carrying is a wrong delivery.
///
/// The zone only describes itself. The reaction (rewards, ending the episode) is in
/// <see cref="WarehouseAgent"/>, which receives the trigger event because the robot carries the
/// Rigidbody. Zones live on the Zones layer, so the ray sensor ignores them (Stage 4).
/// </summary>
[RequireComponent(typeof(Collider))]
public class TaskZone : MonoBehaviour
{
    public enum Kind { Pickup, Station }

    public Kind kind;
    [Tooltip("0 = A, 1 = B, 2 = C. Only used when kind = Station.")]
    public int stationIndex = -1;
    [Tooltip("The area this zone belongs to. Set by WarehouseBuilder; found from the parent if empty.")]
    public WarehouseArea area;

    void Awake()
    {
        if (area == null) area = GetComponentInParent<WarehouseArea>();
    }
}
