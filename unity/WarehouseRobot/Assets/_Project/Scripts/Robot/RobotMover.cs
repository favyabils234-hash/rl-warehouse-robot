using UnityEngine;

/// <summary>
/// Turns three continuous commands in [-1, 1] into omnidirectional (mecanum-style) Rigidbody motion:
///   forward  : +1 = full speed forward,  -1 = full speed backward   (along the robot's forward axis)
///   strafe   : +1 = full speed right,    -1 = full speed left       (sideways, no turning needed)
///   turn     : +1 = rotate clockwise,    -1 = rotate anticlockwise  (around the vertical axis)
///
/// This script knows physics only, no reinforcement learning. In Stage 3 the ML-Agents agent passes
/// the policy's three continuous actions to <see cref="SetCommand"/>; for manual tests the
/// <see cref="RobotKeyboardDriver"/> does the same from the keyboard.
///
/// Stability choices: the velocity moves TOWARDS the commanded velocity with limited acceleration
/// (no instant jumps), the robot cannot tip over (X/Z rotation frozen) or leave the floor plane
/// (Y position frozen), and its collider has no friction so it cannot stick or climb on walls.
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class RobotMover : MonoBehaviour
{
    [Header("Top speeds")]
    [Tooltip("m/s at forward = ±1")] public float maxForwardSpeed = 2.5f;
    [Tooltip("m/s at strafe = ±1 (mecanum wheels are slower sideways)")] public float maxStrafeSpeed = 1.5f;
    [Tooltip("degrees per second at turn = ±1")] public float maxTurnSpeed = 120f;

    [Header("Responsiveness")]
    [Tooltip("How quickly the speed can change, m/s²")] public float linearAcceleration = 6f;
    [Tooltip("How quickly the turn rate can change, deg/s²")] public float angularAcceleration = 480f;

    Rigidbody body;
    float forwardCommand, strafeCommand, turnCommand;

    /// <summary>The last commands received, after clamping to [-1, 1].</summary>
    public Vector3 Command => new Vector3(forwardCommand, strafeCommand, turnCommand);

    /// <summary>Velocity in the robot's own frame: x = right, z = forward (m/s). Used as an observation in Stage 4.</summary>
    public Vector3 LocalVelocity => transform.InverseTransformDirection(body.linearVelocity);

    /// <summary>Current turn rate in degrees per second (positive = clockwise seen from above).</summary>
    public float TurnRate => body.angularVelocity.y * Mathf.Rad2Deg;

    void Awake()
    {
        body = GetComponent<Rigidbody>();
        body.useGravity = false;                     // Y is frozen, so gravity would do nothing useful
        body.constraints = RigidbodyConstraints.FreezePositionY
                         | RigidbodyConstraints.FreezeRotationX
                         | RigidbodyConstraints.FreezeRotationZ;
        body.interpolation = RigidbodyInterpolation.Interpolate;   // smooth visuals between physics steps
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        body.maxAngularVelocity = 2f * maxTurnSpeed * Mathf.Deg2Rad;
    }

    /// <summary>Sets the three commands. Values outside [-1, 1] are clamped (the policy's actions are clipped the same way).</summary>
    public void SetCommand(float forward, float strafe, float turn)
    {
        forwardCommand = Mathf.Clamp(forward, -1f, 1f);
        strafeCommand = Mathf.Clamp(strafe, -1f, 1f);
        turnCommand = Mathf.Clamp(turn, -1f, 1f);
    }

    /// <summary>Stops instantly and clears the commands (used when an episode is reset).</summary>
    public void ResetMotion()
    {
        SetCommand(0f, 0f, 0f);
        body.linearVelocity = Vector3.zero;
        body.angularVelocity = Vector3.zero;
    }

    void FixedUpdate()
    {
        float dt = Time.fixedDeltaTime;

        // 1. Linear motion: commanded velocity in the robot's frame -> world frame.
        Vector3 targetLocal = new Vector3(strafeCommand * maxStrafeSpeed, 0f, forwardCommand * maxForwardSpeed);
        Vector3 targetWorld = body.rotation * targetLocal;
        Vector3 current = body.linearVelocity;
        current.y = 0f;
        body.linearVelocity = Vector3.MoveTowards(current, targetWorld, linearAcceleration * dt);

        // 2. Rotation: commanded turn rate around the vertical axis.
        float targetTurn = turnCommand * maxTurnSpeed * Mathf.Deg2Rad;
        float currentTurn = body.angularVelocity.y;
        float newTurn = Mathf.MoveTowards(currentTurn, targetTurn, angularAcceleration * Mathf.Deg2Rad * dt);
        body.angularVelocity = new Vector3(0f, newTurn, 0f);
    }
}
