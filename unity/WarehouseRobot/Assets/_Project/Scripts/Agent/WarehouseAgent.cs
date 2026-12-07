using System;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Sensors;
using UnityEngine;

/// <summary>
/// The ML-Agents agent of the warehouse robot. It connects the PPO policy to the robot body and
/// defines the task:
///   policy's 3 continuous actions  ->  RobotMover.SetCommand(forward, strafe, turn)
///
/// Observations (Stage 4): 21-ray sensor (294 values, configured by WarehouseBuilder) + 8 vector
/// values (below) = 302 inputs.
///
/// Task and rewards (Stage 5), all values in <see cref="WarehouseRewards"/>:
///   1. Episode start: the area draws a random task (start pose, package slot, station) for the
///      current curriculum level and the robot is placed in its start zone.
///   2. Phase 1, goal = package: driving into the package's pickup zone gives +1 once, the package
///      rides on the robot and the carrying flag switches on (level 0 ends here as a success).
///   3. Phase 2, goal = assigned station: entering it gives +2 and ends the episode (success).
///      Entering another station while carrying gives -0.2.
///   Every step: progress shaping 0.02 x (previous - current distance to the current goal) and a
///   time penalty of -1/MaxStep. Collision -0.5, no progress -0.5, leaving the room -1 end the
///   episode as failures; MaxStep ends it as a timeout.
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
    public const int ProvisionalMaxStep = 2000;    // physics steps = 40 s; checked against the routes in Stage 5, tuned with training in Stage 7
    public const string LevelParameter = "level";  // curriculum environment parameter (YAML environment_parameters)
    public const int DefaultLevel = 4;             // without a curriculum: the full task (capped at the highest implemented level)
    static readonly Vector3 CarryPosition = new Vector3(0f, 0.68f, 0.06f);   // package on top of the robot

    [Tooltip("The area this robot belongs to. Set by WarehouseBuilder; found from the parent if empty.")]
    [SerializeField] WarehouseArea area;

    /// <summary>
    /// Test / evaluation hook: when set, called at every episode start INSTEAD of drawing a random
    /// task (fixed scenarios for tests and the Stage 10 evaluation). Not used in training.
    /// </summary>
    [NonSerialized] public Func<WarehouseAgent, WarehouseArea.EpisodeTask> TaskSource;

    /// <summary>
    /// Test hook: when set, Heuristic() returns this scripted (forward, strafe, turn) command instead
    /// of the keyboard. Used by the exploit tests. Not used in training.
    /// </summary>
    [NonSerialized] public Func<WarehouseAgent, Vector3> ScriptedPolicy;

    RobotMover mover;
    Rigidbody body;
    Renderer statusLed;
    MaterialPropertyBlock ledBlock;
    static readonly Color LedIdle = new Color(0.2f, 1f, 0.3f), LedCarrying = new Color(1f, 0.55f, 0.05f);
    static bool levelCapLogged;

    // ---- Episode state ----
    bool isCarrying;          // task phase: false = go to the package, true = go to the station
    bool episodeActive;
    EpisodeOutcome outcome;
    float episodeStartFixedTime;
    int lastProcessedStep;    // StepCount when the per-step rewards were last applied
    float previousDistance;   // distance to the current goal at the last step (progress shaping)
    float phaseStartDistance; // distance at the start of the current goal phase (telescoping check)
    float bestDistance;       // best distance to the current goal in this phase (no-progress rule)
    int lastProgressStep;
    Vector3 lastPosition;
    EpisodeSummary current;   // reward components and counters of the running episode

    /// <summary>True once the package has been collected in this episode.</summary>
    public bool IsCarrying => isCarrying;

    /// <summary>Where the robot should go now: its area's package, then (after pickup) the assigned station.</summary>
    public Transform CurrentGoal => isCarrying && area.AssignedStationTransform != null ? area.AssignedStationTransform : area.package;

    /// <summary>The WarehouseArea this agent belongs to.</summary>
    public WarehouseArea Area => area;

    /// <summary>Running totals of the current episode (rewards by component, counters).</summary>
    public EpisodeSummary CurrentEpisode => current;

    /// <summary>Counts episode starts (unlike CompletedEpisodes it also counts interrupted episodes).</summary>
    public int EpisodeIndex { get; private set; }

    /// <summary>The summary of the last finished episode.</summary>
    public EpisodeSummary LastEpisode { get; private set; }

    public override void Initialize()
    {
        mover = GetComponent<RobotMover>();
        body = GetComponent<Rigidbody>();
        if (area == null) area = GetComponentInParent<WarehouseArea>();
        if (area == null) Debug.LogError($"[WarehouseAgent] {name} is not inside a WarehouseArea.", this);
        Transform led = transform.Find("StatusLed");
        if (led != null) statusLed = led.GetComponent<Renderer>();
        ledBlock = new MaterialPropertyBlock();
    }

    public override void OnEpisodeBegin()
    {
        FinishEpisode();
        EpisodeIndex++;

        WarehouseArea.EpisodeTask task = TaskSource != null ? TaskSource(this) : area.SampleTask(ResolveLevel());
        area.ApplyTask(task);

        Vector3 start = area.transform.TransformPoint(task.startLocal);
        Quaternion facing = area.transform.rotation * Quaternion.Euler(0f, task.startYaw, 0f);
        mover.ResetMotion();
        body.position = start;
        body.rotation = facing;
        transform.SetPositionAndRotation(start, facing);
        lastPosition = start;

        isCarrying = false;
        SetLed(LedIdle);
        outcome = EpisodeOutcome.None;
        episodeActive = true;
        episodeStartFixedTime = Time.fixedTime;
        lastProcessedStep = 0;
        StartGoalPhase(0);
        current = new EpisodeSummary
        {
            areaName = area.name, level = task.level, packageSlot = task.packageSlot, station = task.station,
            layout = task.layout, obstacleCount = task.obstacles?.Length ?? 0,
            startLocal = task.startLocal, startYaw = task.startYaw,
        };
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

    /// <summary>
    /// Runs every physics step (the Decision Requester repeats the last action between decisions):
    /// applies the command, then the per-step rewards and the no-progress and out-of-bounds rules.
    /// </summary>
    public override void OnActionReceived(ActionBuffers actions)
    {
        ActionSegment<float> a = actions.ContinuousActions;   // each in [-1, 1] (clipped by ML-Agents)
        mover.SetCommand(a[0], a[1], a[2]);                   // forward, strafe, turn

        Vector3 p = body.position;
        current.pathLength += Vector3.Distance(p, lastPosition);
        lastPosition = p;
        if (!episodeActive) return;

        // Time penalty for every step since the last call (normally exactly 1).
        int now = StepCount;
        int elapsed = now - lastProcessedStep;
        lastProcessedStep = now;
        current.steps = now;
        if (elapsed > 0 && MaxStep > 0) Give(-WarehouseRewards.TimePenaltyTotal * elapsed / MaxStep, ref current.timeReward);

        // Progress shaping towards the current goal.
        float d = GoalDistance();
        Give(WarehouseRewards.ShapingPerMetre * (previousDistance - d), ref current.shapingReward);
        previousDistance = d;

        // No progress: the best distance must improve by 0.5 m at least every 300 steps.
        if (bestDistance - d >= WarehouseRewards.NoProgressDistance) { bestDistance = d; lastProgressStep = now; }
        else if (now - lastProgressStep >= WarehouseRewards.NoProgressSteps) { End(EpisodeOutcome.NoProgress, WarehouseRewards.NoProgress); return; }

        // Safety check: the walls should make this impossible.
        if (!area.Contains(p, WarehouseRewards.OutOfBoundsMargin)) End(EpisodeOutcome.OutOfBounds, WarehouseRewards.OutOfBounds);
    }

    /// <summary>Keyboard control when no trainer and no model: W/S forward/back, D/A strafe, E/Q turn.</summary>
    public override void Heuristic(in ActionBuffers actionsOut)
    {
        ActionSegment<float> a = actionsOut.ContinuousActions;
        if (ScriptedPolicy != null)
        {
            Vector3 c = ScriptedPolicy(this);
            a[0] = c.x; a[1] = c.y; a[2] = c.z;
            return;
        }
        a[0] = Key(KeyCode.W) - Key(KeyCode.S);
        a[1] = Key(KeyCode.D) - Key(KeyCode.A);
        a[2] = Key(KeyCode.E) - Key(KeyCode.Q);
    }

    // ---------------------------------------------------------------- task events

    void OnTriggerEnter(Collider other)
    {
        var zone = other.GetComponent<TaskZone>();
        if (zone != null) NotifyZoneEntered(zone);
    }

    void OnCollisionEnter(Collision collision)
    {
        if (!AcceptsEvents) return;
        foreach (string tag in WarehouseRewards.CollisionTags)
            if (collision.collider.CompareTag(tag)) { End(EpisodeOutcome.Collision, WarehouseRewards.Collision); return; }
    }

    /// <summary>Reaction to entering a task zone (called by the physics trigger; public so tests can repeat an event).</summary>
    public void NotifyZoneEntered(TaskZone zone)
    {
        if (!AcceptsEvents || zone.area != area) return;
        if (zone.kind == TaskZone.Kind.Pickup)
        {
            if (isCarrying) { current.duplicatePickupEvents++; return; }   // the pickup reward is given once only
            Give(WarehouseRewards.Pickup, ref current.pickupReward);
            current.pickups++;
            isCarrying = true;
            area.AttachPackage(transform, CarryPosition);
            SetLed(LedCarrying);
            if (area.AssignedStation < 0) { End(EpisodeOutcome.PickedUp, 0f); return; }   // level 0: collecting is the whole task
            StartGoalPhase(StepCount);
        }
        else if (isCarrying)
        {
            if (zone.stationIndex == area.AssignedStation) End(EpisodeOutcome.Delivered, WarehouseRewards.Delivery);
            else { Give(WarehouseRewards.WrongStation, ref current.wrongStationReward); current.wrongStationVisits++; }
        }
        // A station entered without the package: nothing happens.
    }

    // Events in the same physics step as a reset belong to the previous episode's last contact; ignore them.
    bool AcceptsEvents => episodeActive && Time.fixedTime > episodeStartFixedTime;

    // ---------------------------------------------------------------- helpers

    void StartGoalPhase(int step)
    {
        if (step > 0) current.shapingTelescoped += WarehouseRewards.ShapingPerMetre * (phaseStartDistance - previousDistance);
        float d = GoalDistance();
        previousDistance = phaseStartDistance = bestDistance = d;
        lastProgressStep = step;
    }

    float GoalDistance()
    {
        Vector3 v = CurrentGoal.position - body.position;
        v.y = 0f;
        return v.magnitude;
    }

    void Give(float reward, ref float component)
    {
        AddReward(reward);
        current.episodeReturn += reward;
        component += reward;
    }

    void End(EpisodeOutcome how, float reward)
    {
        if (!episodeActive || outcome != EpisodeOutcome.None) return;
        if (how == EpisodeOutcome.Delivered) Give(reward, ref current.deliveryReward);
        else if (reward != 0f) Give(reward, ref current.terminalPenalty);
        outcome = how;
        EndEpisode();   // -> OnEpisodeBegin -> FinishEpisode records this outcome
    }

    /// <summary>Closes the running episode: works out how it ended and records its statistics.</summary>
    void FinishEpisode()
    {
        if (!episodeActive) return;
        episodeActive = false;
        if (outcome == EpisodeOutcome.None)
            outcome = MaxStep > 0 && lastProcessedStep >= MaxStep ? EpisodeOutcome.Timeout : EpisodeOutcome.Interrupted;
        current.outcome = outcome;
        current.shapingTelescoped += WarehouseRewards.ShapingPerMetre * (phaseStartDistance - previousDistance);
        LastEpisode = current;
        WarehouseStats.Record(current);
    }

    int ResolveLevel()
    {
        float raw = Academy.Instance.EnvironmentParameters.GetWithDefault(LevelParameter, DefaultLevel);
        int level = Mathf.Clamp(Mathf.RoundToInt(raw), 0, 4);
        if (level > WarehouseArea.HighestImplementedLevel)
        {
            if (!levelCapLogged)
                Debug.Log($"[WarehouseAgent] level {level} requested; levels above {WarehouseArea.HighestImplementedLevel} are added in Stages 8-9, using level {WarehouseArea.HighestImplementedLevel}.");
            levelCapLogged = true;
            level = WarehouseArea.HighestImplementedLevel;
        }
        return level;
    }

    void SetLed(Color c)
    {
        if (statusLed == null) return;
        statusLed.GetPropertyBlock(ledBlock);
        ledBlock.SetColor("_Color", c);
        statusLed.SetPropertyBlock(ledBlock);
    }

    static float Key(KeyCode k) => Input.GetKey(k) ? 1f : 0f;
}
