using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Build-safe references to normalised AI traffic models, built from the imported
/// vehicle FBX sources by <c>Tools &gt; RealBus &gt; Setup &gt; Build Traffic Models</c>.
///
/// The catalog is what lets the shipped game use real downloaded models: the pool
/// keeps working from a build with no editor tooling. There is no stand-in: with
/// no catalog there is no traffic, and the missing build is reported.
///
/// Full-size buses (the route buses and the depot's buses) are the generated bus
/// models the player drives, re-exported here as traffic bodies.
/// </summary>
public class TrafficCatalog : ScriptableObject
{
    [Serializable]
    public class Entry
    {
        public GameObject prefab;
        public VehicleClass vehicleType;
        public string displayName;
        [Tooltip("Length along the facing axis, in metres, after normalisation.")]
        public float lengthMeters;
        public Bounds bounds;
        public int triangles;
        [Tooltip("Share of the pool this model asks for. Falls as the model gets denser.")]
        public float weight = 1f;
    }

    public Entry[] entries = Array.Empty<Entry>();

    /// <summary>A bus at least this long runs a route; anything shorter drives like a car.</summary>
    public const float FullSizeBusMeters = 8f;

    static TrafficCatalog loaded;

    /// <summary>The built catalog from Resources, or null when it was never built.</summary>
    public static TrafficCatalog Load()
    {
        if (loaded == null) loaded = Resources.Load<TrafficCatalog>("TrafficCatalog");
        return loaded;
    }

    public static bool IsFullSizeBus(Entry entry) =>
        entry != null && entry.prefab != null && entry.vehicleType == VehicleClass.Bus &&
        entry.lengthMeters >= FullSizeBusMeters;

    /// <summary>Every full-size bus body in the catalog, in catalog order.</summary>
    public List<GameObject> FullSizeBuses()
    {
        var buses = new List<GameObject>();
        foreach (var entry in entries)
            if (IsFullSizeBus(entry)) buses.Add(entry.prefab);
        return buses;
    }

    /// <summary>Every model of one class (full-size buses excluded), in catalog order.</summary>
    public List<GameObject> ModelsOf(VehicleClass type)
    {
        var models = new List<GameObject>();
        foreach (var entry in entries)
            if (entry != null && entry.prefab != null && entry.vehicleType == type && !IsFullSizeBus(entry))
                models.Add(entry.prefab);
        return models;
    }

    /// <summary>Entries that can actually be spawned, so an unbuilt catalog is never used.</summary>
    public int UsableCount
    {
        get
        {
            int count = 0;
            for (int i = 0; i < entries.Length; i++)
                if (entries[i] != null && entries[i].prefab != null) count++;
            return count;
        }
    }
}
