using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Anything with wheels on the road that other drivers must see: every traffic
/// vehicle, the AI buses and the player's bus. Keeps a coarse spatial grid,
/// rebuilt at most once a frame, so a driver looking for the car ahead checks
/// the handful of bodies near it instead of every body in the city.
/// </summary>
[DisallowMultipleComponent]
public class RoadUser : MonoBehaviour
{
    static readonly List<RoadUser> active = new List<RoadUser>();
    /// <summary>Every road user now, the player's bus included. Read only.</summary>
    public static IReadOnlyList<RoadUser> Active => active;

    /// <summary>Body length in metres.</summary>
    public float length = 4.2f;
    /// <summary>Body width in metres.</summary>
    public float width = 2f;

    BusController bus;
    TrafficVehicle vehicle;
    Rigidbody body;
    bool ownerCached;
    Vector3 lastPosition;
    float lastSampleTime = -1f;
    Vector3 sampledVelocity;

    static RoadUser player;

    /// <summary>The player's bus, when it is on the road.</summary>
    public static RoadUser Player
    {
        get
        {
            // The BusController can be added after this component was enabled, so a
            // missing player is looked up again rather than trusted.
            if (player != null && player.isActiveAndEnabled) return player;
            player = null;
            for (int i = 0; i < active.Count; i++)
                if (active[i] != null && active[i].IsPlayerVehicle) { player = active[i]; break; }
            return player;
        }
    }

    public bool IsPlayerVehicle { get { CacheOwner(); return bus != null; } }
    /// <summary>The traffic vehicle that drives this body, if it is AI traffic.</summary>
    public TrafficVehicle Vehicle { get { CacheOwner(); return vehicle; } }
    /// <summary>The player's bus controller, if this is the player's bus.</summary>
    public BusController Bus { get { CacheOwner(); return bus; } }

    /// <summary>Planar velocity in m/s.</summary>
    public Vector3 Velocity
    {
        get
        {
            CacheOwner();
            if (vehicle != null) return vehicle.Velocity;
            if (bus != null && bus.Rigidbody != null) return Flat(bus.Rigidbody.linearVelocity);
            if (body != null && !body.isKinematic) return Flat(body.linearVelocity);
            // Anything else is measured from how far it moved.
            float now = Time.time;
            if (lastSampleTime < 0f) { lastSampleTime = now; lastPosition = transform.position; }
            else if (now - lastSampleTime > .05f)
            {
                sampledVelocity = Flat(transform.position - lastPosition) / (now - lastSampleTime);
                lastPosition = transform.position;
                lastSampleTime = now;
            }
            return sampledVelocity;
        }
    }

    public float SpeedKmh
    {
        get
        {
            CacheOwner();
            if (bus != null) return bus.currentSpeedKmh;
            if (vehicle != null) return vehicle.SpeedKmh;
            return Velocity.magnitude * 3.6f;
        }
    }

    /// <summary>Planar velocity of the player's bus (zero for anything else).</summary>
    public Vector3 PlayerVelocity
    {
        get
        {
            CacheOwner();
            if (bus == null || bus.Rigidbody == null) return Vector3.zero;
            return Flat(bus.Rigidbody.linearVelocity);
        }
    }

    void Awake() => CacheOwner(true);

    void OnEnable()
    {
        CacheOwner(true);
        if (!active.Contains(this)) active.Add(this);
        if (bus != null) player = this;
        gridFrame = -1;
    }

    void OnDisable()
    {
        active.Remove(this);
        if (player == this) player = null;
        gridFrame = -1;
    }

    /// <summary>
    /// Looks the owner up again. Called lazily as well as in Awake so a component
    /// added in an edit-mode test (where Unity does not call Awake) and a
    /// BusController added after this component both still find each other.
    /// </summary>
    public void RefreshOwner() => CacheOwner(true);

    void CacheOwner(bool force = false)
    {
        if (ownerCached && !force) return;
        bus = GetComponent<BusController>();
        vehicle = GetComponent<TrafficVehicle>();
        body = GetComponent<Rigidbody>();
        if (bus != null)
        {
            length = Mathf.Max(1f, bus.vehicleLength);
            width = Mathf.Max(1f, bus.vehicleWidth);
        }
        ownerCached = true;
    }

