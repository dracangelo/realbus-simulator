using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// At the morning and evening peaks, traffic police take over the busiest signal
/// junctions near the bus: an officer appears beside the lights and the junction
/// runs long phases to clear the queues, which is what turns a busy street into a
/// proper Nairobi jam. Off-peak (or away from the bus) the officers go and the
/// signals return to their normal cycle.
/// </summary>
public class TrafficPoliceDirector : MonoBehaviour
{
    public const int MaxOfficers = 3;
    public const float PostRadiusMeters = 450f;
    const float ThinkSeconds = 2f;
    const float RescanSeconds = 15f;
    const float AnnounceMeters = 90f;

    static TrafficPoliceDirector instance;
    TrafficSignalJunction[] junctions = new TrafficSignalJunction[0];
    readonly Dictionary<TrafficSignalJunction, TrafficPoliceOfficer> posted = new Dictionary<TrafficSignalJunction, TrafficPoliceOfficer>();
    readonly HashSet<TrafficSignalJunction> announced = new HashSet<TrafficSignalJunction>();
    readonly List<TrafficSignalJunction> wanted = new List<TrafficSignalJunction>();
    float nextThinkAt, nextScanAt;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (instance != null) return;
        var go = new GameObject("TrafficPoliceDirector");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<TrafficPoliceDirector>();
    }

    void Update()
    {
        if (Time.time < nextThinkAt) return;
        nextThinkAt = Time.time + ThinkSeconds;
        if (Time.time >= nextScanAt)
        {
            junctions = FindObjectsByType<TrafficSignalJunction>(FindObjectsSortMode.None);
            nextScanAt = Time.time + RescanSeconds;
        }

        var player = RoadUser.Player;
        Vector3 bus = player != null ? player.transform.position : Vector3.zero;
        PickPosts(player != null && RushHour.PoliceOnDuty(RushHour.Volume), bus);

        // Stand down officers who are no longer wanted (or whose junction is gone).
        var stale = new List<TrafficSignalJunction>();
        foreach (var pair in posted)
            if (pair.Key == null || pair.Value == null || !wanted.Contains(pair.Key)) stale.Add(pair.Key);
        foreach (var junction in stale)
        {
            if (posted.TryGetValue(junction, out var officer) && officer != null) officer.Withdraw();
            posted.Remove(junction);
        }
        foreach (var junction in wanted)
        {
            if (posted.ContainsKey(junction)) continue;
            var officer = TrafficPoliceOfficer.Post(junction);
            if (officer != null) posted[junction] = officer; // no officer model: the junction keeps its signals
        }

        Announce(player, bus);
    }

    void PickPosts(bool onDuty, Vector3 bus)
    {
        wanted.Clear();
        if (!onDuty) return;
        var candidates = new List<KeyValuePair<float, TrafficSignalJunction>>();
        foreach (var junction in junctions)
        {
            if (junction == null || !RushHour.IsPoliceJunction(junction.transform.position, junction.SignalCount)) continue;
            float distance = Vector3.Distance(junction.transform.position, bus);
            if (distance <= PostRadiusMeters) candidates.Add(new KeyValuePair<float, TrafficSignalJunction>(distance, junction));
        }
        candidates.Sort((a, b) => a.Key.CompareTo(b.Key));
        for (int i = 0; i < candidates.Count && wanted.Count < MaxOfficers; i++) wanted.Add(candidates[i].Value);
    }

    /// <summary>A one-line heads-up the first time the bus nears a manned junction.</summary>
    void Announce(RoadUser player, Vector3 bus)
    {
        if (player == null) return;
        foreach (var junction in posted.Keys)
        {
            if (junction == null || announced.Contains(junction)) continue;
            Vector3 toJunction = junction.transform.position - bus;
            toJunction.y = 0f;
            if (toJunction.magnitude > AnnounceMeters || Vector3.Dot(toJunction, player.transform.forward) < 0f) continue;
            announced.Add(junction);
            SubtitleManager.EnsureExists().Show("Traffic police",
                "Officer holding the junction ahead. Long phases at rush hour: wait for your green.", 4.5f);
        }
    }
}
