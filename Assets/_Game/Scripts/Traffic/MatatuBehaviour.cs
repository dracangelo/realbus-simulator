using UnityEngine;

/// <summary>
/// A minibus that drives as a matatu while it is near the player (the full AI
/// tier): it pulls in at the kerb every few hundred metres for fares, sometimes
/// takes the very stop the player's bus is heading for, toots for passengers,
/// and leans on the horn as it cuts back out. The stopping itself is done by
/// <see cref="AIVehicleController.RequestKerbStop"/>; traffic behind treats a
/// standing matatu like a stopped bus and goes round it.
/// </summary>
[DisallowMultipleComponent]
public class MatatuBehaviour : MonoBehaviour
{
    AIVehicleController ai;
    float metersSinceStop;
    float nextStopAfter;
    int playerStopTried = -1;
    float nextTootAt;
    int hornVoice;

    void Awake()
    {
        ai = GetComponent<AIVehicleController>();
        hornVoice = Random.Range(0, 1 << 16);
        ResetRun();
    }

    /// <summary>Called when the body is re-homed: a new matatu on a new street.</summary>
    public void ResetRun()
    {
        metersSinceStop = 0f;
        nextStopAfter = MatatuRules.NextStopAfterMeters(Random.value);
        playerStopTried = -1;
        nextTootAt = Time.time + Random.Range(8f, 30f);
    }

    void Update()
    {
        if (ai == null || !ai.enabled || ai.KerbStop != AIVehicleController.KerbStopPhase.None) return;
        metersSinceStop += ai.currentSpeedKmh / 3.6f * Time.deltaTime;

        if (!TryTakePlayerStop()) TryRoadsideStop();
        TootForFares();
    }

    bool TryTakePlayerStop()
    {
        var mission = MissionManager.Instance;
        if (mission == null || !mission.HasNextStop || mission.currentStopIndex == playerStopTried) return false;

        Vector3 offset = mission.NextStopWorldPosition - transform.position;
        offset.y = 0f;
        float ahead = Vector3.Dot(transform.forward, offset);
        float lateral = Vector3.Dot(transform.right, offset);
        if (!MatatuRules.StopInReach(ahead, lateral)) return false;

        // One decision per stop, so a matatu that drives on does not change its mind.
        playerStopTried = mission.currentStopIndex;
        if (!MatatuRules.TakesPlayerStop(Random.value)) return false;
        if (!ai.RequestKerbStop(transform.position + transform.forward * ahead,
                MatatuRules.HoldSeconds(Random.value, true))) return false;
        metersSinceStop = 0f;
        return true;
    }

    void TryRoadsideStop()
    {
        if (metersSinceStop < nextStopAfter) return;
        if (ai.RequestKerbStop(transform.position + transform.forward * 16f, MatatuRules.HoldSeconds(Random.value, false)))
        {
            metersSinceStop = 0f;
            nextStopAfter = MatatuRules.NextStopAfterMeters(Random.value);
        }
        else
        {
            // Junction ahead or something alongside: try again a little further on.
            nextStopAfter = metersSinceStop + 30f;
        }
    }

    void TootForFares()
    {
        if (Time.time < nextTootAt) return;
        nextTootAt = Time.time + Random.Range(18f, 40f);
        var player = TrafficParticipant.Player;
        if (player != null && (player.transform.position - transform.position).sqrMagnitude < 90f * 90f)
            TrafficHorn.TryHonk(transform.position, false, hornVoice);
    }

    /// <summary>Raised by the controller as it pulls back out into traffic.</summary>
    public void OnPullingOut()
    {
        TrafficHorn.TryHonk(transform.position, false, hornVoice);
    }
}
