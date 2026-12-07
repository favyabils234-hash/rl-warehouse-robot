using UnityEngine;

/// <summary>
/// Manual test driver: W/S = forward/back, D/A = strafe right/left, E/Q = turn clockwise/anticlockwise.
/// Lets a human check that each of the three actions moves the robot as intended.
/// Stage 3 replaces this with the ML-Agents agent (whose Heuristic() uses the same keys).
/// </summary>
[RequireComponent(typeof(RobotMover))]
public class RobotKeyboardDriver : MonoBehaviour
{
    RobotMover mover;

    void Awake() => mover = GetComponent<RobotMover>();

    void Update()
    {
        float forward = Axis(KeyCode.W, KeyCode.S);
        float strafe = Axis(KeyCode.D, KeyCode.A);
        float turn = Axis(KeyCode.E, KeyCode.Q);
        mover.SetCommand(forward, strafe, turn);
    }

    static float Axis(KeyCode positive, KeyCode negative) =>
        (Input.GetKey(positive) ? 1f : 0f) - (Input.GetKey(negative) ? 1f : 0f);
}
