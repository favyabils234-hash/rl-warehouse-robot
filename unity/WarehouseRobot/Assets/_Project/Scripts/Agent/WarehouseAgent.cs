using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Sensors;
using UnityEngine;

// The warehouse robot. Same structure as MyAgent.cs in the course example "10-Continuous":
// OnEpisodeBegin, CollectObservations, OnActionReceived, Heuristic and the collision/trigger functions.
// Obstacles are seen with a RayPerceptionSensor3D on the same GameObject, as in "08 - RayPerceptionSensor".
//
// Task: drive to the package, collect it, deliver it to the assigned station (A, B or C).
public class WarehouseAgent : Agent
{
    // Top speeds (like "speed" in the course's MyAgent)
    public float moveSpeed = 2.5f;     // m/s forward/backward
    public float strafeSpeed = 1.5f;   // m/s sideways
    public float turnSpeed = 120f;     // degrees per second

    // The warehouse this robot belongs to (every copy of the warehouse has its own robot)
    public WarehouseArea area;

    Rigidbody rb;
    bool carrying;          // false: go to the package, true: go to the station
    float lastDistance;     // distance to the goal at the previous step
    bool episodeRecorded;   // has this episode's result been sent to TensorBoard?

    // Where the robot has to go now
    public Transform Goal => carrying ? area.TargetStation : area.package;
    public bool IsCarrying => carrying;

    // Counters read by the evaluation script (not needed for training)
    [System.NonSerialized] public int episodes, successes, collisions;

    public override void Initialize()
    {
        rb = GetComponent<Rigidbody>();
    }

    // Called at the start of every episode: reset the robot and randomise the warehouse.
    public override void OnEpisodeBegin()
    {
        if (!episodeRecorded && CompletedEpisodes > 0) Record(false, false);   // the last episode ran out of time
        episodeRecorded = false;

        // Racks on/off and number of pallets come from the YAML curriculum (default: racks and all pallets)
        var parameters = Academy.Instance.EnvironmentParameters;
        bool racks = parameters.GetWithDefault("racks", 1f) > 0.5f;
        int pallets = (int)parameters.GetWithDefault("pallets", area.pallets.Length);
        area.ResetArea(racks, pallets);

        // Random start position and heading inside the start zone
        transform.localPosition = area.RandomStartPosition();
        transform.localRotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
        rb.position = transform.position;
        rb.rotation = transform.rotation;
        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;

        carrying = false;
        lastDistance = DistanceToGoal();
    }

    // The "eyes" of the agent. The ray sensor adds the obstacle information by itself;
    // here we add 5 numbers about the task.
    public override void CollectObservations(VectorSensor sensor)
    {
        // Am I carrying the package?
        sensor.AddObservation(carrying ? 1f : 0f);

        // Where is my goal, seen from the robot (x = right, z = forward), divided by the room size
        Vector3 toGoal = transform.InverseTransformDirection(Goal.position - transform.position);
        sensor.AddObservation(toGoal.x / 30f);
        sensor.AddObservation(toGoal.z / 30f);

        // My own speed (sideways, forward), between -1 and 1
        Vector3 velocity = transform.InverseTransformDirection(rb.linearVelocity);
        sensor.AddObservation(velocity.x / strafeSpeed);
        sensor.AddObservation(velocity.z / moveSpeed);
    }

    // Executes the 3 continuous actions, each in [-1, 1]
    public override void OnActionReceived(ActionBuffers actions)
    {
        var actionTaken = actions.ContinuousActions;
        float forward = actionTaken[0];
        float strafe = actionTaken[1];
        float turn = actionTaken[2];

        // Move with the Rigidbody, so shelves, walls and pallets really stop the robot
        Vector3 move = transform.forward * forward * moveSpeed + transform.right * strafe * strafeSpeed;
        rb.linearVelocity = new Vector3(move.x, 0f, move.z);
        rb.angularVelocity = new Vector3(0f, turn * turnSpeed * Mathf.Deg2Rad, 0f);

        // Small penalty every step (like AddReward(-0.01f) in the course): -1 in total over a full episode
        AddReward(-1f / MaxStep);

        // Small reward for getting closer to the goal (and a penalty for moving away)
        float distance = DistanceToGoal();
        AddReward(0.02f * (lastDistance - distance));
        lastDistance = distance;
    }

    // Keyboard control for testing: W/S forward/back, A/D sideways, Q/E turn
    public override void Heuristic(in ActionBuffers actionsOut)
    {
        var actions = actionsOut.ContinuousActions;
        actions[0] = Input.GetAxisRaw("Vertical");
        actions[1] = Input.GetAxisRaw("Horizontal");
        actions[2] = (Input.GetKey(KeyCode.E) ? 1f : 0f) - (Input.GetKey(KeyCode.Q) ? 1f : 0f);
    }

    // Hitting a wall, a shelf or a pallet: penalty and the episode ends (as with the wall in the course)
    private void OnCollisionEnter(Collision collision)
    {
        if (StepCount == 0) return;   // contact left over from the previous episode
        string tag = collision.collider.tag;
        if (tag == "Wall" || tag == "Shelf" || tag == "Obstacle")
        {
            AddReward(-1f);
            Record(false, true);
            EndEpisode();
        }
    }

    // Driving into the package collects it; driving into the right station delivers it
    private void OnTriggerEnter(Collider other)
    {
        if (StepCount == 0) return;
        if (!carrying && other.CompareTag("Package"))
        {
            carrying = true;
            AddReward(1f);
            area.AttachPackage(transform);
            lastDistance = DistanceToGoal();   // the goal is now the station
        }
        else if (carrying && other.CompareTag("Station"))
        {
            if (other.transform.parent == area.TargetStation)
            {
                AddReward(2f);
                Record(true, false);
                EndEpisode();
            }
            else
            {
                AddReward(-0.2f);   // wrong station
            }
        }
    }

    float DistanceToGoal()
    {
        Vector3 d = Goal.position - transform.position;
        d.y = 0f;
        return d.magnitude;
    }

    // Sends the result of the episode to TensorBoard (graphs Warehouse/Success and Warehouse/Collision)
    void Record(bool success, bool collision)
    {
        if (episodeRecorded) return;
        episodeRecorded = true;
        Academy.Instance.StatsRecorder.Add("Warehouse/Success", success ? 1f : 0f);
        Academy.Instance.StatsRecorder.Add("Warehouse/Collision", collision ? 1f : 0f);
        episodes++;
        if (success) successes++;
        if (collision) collisions++;
    }
}
