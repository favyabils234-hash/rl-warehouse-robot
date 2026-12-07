/// <summary>
/// Every reward value and episode-ending rule in one place (Stage 5). These values are part of the
/// environment and stay FIXED for all experiments E0–E5, so that runs differ only in the PPO
/// setting being tested.
///
/// | Event                                   | Reward                         | Ends episode |
/// |-----------------------------------------|--------------------------------|--------------|
/// | Closer to the current goal (per step)   | +0.02 x (d_prev − d) per metre | no           |
/// | Every physics step                      | −1 / MaxStep (−1 in total)     | no (MaxStep ends it) |
/// | Package collected (once)                | +1.0                           | only at level 0 |
/// | Correct delivery                        | +2.0                           | yes (success) |
/// | Wrong station while carrying            | −0.2 per entry                 | no           |
/// | Collision with wall/shelf/obstacle/robot| −0.5                           | yes          |
/// | No progress for 300 steps (6 s)         | −0.5                           | yes          |
/// | Outside the room (safety check)         | −1.0                           | yes          |
///
/// The progress term telescopes: summed over one goal phase it equals
/// 0.02 x (start distance − end distance), whatever path was driven, so circling or oscillating
/// cannot add up reward. It is NOT potential-based shaping in the strict sense for gamma &lt; 1
/// (decision D6); the exploit tests in TaskRewardTests check its behaviour in practice.
/// </summary>
public static class WarehouseRewards
{
    public const float ShapingPerMetre = 0.02f;
    public const float TimePenaltyTotal = 1f;     // spread evenly over MaxStep steps
    public const float Pickup = 1f;
    public const float Delivery = 2f;
    public const float WrongStation = -0.2f;
    public const float Collision = -0.5f;
    public const float NoProgress = -0.5f;
    public const float OutOfBounds = -1f;

    /// <summary>Physics steps (0.02 s each) without improving the best goal distance before the episode is ended.</summary>
    public const int NoProgressSteps = 300;
    /// <summary>The best distance to the current goal must shrink by at least this much to count as progress (metres).</summary>
    public const float NoProgressDistance = 0.5f;
    /// <summary>How far outside the room's inner walls the robot may be before the safety check ends the episode (metres).</summary>
    public const float OutOfBoundsMargin = 0.5f;

    /// <summary>Tags whose contact counts as a collision. The package is NOT one of them.</summary>
    public static readonly string[] CollisionTags = { "Wall", "Shelf", "Obstacle", "PatrolRobot" };
}
