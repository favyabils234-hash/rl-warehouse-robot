using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Sensors;
using UnityEngine;

/// <summary>
/// The ML-Agents agent of the warehouse robot. It connects the PPO policy to the robot body:
///   policy's 3 continuous actions  ->  RobotMover.SetCommand(forward, strafe, turn)
///
/// Observations (Stage 4, final size):
///   - Ray sensor (RayPerceptionSensorComponent3D on the same object, configured by WarehouseBuilder):
///     21 rays x (5 tags + 2) x 2 stacked frames = 294 values. This is how the robot perceives walls,
///     shelves, obstacles, patrol robots and packages. It gets no map and no route.
///   - 8 vector values from CollectObservations (below): task phase, where the current goal is,
///     own motion and time left. Total network input: 302 values.
///
/// Still provisional (Stage 5): the episode reset is a fixed start pose, the goal is always the
/// package (the carrying flag is never set yet), and there are NO rewards, so nothing meaningful
/// can be learned yet.
///
/// Every robot in every area carries one WarehouseAgent with the same Behavior Name
/// ("WarehouseRobot"), so all of them feed one shared policy. Each agent only ever touches its
/// own robot and its own WarehouseArea.
/// </summary>
[RequireComponent(typeof(RobotMover))]
public class WarehouseAgent : Agent
{
    public const string BehaviorNameValue = "WarehouseRobot";
    public const int ObservationSize = 8;          // vector observations (the ray sensor adds 294 more)
    public const float GoalDistanceScale = 30f;    // room diagonal sqrt(24^2 + 18^2) = 30 m -> distance in [0, 1]
    public const int ContinuousActionCount = 3;
    public const int ProvisionalMaxStep = 2000;   // physics steps = 40 s; revisited with rewards in Stage 5

    [Tooltip("The area this robot belongs to. Set by WarehouseBuilder; found from the parent if empty.")]
    [SerializeField] WarehouseArea area;

    RobotMover mover;
    Rigidbody body;
    Vector3 lastPosition;
    float pathLength;   // metres driven in the current episode (diagnostic statistic)
    bool isCarrying;    // task phase: false = go to the package, true = go to the station. Set by the pickup logic in Stage 5.

    /// <summary>True once the package has been collected (always false until Stage 5 adds pickup).</summary>
    public bool IsCarrying => isCarrying;

    /// <summary>Where the robot should currently go: its area's package (Stage 5 switches to the assigned station after pickup).</summary>
    public Transform CurrentGoal => area.package;

    /// <summary>The WarehouseArea this agent belongs to.</summary>
    public WarehouseArea Area => area;

    public override void Initialize()
    {
        mover = GetComponent<RobotMover>();
        body = GetComponent<Rigidbody>();
        if (area == null) area = GetComponentInParent<WarehouseArea>();
        if (area == null) Debug.LogError($"[WarehouseAgent] {name} is not inside a WarehouseArea.", this);
    }

    public override void OnEpisodeBegin()
    {
        // Statistic for the episode that just ended (by step limit or EndEpisode). Shows in
        // TensorBoard as Robot/PathLength and proves that trainer actions really move the robots.
        if (CompletedEpisodes > 0) Academy.Instance.StatsRecorder.Add("Robot/PathLength", pathLength);

        // Provisional reset: the start zone centre of THIS area, facing the area's north.
        // Stage 5 replaces this with a random, validated start pose.
        Vector3 start = area.StartZoneWorldCenter;
        Quaternion facing = area.transform.rotation;
        mover.ResetMotion();
        body.position = start;
        body.rotation = facing;
        transform.SetPositionAndRotation(start, facing);
        lastPosition = start;
        pathLength = 0f;
        isCarrying = false;
    }

    /// <summary>
    /// The 8 vector observations, all scaled to [-1, 1] or [0, 1]:
    ///   [0]    carrying flag (0 / 1)                      -> which phase of the task
    ///   [1..2] direction to the current goal, robot frame -> (right, forward) unit vector
    ///   [3]    distance to the current goal / 30 m
    ///   [4..5] own velocity, robot frame                  -> (sideways / 1.5, forward / 2.5)
    ///   [6]    own turn rate / 120 deg/s
    ///   [7]    fraction of the episode remaining          -> 1 at the start, 0 at the step limit
    /// The goal position stands for the warehouse system telling the robot where its job is.
    /// HOW to get there around shelves and robots must come from the ray sensor.
    /// </summary>
    public override void CollectObservations(VectorSensor sensor)
    {
        sensor.AddObservation(isCarrying ? 1f : 0f);

        Vector3 toGoal = transform.InverseTransformDirection(CurrentGoal.position - transform.position);
        toGoal.y = 0f;
        float distance = toGoal.magnitude;
        Vector3 direction = distance > 1e-4f ? toGoal / distance : Vector3.zero;
        sensor.AddObservation(direction.x);
        sensor.AddObservation(direction.z);
        sensor.AddObservation(Mathf.Clamp01(distance / GoalDistanceScale));

        Vector3 v = mover.LocalVelocity;
        sensor.AddObservation(v.x / mover.maxStrafeSpeed);
        sensor.AddObservation(v.z / mover.maxForwardSpeed);
        sensor.AddObservation(mover.TurnRate / mover.maxTurnSpeed);

        sensor.AddObservation(MaxStep > 0 ? 1f - (float)StepCount / MaxStep : 1f);
    }

    public override void OnActionReceived(ActionBuffers actions)
    {
        ActionSegment<float> a = actions.ContinuousActions;   // each in [-1, 1] (clipped by ML-Agents)
        mover.SetCommand(a[0], a[1], a[2]);                   // forward, strafe, turn

        Vector3 p = body.position;
        pathLength += Vector3.Distance(p, lastPosition);
        lastPosition = p;
    }

    /// <summary>Keyboard control when no trainer and no model: W/S forward/back, D/A strafe, E/Q turn.</summary>
    public override void Heuristic(in ActionBuffers actionsOut)
    {
        ActionSegment<float> a = actionsOut.ContinuousActions;
        a[0] = Key(KeyCode.W) - Key(KeyCode.S);
        a[1] = Key(KeyCode.D) - Key(KeyCode.A);
        a[2] = Key(KeyCode.E) - Key(KeyCode.Q);
    }

    static float Key(KeyCode k) => Input.GetKey(k) ? 1f : 0f;
}
