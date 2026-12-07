using System.Linq;
using System.Text;
using Unity.MLAgents;
using UnityEngine;

/// <summary>
/// Diagnostic for the Stage 6 replicator check scene (not used in the Training scene).
/// After all areas exist, it counts the warehouse areas and agents, checks that every agent
/// belongs to its own area, logs the area positions to the player log, and reports
/// "Areas/Count" to TensorBoard (the same statistic AreaGridSpawner reports in training).
/// </summary>
public class AreaCensus : MonoBehaviour
{
    void Start()
    {
        var areas = FindObjectsByType<WarehouseArea>(FindObjectsInactive.Exclude);
        var agents = FindObjectsByType<WarehouseAgent>(FindObjectsInactive.Exclude);
        int ownArea = agents.Count(a => a.Area != null && a.transform.IsChildOf(a.Area.transform));
        int distinctAreas = agents.Select(a => a.Area).Where(a => a != null).Distinct().Count();

        var sb = new StringBuilder();
        sb.Append($"[AreaCensus] trainerConnected={Academy.Instance.IsCommunicatorOn} " +
                  $"numAreasFromTrainer={Academy.Instance.NumAreas} areas={areas.Length} agents={agents.Length} " +
                  $"agentsInOwnArea={ownArea} distinctAgentAreas={distinctAreas} positions=");
        foreach (var a in areas.OrderBy(a => a.transform.position.y).ThenBy(a => a.transform.position.z).ThenBy(a => a.transform.position.x))
            sb.Append($"({a.transform.position.x:0},{a.transform.position.y:0},{a.transform.position.z:0}) ");
        Debug.Log(sb.ToString());
        Academy.Instance.StatsRecorder.Add("Areas/Count", areas.Length, StatAggregationMethod.MostRecent);
    }
}
