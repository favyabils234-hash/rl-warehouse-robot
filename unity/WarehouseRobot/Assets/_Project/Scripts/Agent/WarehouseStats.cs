using System;
using Unity.MLAgents;
using UnityEngine;

/// <summary>How an episode ended.</summary>
public enum EpisodeOutcome
{
    None,          // still running
    Delivered,     // correct station reached with the package (success, level >= 1)
    PickedUp,      // package collected at level 0, where that is the whole task (success)
    Collision,     // touched a wall, shelf, obstacle or patrol robot
    NoProgress,    // best goal distance not improved by 0.5 m for 300 steps
    OutOfBounds,   // safety check: robot left the room
    Timeout,       // MaxStep reached
    Interrupted,   // ended from outside (tests, environment reset), not a real outcome
}

/// <summary>Everything recorded about one finished episode.</summary>
public struct EpisodeSummary
{
    public string areaName;
    public int level;
    public EpisodeOutcome outcome;
    public int steps;                 // physics steps (0.02 s)
    public float episodeReturn;       // sum of all rewards given in the episode
    public float shapingReward, timeReward, pickupReward, deliveryReward, wrongStationReward, terminalPenalty;
    public float shapingTelescoped;   // 0.02 x (start - end distance) summed over the goal phases: must equal shapingReward
    public int pickups, wrongStationVisits, duplicatePickupEvents;
    public float pathLength;          // metres driven
    public int packageSlot, station;
    public int layout, obstacleCount;  // Stage 8: rack layout and number of pallets
    public Vector3 startLocal;
    public float startYaw;

    public bool Success => outcome == EpisodeOutcome.Delivered || outcome == EpisodeOutcome.PickedUp;
}

/// <summary>
/// Sends the per-episode warehouse statistics to TensorBoard (criterion 8) through ML-Agents'
/// StatsRecorder. Rates are averaged over all episodes that ended within one summary period, so
/// "Warehouse/Success" is the success rate, "Warehouse/Collision" the collision rate, and so on.
/// Interrupted episodes are left out because they are not real outcomes.
/// The EpisodeFinished event lets tests and the evaluation runner see the same numbers.
/// </summary>
public static class WarehouseStats
{
    public static event Action<EpisodeSummary> EpisodeFinished;

    public static void Record(EpisodeSummary s)
    {
        if (s.outcome != EpisodeOutcome.Interrupted && s.steps > 0)
        {
            StatsRecorder r = Academy.Instance.StatsRecorder;
            r.Add("Warehouse/Success", s.Success ? 1f : 0f);
            r.Add("Warehouse/Pickup", s.pickups > 0 ? 1f : 0f);
            r.Add("Warehouse/Collision", s.outcome == EpisodeOutcome.Collision ? 1f : 0f);
            r.Add("Warehouse/NoProgress", s.outcome == EpisodeOutcome.NoProgress ? 1f : 0f);
            r.Add("Warehouse/Timeout", s.outcome == EpisodeOutcome.Timeout ? 1f : 0f);
            r.Add("Warehouse/OutOfBounds", s.outcome == EpisodeOutcome.OutOfBounds ? 1f : 0f);
            r.Add("Warehouse/WrongStationVisits", s.wrongStationVisits);
            r.Add("Warehouse/PathLength", s.pathLength);
            r.Add("Warehouse/ShapingReward", s.shapingReward);
            r.Add("Warehouse/Level", s.level, StatAggregationMethod.MostRecent);
            r.Add("Warehouse/Obstacles", s.obstacleCount);   // mean number of pallets per episode (Stage 8)
            if (s.Success) r.Add("Warehouse/CompletionTime", s.steps * Time.fixedDeltaTime);   // seconds, successful episodes only
        }
        EpisodeFinished?.Invoke(s);
    }
}
