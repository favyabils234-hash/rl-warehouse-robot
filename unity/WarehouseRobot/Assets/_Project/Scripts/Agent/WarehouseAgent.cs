using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Sensors;
using UnityEngine;

/// <summary>
/// The ML-Agents agent of the warehouse robot. It connects the PPO policy to the robot body:
///   policy's 3 continuous actions  ->  RobotMover.SetCommand(forward, strafe, turn)
///
/// Stage 3 scope (integration only):
///   - Actions: complete (3 continuous, 0 discrete).
///   - Observations: 3 proprioceptive values (own velocity and turn rate). The ray sensor and the
///     goal observations are added in Stage 4, which changes the observation size.
///   - Episodes: a provisional step limit and a fixed reset to the area's start zone. Randomised
///     starts, package/station assignment and rewards are Stage 5. This stage gives NO rewards,
///     so nothing meaningful can be learned yet.
///
/// Every robot in every area carries one WarehouseAgent with the same Behavior Name
/// ("WarehouseRobot"), so all of them feed one shared policy. Each agent only ever touches its
/// own robot and its own WarehouseArea.
/// </summary>
[RequireComponent(typeof(RobotMover))]
public class WarehouseAgent : Agent
{
    public const string BehaviorNameValue = "WarehouseRobot";
    public const int ObservationSize = 3;
    public const int ContinuousActionCount = 3;
    public const int ProvisionalMaxStep = 2000;   // physics steps = 40 s; revisited with rewards in Stage 5

    [Tooltip("The area this robot belongs to. Set by WarehouseBuilder; found from the parent if empty.")]
    [SerializeField] WarehouseArea area;

    RobotMover mover;
    Rigidbody body;
    Vector3 lastPosition;
    float pathLength;   // metres driven in the current episode (diagnostic statistic)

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
    }

    public override void CollectObservations(VectorSensor sensor)
    {
        // Own motion, in the robot's frame, scaled to about [-1, 1].
        Vector3 v = mover.LocalVelocity;
        sensor.AddObservation(v.x / mover.maxStrafeSpeed);    // sideways speed
        sensor.AddObservation(v.z / mover.maxForwardSpeed);   // forward speed
        sensor.AddObservation(mover.TurnRate / mover.maxTurnSpeed);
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
