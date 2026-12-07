using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Sensors;
using UnityEngine;

/// <summary>
/// THROWAWAY test agent for Stage 0b. It only proves that the toolchain works end to end:
/// Unity <-> Python connection, 3 continuous actions, a ray sensor, custom TensorBoard stats,
/// several areas via --num-areas, and model export. It is NOT the warehouse robot.
/// Task: move a cube to a target sphere on a 10 x 10 m floor.
/// </summary>
public class SmokeAgent : Agent
{
    public Transform target;
    public float moveSpeed = 3f;
    public float strafeSpeed = 2f;
    public float turnSpeed = 120f;

    int m_Episodes;

    public override void OnEpisodeBegin()
    {
        transform.localPosition = new Vector3(Random.Range(-4f, 4f), 0.5f, Random.Range(-4f, 4f));
        transform.localRotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
        target.localPosition = new Vector3(Random.Range(-4f, 4f), 0.5f, Random.Range(-4f, 4f));
    }

    public override void CollectObservations(VectorSensor sensor)
    {
        // Direction and distance to the target, in the agent's own frame (3 values).
        Vector3 toTarget = transform.InverseTransformDirection(target.position - transform.position);
        sensor.AddObservation(toTarget / 10f);
    }

    public override void OnActionReceived(ActionBuffers actions)
    {
        var a = actions.ContinuousActions;      // each value is in [-1, 1]
        float dt = Time.fixedDeltaTime;
        transform.Translate(new Vector3(a[1] * strafeSpeed, 0f, a[0] * moveSpeed) * dt, Space.Self);
        transform.Rotate(0f, a[2] * turnSpeed * dt, 0f);

        AddReward(-1f / MaxStep);               // small time penalty

        if (Vector3.Distance(transform.position, target.position) < 1f)
        {
            AddReward(1f);
            Finish(true);
        }
        else if (Mathf.Abs(transform.localPosition.x) > 6f || Mathf.Abs(transform.localPosition.z) > 6f)
        {
            AddReward(-1f);
            Finish(false);
        }
    }

    void Finish(bool success)
    {
        m_Episodes++;
        Academy.Instance.StatsRecorder.Add("Smoke/Success", success ? 1f : 0f);
        if (m_Episodes % 25 == 0)
        {
            Debug.Log($"[SmokeAgent] area={transform.parent.name} episodes={m_Episodes} lastSuccess={success}");
        }
        EndEpisode();
    }

    public override void Heuristic(in ActionBuffers actionsOut)
    {
        var a = actionsOut.ContinuousActions;
        a[0] = Input.GetAxisRaw("Vertical");                                      // W/S
        a[1] = Input.GetAxisRaw("Horizontal");                                    // A/D
        a[2] = (Input.GetKey(KeyCode.E) ? 1f : 0f) - (Input.GetKey(KeyCode.Q) ? 1f : 0f); // Q/E
    }
}
