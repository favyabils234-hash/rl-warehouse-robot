using UnityEngine;

// One warehouse room. At the start of every episode it randomises the task, like Spawner.cs in the
// course example "08 - RayPerceptionSensor" randomises where the balls appear:
//   - the package goes to a random one of 12 shelf slots,
//   - a random delivery station (A, B or C) is assigned,
//   - a random set of pallets (obstacles) is placed on predefined floor spots,
//   - the racks are shown or hidden (curriculum: the first lesson is an open room).
// The training scene holds several copies of this room, which all train at the same time.
public class WarehouseArea : MonoBehaviour
{
    public GameObject racks;             // parent of the 6 shelf racks
    public Transform package;            // the package to collect
    public Transform[] packageSlots;     // 12 places in front of the shelves
    public Transform[] stations;         // delivery stations A, B, C
    public Renderer[] stationPads;       // their floor pads (the assigned one is shown bright)
    public Transform[] pallets;          // the pallets (tag "Obstacle")
    public Transform[] palletSpots;      // floor spots a pallet can stand on (none of them blocks every route)
    public Vector3 startZoneCenter = new Vector3(0f, 0f, -7f);
    public Vector2 startZoneSize = new Vector2(9f, 1.5f);   // area where the robot's centre can start

    public int targetStation;            // 0 = A, 1 = B, 2 = C
    public Transform TargetStation => stations[targetStation];

    public void ResetArea(bool showRacks, int palletCount)
    {
        racks.SetActive(showRacks);

        // 1. Package back on a random shelf slot
        package.SetParent(transform);
        Transform slot = packageSlots[Random.Range(0, packageSlots.Length)];
        package.position = slot.position + Vector3.up * 0.225f;
        package.rotation = transform.rotation;
        foreach (var c in package.GetComponentsInChildren<Collider>()) c.enabled = true;

        // 2. Random delivery station; only the assigned station's coloured pad is shown
        targetStation = Random.Range(0, stations.Length);
        for (int i = 0; i < stationPads.Length; i++)
            stationPads[i].enabled = i == targetStation;

        // 3. Pallets: choose palletCount different spots at random
        int[] order = RandomOrder(palletSpots.Length);
        for (int i = 0; i < pallets.Length; i++)
        {
            bool used = i < palletCount;
            pallets[i].gameObject.SetActive(used);
            if (used) pallets[i].SetPositionAndRotation(palletSpots[order[i]].position, palletSpots[order[i]].rotation);
        }
    }

    // A random point in the start zone (local coordinates of this room)
    public Vector3 RandomStartPosition()
    {
        float x = Random.Range(-startZoneSize.x / 2f, startZoneSize.x / 2f);
        float z = Random.Range(-startZoneSize.y / 2f, startZoneSize.y / 2f);
        return startZoneCenter + new Vector3(x, 0f, z);
    }

    // The robot picked the package up: it rides on top of the robot
    public void AttachPackage(Transform robot)
    {
        foreach (var c in package.GetComponentsInChildren<Collider>()) c.enabled = false;
        package.SetParent(robot);
        package.localPosition = new Vector3(0f, 0.68f, 0f);
        package.localRotation = Quaternion.identity;
    }

    // Shuffled list 0..n-1 (Fisher-Yates)
    static int[] RandomOrder(int n)
    {
        int[] a = new int[n];
        for (int i = 0; i < n; i++) a[i] = i;
        for (int i = n - 1; i > 0; i--)
        {
            int j = Random.Range(0, i + 1);
            (a[i], a[j]) = (a[j], a[i]);
        }
        return a;
    }
}