    // ---------------------------------------------------------------- grid

    /// <summary>Grid cell size. Bigger than any vehicle, small enough to keep cells sparse.</summary>
    public const float CellSize = 32f;
    static readonly Dictionary<long, List<RoadUser>> grid = new Dictionary<long, List<RoadUser>>();
    static readonly Stack<List<RoadUser>> spareCells = new Stack<List<RoadUser>>();
    static int gridFrame = -1;

    static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;

    static void RebuildGrid()
    {
        int frame = Time.frameCount;
        if (gridFrame == frame && Application.isPlaying) return;
        gridFrame = frame;
        foreach (var cell in grid.Values) { cell.Clear(); spareCells.Push(cell); }
        grid.Clear();
        for (int i = 0; i < active.Count; i++)
        {
            RoadUser user = active[i];
            if (user == null) continue;
            Vector3 p = user.transform.position;
            long key = Key(Mathf.FloorToInt(p.x / CellSize), Mathf.FloorToInt(p.z / CellSize));
            if (!grid.TryGetValue(key, out var cell))
            {
                cell = spareCells.Count > 0 ? spareCells.Pop() : new List<RoadUser>(8);
                grid[key] = cell;
            }
            cell.Add(user);
        }
    }

    /// <summary>Forces the next query to rebuild the grid. Tests that move bodies by hand call it.</summary>
    public static void InvalidateGrid() => gridFrame = -1;

    /// <summary>Fills <paramref name="results"/> with every road user within <paramref name="radius"/> of a point, on the ground plane.</summary>
    public static void Query(Vector3 centre, float radius, List<RoadUser> results)
    {
        results.Clear();
        if (active.Count == 0) return;
        RebuildGrid();
        float r = Mathf.Max(0f, radius);
        int x0 = Mathf.FloorToInt((centre.x - r) / CellSize), x1 = Mathf.FloorToInt((centre.x + r) / CellSize);
        int z0 = Mathf.FloorToInt((centre.z - r) / CellSize), z1 = Mathf.FloorToInt((centre.z + r) / CellSize);
        float sqr = r * r;
        for (int x = x0; x <= x1; x++)
        for (int z = z0; z <= z1; z++)
        {
            if (!grid.TryGetValue(Key(x, z), out var cell)) continue;
            for (int i = 0; i < cell.Count; i++)
            {
                RoadUser user = cell[i];
                if (user == null) continue;
                Vector3 d = user.transform.position - centre;
                if (d.x * d.x + d.z * d.z <= sqr) results.Add(user);
            }
        }
    }

    static readonly List<RoadUser> scratch = new List<RoadUser>(32);

    /// <summary>
    /// True when no road user's body is within <paramref name="radius"/> of a
    /// point. Used before a spawn so a vehicle cannot appear on top of another.
    /// </summary>
    public static bool IsAreaClear(Vector3 point, float radius, RoadUser ignore = null)
    {
        Query(point, radius + 10f, scratch);
        for (int i = 0; i < scratch.Count; i++)
        {
            RoadUser other = scratch[i];
            if (other == ignore) continue;
            Vector3 d = Flat(other.transform.position - point);
            float reach = radius + other.length * .5f;
            if (d.sqrMagnitude < reach * reach) return false;
        }
        return true;
    }

    /// <summary>
    /// Distance from this body's centre to the edge of its footprint in a
    /// direction, for gap measuring: half the length straight ahead, half the
    /// width to the side.
    /// </summary>
    public float ExtentAlong(Vector3 worldDirection)
    {
        Vector3 d = Flat(worldDirection);
        if (d.sqrMagnitude < 1e-6f) return length * .5f;
        d.Normalize();
        float along = Mathf.Abs(Vector3.Dot(d, Flat(transform.forward).normalized));
        float across = Mathf.Sqrt(Mathf.Max(0f, 1f - along * along));
        return along * length * .5f + across * width * .5f;
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
}
