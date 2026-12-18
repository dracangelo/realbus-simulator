using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The driver: what it sees (the vehicle ahead, the lights, the junction), what
/// the rules of the road tell it to do there, and the acceleration that follows.
/// </summary>
public partial class TrafficVehicle
{
    enum StopReason { None, RedLight, Amber, GiveWay, BlockedBox, MissionStop, PullOut, EndOfRoad }
    enum OvertakeState { None, Out, Back }

    struct Neighbour
    {
        public RoadUser user;
        public float s, gap, speed, halfLength;
        public bool found;
        public static Neighbour None => new Neighbour { gap = float.PositiveInfinity };
    }

    // what it sees
    bool hasLeader;
    RoadUser leaderUser;
    float leaderS, leaderSpeed, leaderHalf, leaderSeenAt, leaderStoppedFor;
    StopReason stopReason;
    float stopS = float.PositiveInfinity;
    int stopNode = -1;
    bool holding;
    float desiredSpeed = 10f;
    float nextThink;
    float lastPerceiveAt;
    float launchTimer;
    float waitAtNodeSeconds;
    int waitNode = -1;
    int redLightNode = -1;
    float nextHonk;

    // lane changes
    int pendingLane = -1;
    float pendingAt;
    int pendingSignal;
    float nextLaneDecision;

    // overtaking
    OvertakeState overtake;
    RoadUser overtakeTarget;
    float passLateral, overtakeSpeed, overtakeEndsAt, nextOvertakeCheck;

    // missions
    float missionKerbShift;
    bool stopReported;
    Vector3 reportedStop;

    // weather, cached each look
    float grip = 1f, gapFactor = 1f, brakeFactor = 1f;

    /// <summary>The node whose stop line it is waiting at, or -1.</summary>
    public int StopNode => stopReason == StopReason.RedLight || stopReason == StopReason.Amber ||
                           stopReason == StopReason.GiveWay || stopReason == StopReason.BlockedBox ? stopNode : -1;
    /// <summary>True while it is overtaking through the oncoming lane.</summary>
    public bool IsOvertaking => overtake != OvertakeState.None;
    /// <summary>The vehicle it is following, if any.</summary>
    public RoadUser Leader => hasLeader ? leaderUser : null;
    /// <summary>Why it is stopping, for debugging and the smoke check.</summary>
    public string StopReasonName => stopReason.ToString();

    int amberNode = -1;
    bool amberStop;

    /// <summary>The most recent red-light run, for diagnostics.</summary>
    public static string LastRedLightRun { get; private set; }

    float MaxAccel => VehicleSpecs.MaxAcceleration(Class) * Style.accelScale;
    float ComfortBrake => VehicleSpecs.ComfortBraking(Class) * Style.brakeScale * brakeFactor;
    float MaxBrake => VehicleSpecs.MaxBraking(Class) * Mathf.Clamp(grip, .3f, 1f);
    float Headway => Style.timeHeadway * gapFactor;

    void ResetBrain()
    {
        hasLeader = false; leaderUser = null; leaderStoppedFor = 0f;
        stopReason = StopReason.None; stopS = float.PositiveInfinity; stopNode = -1;
        holding = false; launchTimer = 0f; waitAtNodeSeconds = 0f; waitNode = -1; amberNode = -1;
        redLightNode = -1;
        pendingLane = -1; overtake = OvertakeState.None; overtakeTarget = null;
        missionKerbShift = 0f; stopReported = false;
        nextThink = 0f; lastPerceiveAt = Time.time;
        nextLaneDecision = Time.time + 2f + (Seed & 3) * .5f;
        nextOvertakeCheck = Time.time + 3f;
        desiredSpeed = 10f;
    }

    // ------------------------------------------------------------ think

    void Think(float dt)
    {
        if (Time.time >= nextThink)
        {
            float interval = tier == Tier.Physical ? .1f : .2f;
            nextThink = Time.time + interval * (.85f + .3f * (float)rng.NextDouble());
            Perceive();
        }
        command = Accelerate(dt);
    }

    float Accelerate(float dt)
    {
        if (!HasRoute) return -MaxBrake;
        if (crashed || wrecked || holding)
            return speed > .05f ? -Mathf.Min(MaxBrake, speed / dt) : 0f;

        float a = MaxAccel, b = ComfortBrake;
        float accel;
        if (hasLeader)
        {
            float leaderNow = leaderS + leaderSpeed * (Time.time - leaderSeenAt);
            float gap = leaderNow - s - Length * .5f - leaderHalf;
            accel = Idm.Acceleration(speed, desiredSpeed, Mathf.Max(.05f, gap), speed - leaderSpeed,
                a, b, Headway, Style.minGap);
        }
        else accel = Idm.Acceleration(speed, desiredSpeed, float.PositiveInfinity, 0f, a, b, Headway, Style.minGap);

        if (stopReason != StopReason.None)
        {
            float distance = stopS - (s + Length * .5f);
            float stopAccel = Idm.StopAt(speed, desiredSpeed, Mathf.Max(.05f, distance), a, b, Headway);
            if (distance < .2f && speed < 1f) stopAccel = -Mathf.Min(MaxBrake, speed / dt);
            accel = Mathf.Min(accel, stopAccel);
        }

        // Nobody pulls away the instant the car ahead or the light lets them.
        if (speed < .3f && accel > .15f)
        {
            launchTimer += dt;
            if (launchTimer < Style.reactionTime * RushHour.LaunchReactionScale(RushHour.Volume)) accel = 0f;
        }
        else if (speed >= .3f) launchTimer = 0f;

        accel = Mathf.Clamp(accel, -MaxBrake, a);
        if (speed <= .01f && accel < 0f) accel = 0f;
        return accel;
    }

    // ------------------------------------------------------------ perceive

    void Perceive()
    {
        float elapsed = Mathf.Clamp(Time.time - lastPerceiveAt, 0f, .5f);
        lastPerceiveAt = Time.time;
        if (!HasRoute) return;

        var road = RoadConditions.Current;
        gapFactor = TrafficWeather.GapFactor(road);
        brakeFactor = TrafficWeather.BrakeFactor(road);
        grip = RoadConditions.Evaluate(RoadSurfaceDetector.RoadType.Asphalt, road, speed * 3.6f).grip;
        if (grip <= 0f) grip = 1f;

        holding = Mission != null && Mission.Hold(this);
        UpdateDesiredSpeed(road);
        FindLeader();
        if (hasLeader && leaderSpeed < .5f) leaderStoppedFor += elapsed; else leaderStoppedFor = 0f;
        PlanStops(elapsed);
        UpdateOvertake();
        if (overtake == OvertakeState.None) UpdateLaneChange();
        if (overtake == OvertakeState.None) lateralTarget = missionKerbShift;
        HoldPullOut();
        UpdateTurnSignal();
        MaybeHonk();
    }

    void UpdateDesiredSpeed(RoadConditions.RoadWeather road)
    {
        float limit = SpeedLimit();
        float v0 = limit * Style.speedFactor * RushHour.SpeedFactor(RushHour.Volume) * TrafficWeather.SpeedFactor(road);
        if (Class == VehicleClass.Bus || Class == VehicleClass.Truck) v0 = Mathf.Min(v0, 60f / 3.6f);
        if (overtake == OvertakeState.Out) v0 = Mathf.Max(v0, overtakeSpeed);
        float lookahead = Mathf.Max(40f, speed * speed / (2f * ComfortBrake) + 25f);
        float lateralLimit = VehicleSpecs.ComfortLateralAcceleration(Class) * Mathf.Clamp(grip, .3f, 1f);
        float curve = path.CurveSpeed(s, lookahead, lateralLimit, ComfortBrake);
        desiredSpeed = Mathf.Max(1.5f, Mathf.Min(v0, curve));
    }

    float SpeedLimit()
    {
        float kmh = route.Count >= 2 ? Graph.GetSpeedLimitKmh(route[0], route[1]) : 40f;
        return Mathf.Max(10f, kmh) / 3.6f;
    }

    // ------------------------------------------------------------ the road ahead

    static readonly List<RoadUser> nearby = new List<RoadUser>(48);

    /// <summary>
    /// Nearest road users ahead of and behind this vehicle whose bodies overlap a
    /// strip <paramref name="latNear"/> (beside it) to <paramref name="latFar"/>
    /// (20 m on) metres right of its path.
    /// </summary>
    void Scan(float latNear, float latFar, float back, float ahead, out Neighbour front, out Neighbour behind,
        List<Neighbour> all = null, RoadUser ignore = null)
    {
        front = Neighbour.None; behind = Neighbour.None;
        float mid = s + (ahead - back) * .5f;
        float half = (ahead + back) * .5f;
        RoadUser.Query(path.PointAt(mid), half + 14f, nearby);
        float myY = transform.position.y;
        // While moving across, the lane being left still matters until the body is
        // out of it: watch it for as far as the rest of the shift will take.
        float shift = Mathf.Abs(latFar - latNear);
        float stillInOldLane = shift > .3f
            ? Mathf.Max(8f, Mathf.Max(shift / MaxLaneChangeSlope, Mathf.Max(speed, 2f) * shift / VehicleSpecs.LaneChangeSpeed(Class))) + Length
            : 0f;
        for (int i = 0; i < nearby.Count; i++)
        {
            RoadUser other = nearby[i];
            if (other == null || other == user || other == ignore || !other.isActiveAndEnabled) continue;
            Vector3 position = other.transform.position;
            if (Mathf.Abs(position.y - myY) > 4f) continue;
            float so = path.Project(position, mid, half + 4f, half + 4f, out float lat);
            if (so < s - back - 2f || so > s + ahead + 2f) continue;
            Vector3 tangent = path.TangentAt(so);
            Vector3 right = Vector3.Cross(Vector3.up, tangent);
            float myLat = so > s ? Mathf.Lerp(latNear, latFar, Mathf.Clamp01((so - s) / 20f)) : latNear;
            float across = other.ExtentAlong(right);
            float reach = Width * .5f + across + .25f;
            bool inOldLane = so > s && so - s < stillInOldLane && Mathf.Abs(lat - latNear) <= reach;
            if (Mathf.Abs(lat - myLat) > reach && !inOldLane) continue;
            float halfLength = other.ExtentAlong(tangent);
            var n = new Neighbour { user = other, s = so, speed = Vector3.Dot(other.Velocity, tangent), halfLength = halfLength, found = true };
            if (so >= s)
            {
                n.gap = so - s - Length * .5f - halfLength;
                if (n.gap < front.gap) front = n;
            }
            else
            {
                n.gap = s - so - Length * .5f - halfLength;
                if (n.gap < behind.gap) behind = n;
            }
            all?.Add(n);
        }
    }

    void FindLeader()
    {
        float ahead = Mathf.Clamp(speed * 4f + 35f, 45f, 130f);
        Scan(laneShift, lateralTarget, 0f, ahead, out Neighbour front, out _);
        hasLeader = front.found;
        if (hasLeader)
        {
            leaderUser = front.user; leaderS = front.s; leaderSpeed = front.speed; leaderHalf = front.halfLength;
            leaderSeenAt = Time.time;
        }
        else leaderUser = null;

        FindCrossing(ahead);
        // People on the road count as obstacles too.
        FindWalker(ahead);
    }

    /// <summary>
    /// Something about to cut across this lane that the junction rules cannot see,
    /// because it is not on this road graph: the player's bus pulling out, a yard
    /// vehicle leaving its driveway. Its next few seconds are predicted, and the
    /// point where it will cross is treated as an obstacle when this vehicle would
    /// reach that point at about the same time.
    /// </summary>
    void FindCrossing(float ahead)
    {
        RoadUser.Query(path.PointAt(s + ahead * .5f), ahead * .5f + 30f, nearby);
        float current = hasLeader ? leaderS - s - Length * .5f - leaderHalf : float.PositiveInfinity;
        float myY = transform.position.y;
        for (int i = 0; i < nearby.Count; i++)
        {
            RoadUser other = nearby[i];
            if (other == null || other == user || other == leaderUser || !other.isActiveAndEnabled) continue;
            TrafficVehicle them = other.Vehicle;
            if (them != null && them.HasRoute && them.Graph == Graph) continue; // the rules cover these
            Vector3 p = other.transform.position;
            if (Mathf.Abs(p.y - myY) > 4f) continue;
            Vector3 v = other.Velocity; v.y = 0f;
            if (v.sqrMagnitude < 1f) continue;
            Vector3 heading = v.normalized;
            for (float t = .5f; t <= 3f; t += .5f)
            {
                Vector3 q = p + v * t;
                float so = path.Project(q, s + ahead * .5f, ahead * .5f + 4f, ahead * .5f + 4f, out float lat);
                if (so < s || so > s + ahead) continue;
                Vector3 tangent = path.TangentAt(so), right = Vector3.Cross(Vector3.up, tangent);
                // Traffic moving along the road is the scan's job; this is for crossers.
                if (Mathf.Abs(Vector3.Dot(heading, right)) < .5f) break;
                if (Mathf.Abs(lat - laneShift) > Width * .5f + other.ExtentAlong(right) + .3f) continue;
                if ((so - s) / Mathf.Max(speed, 2f) > t + 2.5f) break;
                float halfAlong = other.ExtentAlong(tangent);
                float gap = so - s - Length * .5f - halfAlong;
                if (gap < current)
                {
                    current = gap;
                    hasLeader = true; leaderUser = other; leaderS = so; leaderHalf = halfAlong;
                    leaderSpeed = Mathf.Max(0f, Vector3.Dot(v, tangent));
                    leaderSeenAt = Time.time;
                }
                break;
            }
        }
    }

    static PedestrianSpawner[] spawners = new PedestrianSpawner[0];
    static float spawnersFoundAt = -100f;

    void FindWalker(float ahead)
    {
        if (Time.time - spawnersFoundAt > 5f)
        {
            spawners = FindObjectsByType<PedestrianSpawner>(FindObjectsSortMode.None);
            spawnersFoundAt = Time.time;
        }
        float reach = ahead + 5f;
        Vector3 me = transform.position;
        foreach (var spawner in spawners)
        {
            if (spawner == null) continue;
            var walkers = spawner.GetActivePedestrians();
            for (int i = 0; i < walkers.Count; i++)
            {
                var walker = walkers[i];
                if (walker == null) continue;
                Vector3 p = walker.transform.position;
                Vector3 d = p - me; d.y = 0f;
                if (d.sqrMagnitude > reach * reach || Vector3.Dot(d, transform.forward) < 0f) continue;
                float so = path.Project(p, s + ahead * .5f, ahead * .5f + 3f, ahead * .5f + 3f, out float lat);
                if (so < s) continue;
                if (Mathf.Abs(lat - laneShift) > Width * .5f + .9f) continue;
                float gap = so - s - Length * .5f - .4f;
                float current = hasLeader ? leaderS - s - Length * .5f - leaderHalf : float.PositiveInfinity;
                if (gap >= current) continue;
                hasLeader = true; leaderUser = null; leaderS = so; leaderSpeed = 0f; leaderHalf = .4f;
                leaderSeenAt = Time.time;
            }
        }
    }

    // ------------------------------------------------------------ rules at nodes

    void SetStop(float frontStop, StopReason reason, int node)
    {
        if (frontStop >= stopS) return;
        stopS = frontStop; stopReason = reason; stopNode = node;
    }

    void PlanStops(float elapsed)
    {
        stopReason = StopReason.None; stopS = float.PositiveInfinity; stopNode = -1;
        float front = s + Length * .5f;
        float horizon = front + Mathf.Max(70f, speed * speed / (2f * ComfortBrake) + 45f);
        bool yieldingSomewhere = false;

        for (int k = 1; k < route.Count; k++)
        {
            float line = path.LinkEnd(k - 1);
            if (line > horizon) break;
            int node = route[k], from = route[k - 1];
            int next = k + 1 < route.Count ? route[k + 1] : -1;
            TrafficLight light = Graph.GetTrafficLight(from, node);
            bool red = light != null && light.IsRed();

            // A red-light run: told to stop here last look, and now over the line on red.
            // The line is measured afresh: a lane change or the route moving on rebuilds
            // the path, and a distance remembered from the old one would no longer match.
            // Only a car still moving on counts: one standing a little past a line that
            // has shifted (the stop line's setback depends on the route beyond it) is
            // waiting, not running the light.
            bool toldToStopHere = red && redLightNode == node;
            if (toldToStopHere && front > line + 2f && speed > 2f)
            {
                RedLightRunsThisSession++;
                LastRedLightRun = $"{name} {front - line:F1} m over at node {node} speed={speed:F1} tier={tier} " +
                    $"lane={CurrentLane} shift={laneShift:F2} k={k}/{route.Count} deadEnd={routeDeadEnd} at {transform.position}";
                redLightNode = -1;
                toldToStopHere = false;
            }
            // Over the line already: committed to the junction. A driver already braking
            // for this red keeps braking and waits where they are: an overshoot or a
            // shifted line is no licence to carry on into the junction.
            float committed = toldToStopHere ? 8f : red && speed < 3f ? 3f : .3f;
            if (front > line + committed) continue;
            bool amber = light != null && light.currentState == TrafficLight.LightState.Amber;
            if (!amber && amberNode == node) amberNode = -1;
            float distance = line - front;
            bool junction = topology.IsJunction(node);

            if (light != null)
            {
                if (red)
                {
                    // Whether it can still stop is judged with a margin: the next look is
                    // a moment away and real tyres never quite give the full figure.
                    if (toldToStopHere || speed < 2f || TrafficRules.CanStopBefore(speed, distance - speed * .15f, MaxBrake * .85f))
                    {
                        SetStop(line, StopReason.RedLight, node);
                        redLightNode = node;
                        break;
                    }
                }
                else if (amber)
                {
                    // Stop or go is decided once, when the amber is first seen. Re-deciding
                    // every look lets a driver brake, change their mind as the line nears,
                    // and meet the red just short of it.
                    if (amberNode != node)
                    {
                        amberNode = node;
                        amberStop = TrafficRules.StopForAmber(speed, distance, ComfortBrake, Style.reactionTime);
                    }
                    if (amberStop)
                    {
                        SetStop(line, StopReason.Amber, node);
                        break;
                    }
                }
                else if (next >= 0 && TurnSide(from, node, next) > 0 && MustYield(k, true, node, ref yieldingSomewhere, elapsed))
                {
                    SetStop(line, StopReason.GiveWay, node);
                    break;
                }
            }
            else if (junction && next >= 0 && MustYield(k, false, node, ref yieldingSomewhere, elapsed))
            {
                SetStop(line, StopReason.GiveWay, node);
                break;
            }

            if (junction && next >= 0 && !ExitHasRoom(k))
            {
                SetStop(line, StopReason.BlockedBox, node);
                break;
            }
        }
        if (!yieldingSomewhere) { waitAtNodeSeconds = 0f; waitNode = -1; }
        if (redLightNode >= 0 && stopReason != StopReason.RedLight && !RouteContainsAhead(redLightNode)) redLightNode = -1;

        // The end of a road with nowhere further to go.
        if (path.Length - s < 60f && routeDeadEnd)
            SetStop(path.Length - 1f, StopReason.EndOfRoad, -1);

        PlanMissionStop();
    }

    bool RouteContainsAhead(int node)
    {
        for (int k = 1; k < route.Count; k++) if (route[k] == node) return true;
        return false;
    }

    void PlanMissionStop()
    {
        missionKerbShift = 0f;
        if (Mission == null) return;
        if (!Mission.TryGetStop(this, out Vector3 point, out float maxPullIn)) { stopReported = false; return; }
        if (stopReported && Flat(point - reportedStop).sqrMagnitude > 1f) stopReported = false;
        float sp = path.Project(point, s + 60f, 62f, 120f, out float pointLateral);
        if (sp < s - 3f || sp > path.Length - 1f) return;
        float toStop = sp - s;
        // Pull in towards the platform when it is on the kerb side, keeping the
        // body clear of the kerb itself.
        float kerbSide = TrafficLane.SideSign(Graph.DrivesOnLeft);
        if (toStop < 50f && Mathf.Sign(pointLateral) == kerbSide)
        {
            float room = Mathf.Abs(pointLateral) - (Width * .5f + 1.4f);
            missionKerbShift = kerbSide * Mathf.Clamp(room, 0f, Mathf.Max(0f, maxPullIn));
        }
        SetStop(sp + Length * .5f, StopReason.MissionStop, -1);
        if (!stopReported && Mathf.Abs(toStop) < 2f && speed < .4f)
        {
            stopReported = true;
            reportedStop = point;
            Mission.OnStopReached(this);
        }
    }

    /// <summary>
    /// -1 for a turn to the kerb side, +1 for a turn across the oncoming traffic,
    /// 0 for straight on.
    /// </summary>
    int TurnSide(int from, int at, int next)
    {
        float crossY = TurnCross(from, at, next, out float dot);
        if (dot > .85f && Mathf.Abs(crossY) < .3f) return 0;
        return crossY * -TrafficLane.SideSign(Graph.DrivesOnLeft) > 0f ? 1 : -1;
    }

    float TurnCross(int from, int at, int next, out float dot)
    {
        Vector3 inDir = Flat(Graph.GetNodePosition(at) - Graph.GetNodePosition(from)).normalized;
        Vector3 outDir = Flat(Graph.GetNodePosition(next) - Graph.GetNodePosition(at)).normalized;
        dot = Vector3.Dot(inDir, outDir);
        return Vector3.Cross(inDir, outDir).y;
    }

    /// <summary>True when the road arriving from <paramref name="theirFrom"/> joins from this driver's offside.</summary>
    bool FromOffside(int myFrom, int theirFrom, int node)
    {
        Vector3 mine = Flat(Graph.GetNodePosition(node) - Graph.GetNodePosition(myFrom));
        Vector3 theirs = Flat(Graph.GetNodePosition(theirFrom) - Graph.GetNodePosition(node));
        return Vector3.Cross(mine, theirs).y * -TrafficLane.SideSign(Graph.DrivesOnLeft) > 0f;
    }

    bool FromOpposite(int myFrom, int theirFrom, int node)
    {
        Vector3 mine = Flat(Graph.GetNodePosition(node) - Graph.GetNodePosition(myFrom)).normalized;
        Vector3 theirs = Flat(Graph.GetNodePosition(node) - Graph.GetNodePosition(theirFrom)).normalized;
        return Vector3.Dot(mine, theirs) < -.7f;
    }

    static readonly List<Vector3> myCurve = new List<Vector3>(32);
    static readonly List<Vector3> theirCurve = new List<Vector3>(32);

    /// <summary>
    /// Whether to wait at the line of route node <paramref name="k"/>: something
    /// with priority would reach this vehicle's way through the junction within its
    /// critical gap, or is already crossing it.
    /// </summary>
    bool MustYield(int k, bool greenOffsideTurn, int node, ref bool yielding, float elapsed)
    {
        int from = route[k - 1];
        Vector3 nodePosition = Graph.GetNodePosition(node);
        float myRank = topology.ApproachRank(from, node);
        CollectMovementCurve(k, myCurve);
        if (myCurve.Count < 2) return false;

        // Waiting too long with nobody actually in the junction: go (four-way standoffs).
        bool patienceGone = waitNode == node && waitAtNodeSeconds > 6f + (Seed % 5) * .8f;

        bool mustWait = false;
        RoadUser.Query(nodePosition, 80f, nearby);
        for (int i = 0; i < nearby.Count && !mustWait; i++)
        {
            RoadUser other = nearby[i];
            if (other == null || other == user || !other.isActiveAndEnabled) continue;
            TrafficVehicle them = other.Vehicle;
            // Node indices only mean something on the same graph: anything driving
            // another graph (the depot yard's loop) is predicted from its velocity,
            // like the player's bus.
            if (them != null && them.HasRoute && them.Graph == Graph)
            {
                if (!them.TryGetMovement(node, out int theirFrom, out float theirDistance, out bool inBox, out int theirK)) continue;
                if (theirFrom == from) continue; // the same approach: that is a queue, not a conflict
                if (!inBox && them.StopNode == node) continue; // waiting at their own line
                them.CollectMovementCurve(theirK, theirCurve);
                if (!CurvesConflict(myCurve, Width, theirCurve, them.Width)) continue;
                if (inBox) { if (them.speed > .3f || !patienceGone) mustWait = true; continue; }
                if (patienceGone) continue;
                float t = TrafficRules.TimeToArrive(theirDistance, them.speed);
                if (float.IsPositiveInfinity(t)) continue;
                bool theirPriority;
                if (greenOffsideTurn) theirPriority = FromOpposite(from, theirFrom, node);
                else
                {
                    float theirRank = topology.ApproachRank(theirFrom, node);
                    theirPriority = theirRank > myRank + 4f ||
                                    (Mathf.Abs(theirRank - myRank) <= 4f && FromOffside(from, theirFrom, node));
                }
                if (theirPriority && !TrafficRules.GapAccepted(t, Style.criticalGap)) mustWait = true;
            }
            else
            {
                // The player's bus (or anything else without a route): give it the
                // junction whenever its next few seconds cross this vehicle's way.
                Vector3 p = other.transform.position, v = other.Velocity;
                float clearance = Width * .5f + other.width * .5f + .8f;
                float horizon = Style.criticalGap;
                for (float t = 0f; t <= horizon; t += .5f)
                {
                    if (NearCurve(myCurve, p + v * t, clearance + other.length * (t == 0f ? .5f : .25f)))
                    {
                        mustWait = true;
                        break;
                    }
                    if (v.sqrMagnitude < .25f) break;
                }
            }
        }

        if (mustWait)
        {
            yielding = true;
            if (waitNode != node) { waitNode = node; waitAtNodeSeconds = 0f; }
            if (speed < .5f) waitAtNodeSeconds += elapsed;
        }
        return mustWait;
    }

    /// <summary>
    /// Room on the far side of a junction: never drive into the box when the
    /// queue beyond it would leave this vehicle stuck across the junction.
    /// </summary>
    bool ExitHasRoom(int k)
    {
        if (!hasLeader || leaderUser == null) return true;
        float leaderNow = leaderS + leaderSpeed * (Time.time - leaderSeenAt);
        float leaderRear = leaderNow - leaderHalf;
        float line = path.LinkEnd(k - 1), exit = path.LinkStart(k);
        if (leaderRear < line) return true;               // it is still on this side
        if (leaderRear > exit + Length + 2.5f) return true;  // there is room behind it
        return leaderSpeed > 1.5f;
    }

    /// <summary>
    /// This vehicle's movement through <paramref name="node"/>, if it is about to
    /// cross it or is crossing it now.
    /// </summary>
    public bool TryGetMovement(int node, out int from, out float distance, out bool inBox, out int k)
    {
        from = -1; distance = 0f; inBox = false; k = -1;
        if (!HasRoute) return false;
        int last = Mathf.Min(route.Count - 1, 16);
        for (int i = 1; i <= last; i++)
        {
            if (route[i] != node || i + 1 >= route.Count) continue;
            float line = path.LinkEnd(i - 1), exit = path.LinkStart(i);
            float front = s + Length * .5f, rear = s - Length * .5f;
            if (rear > exit + 1f) return false;
            distance = line - front;
            if (distance > 90f) return false;
            inBox = front > line && rear < exit;
            from = route[i - 1];
            k = i;
            return true;
        }
        return false;
    }

    /// <summary>The line this vehicle takes through the junction at route node <paramref name="k"/>.</summary>
    public void CollectMovementCurve(int k, List<Vector3> into)
    {
        into.Clear();
        if (!HasRoute || k < 1 || k >= path.LinkCount) return;
        float start = path.LinkEnd(k - 1) - 1.5f, end = path.LinkStart(k) + 4f;
        into.Add(path.PointAt(start));
        for (int i = 0; i < path.PointCount; i++)
        {
            float d = path.DistanceOf(i);
            if (d <= start) continue;
            if (d >= end) break;
            into.Add(path.Point(i));
        }
        into.Add(path.PointAt(end));
    }

    static bool CurvesConflict(List<Vector3> a, float widthA, List<Vector3> b, float widthB)
    {
        float clearance = (widthA + widthB) * .5f + .3f;
        for (int i = 0; i < a.Count; i++) if (NearCurve(b, a[i], clearance)) return true;
        for (int i = 0; i < b.Count; i++) if (NearCurve(a, b[i], clearance)) return true;
        return false;
    }

    static bool NearCurve(List<Vector3> curve, Vector3 point, float clearance)
    {
        float sqr = clearance * clearance;
        Vector3 p = Flat(point);
        for (int i = 0; i + 1 < curve.Count; i++)
        {
            Vector3 a = Flat(curve[i]), b = Flat(curve[i + 1]);
            Vector3 ab = b - a;
            float lengthSqr = ab.sqrMagnitude;
            float t = lengthSqr > 1e-6f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / lengthSqr) : 0f;
            if ((p - (a + ab * t)).sqrMagnitude < sqr) return true;
        }
        return false;
    }

    // ------------------------------------------------------------ lane changes

    void UpdateLaneChange()
    {
        if (route.Count < 2) return;
        int from = route[0], to = route[1];

        if (pendingLane >= 0)
        {
            if (Time.time < pendingAt) return;
            int lane = pendingLane;
            pendingLane = -1;
            if (LaneChangeSafe(lane)) CommitLane(lane);
            return;
        }

        if (Time.time < nextLaneDecision) return;
        nextLaneDecision = Time.time + .8f + (float)rng.NextDouble() * .6f;
        if (path.PieceAt(s) < 0 || Graph.IsSharedLane(from, to)) return;
        int count = Mathf.Max(1, Graph.GetLaneCount(from, to));
        if (count < 2 || Mathf.Abs(laneShift) > .3f || Mathf.Abs(lateralTarget) > .05f) return;
        if (DistanceToNextJunction() < 30f) return;
        if (stopReason == StopReason.MissionStop && stopS - s < 40f) return;

        int current = lanes[0];
        int required = RequiredLane(from, to);
        int best = -1;
        float bestIncentive = float.NegativeInfinity;
        int[] candidates = { TrafficLane.CentrewardLane(Graph, from, to, current), TrafficLane.KerbwardLane(Graph, from, to, current) };
        for (int c = 0; c < candidates.Length; c++)
        {
            int lane = candidates[c];
            if (lane < 0 || lane == current) continue;
            bool kerbward = c == 1;
            float bias = kerbward ? (Class == VehicleClass.Bus || Class == VehicleClass.Truck ? .8f : .3f) : -.3f;
            if (required >= 0)
            {
                bool towards = Mathf.Abs(lane - required) < Mathf.Abs(current - required);
                bias += towards ? 2.5f : -4f;
            }
            if (EvaluateLane(lane, bias, out float incentive) && incentive > bestIncentive)
            {
                best = lane;
                bestIncentive = incentive;
            }
        }
        if (best < 0) return;
        pendingLane = best;
        pendingAt = Time.time + 1.1f + (float)rng.NextDouble() * .5f;
        pendingSignal = TrafficLane.OffsetDelta(Graph, from, to, current, best) > 0f ? 1 : -1;
    }

    float IdmFor(TrafficVehicle driver, float v, float gap, float approach)
    {
        if (driver != null)
            return Idm.Acceleration(v, driver.desiredSpeed, gap, approach, driver.MaxAccel, driver.ComfortBrake,
                driver.Headway, driver.Style.minGap);
        return Idm.Acceleration(v, Mathf.Max(v, SpeedLimit()), gap, approach, 1.5f, 2f, 1.6f, 2.5f);
    }

    bool EvaluateLane(int lane, float bias, out float incentive)
    {
        incentive = float.NegativeInfinity;
        int from = route[0], to = route[1];
        float delta = TrafficLane.OffsetDelta(Graph, from, to, lanes[0], lane);
        Scan(delta, delta, 50f, 90f, out Neighbour front, out Neighbour behind);
        if (front.gap < .5f || behind.gap < .5f) return false;
        Scan(0f, 0f, 50f, 0f, out _, out Neighbour oldBehind);

        float leaderGap = hasLeader ? leaderS + leaderSpeed * (Time.time - leaderSeenAt) - s - Length * .5f - leaderHalf : float.PositiveInfinity;
        float selfNow = IdmFor(this, speed, hasLeader ? Mathf.Max(.05f, leaderGap) : float.PositiveInfinity, hasLeader ? speed - leaderSpeed : 0f);
        float selfAfter = IdmFor(this, speed, front.found ? front.gap : float.PositiveInfinity, front.found ? speed - front.speed : 0f);

        float newNow = 0f, newAfter = 0f;
        if (behind.found)
        {
            TrafficVehicle follower = behind.user != null ? behind.user.Vehicle : null;
            float v = Mathf.Max(0f, behind.speed);
            float gapToFront = front.found ? behind.gap + Length + front.gap : float.PositiveInfinity;
            newNow = IdmFor(follower, v, gapToFront, front.found ? v - front.speed : 0f);
            newAfter = IdmFor(follower, v, behind.gap, v - speed);
            // The player is not a polite simulation: leave the bus a real gap.
            if (behind.user != null && behind.user.IsPlayerVehicle && (behind.gap < 12f || newAfter < -1.5f)) return false;
        }
        float oldNow = 0f, oldAfter = 0f;
        if (oldBehind.found)
        {
            TrafficVehicle follower = oldBehind.user != null ? oldBehind.user.Vehicle : null;
            float v = Mathf.Max(0f, oldBehind.speed);
            oldNow = IdmFor(follower, v, oldBehind.gap, v - speed);
            oldAfter = IdmFor(follower, v, hasLeader ? oldBehind.gap + Length + Mathf.Max(0f, leaderGap) : float.PositiveInfinity,
                hasLeader ? v - leaderSpeed : 0f);
        }
        float safe = Style.kind == DriverStyle.Kind.Assertive ? 4f : 3f;
        return Mobil.ShouldChange(selfNow, selfAfter, newNow, newAfter, oldNow, oldAfter,
            Style.politeness, Style.laneChangeThreshold, bias, safe, out incentive);
    }

    bool LaneChangeSafe(int lane)
    {
        if (route.Count < 2 || path.PieceAt(s) < 0) return false;
        int from = route[0], to = route[1];
        if (lane < 0 || lane >= Graph.GetLaneCount(from, to)) return false;
        float delta = TrafficLane.OffsetDelta(Graph, from, to, lanes[0], lane);
        Scan(delta, delta, 40f, 40f, out Neighbour front, out Neighbour behind);
        if (front.gap < 1.5f || behind.gap < 2f) return false;
        if (behind.found)
        {
            TrafficVehicle follower = behind.user != null ? behind.user.Vehicle : null;
            float v = Mathf.Max(0f, behind.speed);
            if (!Mobil.IsSafe(IdmFor(follower, v, behind.gap, v - speed), 3.5f)) return false;
            if (behind.user != null && behind.user.IsPlayerVehicle && behind.gap < 12f) return false;
        }
        return true;
    }

    void CommitLane(int lane)
    {
        lanes[0] = lane;
        ReplanLanes();
        RebuildPath();
        LaneChangesThisSession++;
    }

    /// <summary>The lane an upcoming turn or the mission needs on this link, or -1.</summary>
    int RequiredLane(int from, int to)
    {
        if (Mission != null)
        {
            int preferred = Mission.PreferredLane(this, from, to);
            if (preferred >= 0) return preferred;
        }
        for (int k = 1; k + 1 < route.Count; k++)
        {
            float line = path.LinkEnd(k - 1);
            if (line - s > 160f) break;
            if (!topology.IsJunction(route[k])) continue;
            int side = TurnSide(route[k - 1], route[k], route[k + 1]);
            if (side == 0) return -1;
            return side < 0 ? TrafficLane.CruiseLane(Graph, from, to) : TrafficLane.FastestLane(Graph, from, to);
        }
        return -1;
    }

    float DistanceToNextJunction()
    {
        for (int k = 1; k < route.Count; k++)
        {
            float line = path.LinkEnd(k - 1);
            if (line < s) continue;
            if (topology.IsJunction(route[k]) || Graph.GetTrafficLight(route[k - 1], route[k]) != null) return line - s;
            if (line - s > 200f) break;
        }
        return float.PositiveInfinity;
    }

    // ------------------------------------------------------------ overtaking

    bool IsSingleLaneTwoWay(int a, int b)
        => !Graph.IsOneWay(a, b) && !Graph.IsSharedLane(a, b) && Graph.GetLaneCount(a, b) == 1;

    float PassOffset(int from, int to)
        => -TrafficLane.Offset(Graph, to, from, 0) - TrafficLane.Offset(Graph, from, to, lanes[0]);

    static readonly List<Neighbour> laneUsers = new List<Neighbour>(24);

    void UpdateOvertake()
    {
        switch (overtake)
        {
            case OvertakeState.None:
                if (Time.time < nextOvertakeCheck) return;
                nextOvertakeCheck = Time.time + 1.2f + (float)rng.NextDouble();
                TryStartOvertake();
                return;

            case OvertakeState.Out:
            {
                if (overtakeTarget == null || !overtakeTarget.isActiveAndEnabled || Time.time > overtakeEndsAt) { Return(false); return; }
                float targetS = path.Project(overtakeTarget.transform.position, s, 30f, 40f, out _);
                float targetHalf = overtakeTarget.ExtentAlong(path.TangentAt(targetS));
                float rear = s - Length * .5f, front = s + Length * .5f;
                if (rear > targetS + targetHalf + Mathf.Max(3f, speed * .5f)) { Return(true); return; }

                // Oncoming traffic that would arrive before the pass is done: drop back if not yet alongside.
                float remaining = targetS + targetHalf + Mathf.Max(3f, speed * .5f) + Length * .5f - s;
                float closing = Mathf.Max(.5f, speed - Mathf.Max(0f, Vector3.Dot(overtakeTarget.Velocity, path.TangentAt(targetS))));
                float secondsLeft = remaining / closing;
                laneUsers.Clear();
                Scan(passLateral, passLateral, 0f, Mathf.Min(220f, path.Length - s), out _, out _, laneUsers, overtakeTarget);
                foreach (var n in laneUsers)
                {
                    if (n.speed > -.3f || n.s < s) continue;
                    float meet = (n.s - s) / Mathf.Max(.5f, speed - n.speed);
                    if (meet < secondsLeft + 2f && front < targetS - targetHalf + 1f) { Return(false); return; }
                }
                lateralTarget = passLateral;
                return;
            }

            case OvertakeState.Back:
                lateralTarget = missionKerbShift;
                if (Mathf.Abs(laneShift - lateralTarget) < .25f) overtake = OvertakeState.None;
                return;
        }
    }

    void Return(bool completed)
    {
        overtake = OvertakeState.Back;
        overtakeTarget = null;
        lateralTarget = 0f;
        if (completed) OvertakesCompletedThisSession++;
        nextOvertakeCheck = Time.time + 4f;
    }

    bool TryStartOvertake()
    {
        if (!hasLeader || leaderUser == null || Mission != null || crashed || route.Count < 2) return false;
        if (Mathf.Abs(laneShift) > .2f || pendingLane >= 0) return false;
        int from = route[0], to = route[1];
        if (!IsSingleLaneTwoWay(from, to) || path.PieceAt(s) < 0) return false;

        float leaderNow = leaderS + leaderSpeed * (Time.time - leaderSeenAt);
        float gap = leaderNow - s - Length * .5f - leaderHalf;
        if (gap > 30f + speed * 1.2f || leaderSpeed < -.3f) return false;
        float limit = SpeedLimit();
        bool obstacle = leaderSpeed < 1f;
        if (obstacle)
        {
            // A stopped vehicle is only an obstacle when it is not simply queueing.
            if (leaderStoppedFor < 6f) return false;
            TrafficVehicle them = leaderUser.Vehicle;
            if (them != null && (them.StopNode >= 0 || them.Leader != null)) return false;
            if (DistanceToNextJunction() < gap + leaderHalf * 2f + 30f) return false;
        }
        else
        {
            if (!TrafficRules.WorthOvertaking(leaderSpeed, limit * Style.speedFactor, limit)) return false;
            uint hash = (uint)(Seed * 2654435761u) ^ (uint)leaderUser.GetHashCode();
            if ((hash % 1000u) / 1000f >= Style.overtakeWillingness) return false;
        }

        float vMax = obstacle ? Mathf.Min(limit, 8.5f) : limit;
        float seconds = TrafficRules.OvertakeSeconds(speed, Mathf.Max(0f, leaderSpeed), gap, leaderHalf * 2f, Length,
            MaxAccel, vMax, out float distance);
        if (float.IsPositiveInfinity(seconds)) return false;
        float needed = distance + 25f;
        if (path.Length - s < needed + 40f) return false;

        // The whole pass on a straight, plain stretch of two-way road.
        for (int k = 1; k < route.Count; k++)
        {
            float line = path.LinkEnd(k - 1);
            if (line - s > needed) break;
            int node = route[k];
            if (topology.IsJunction(node) || Graph.GetTrafficLight(route[k - 1], node) != null) return false;
            if (k + 1 < route.Count && !IsSingleLaneTwoWay(node, route[k + 1])) return false;
        }
        if (path.HeadingChange(s, s + needed) > 25f) return false;

        float lateralPass = PassOffset(from, to);
        laneUsers.Clear();
        Scan(lateralPass, lateralPass, Length + 15f, Mathf.Min(260f, path.Length - s), out _, out _, laneUsers, leaderUser);
        foreach (var n in laneUsers)
        {
            if (n.s >= s)
            {
                if (n.speed < -.3f) { if (!TrafficRules.OncomingClear(seconds, distance, n.s - s, -n.speed)) return false; }
                else if (n.s - s < needed) return false; // someone already out there going this way
            }
            else if (n.speed > speed - .5f) return false; // someone is overtaking this vehicle
        }

        // Somewhere to come back in: not past the head of a queue.
        laneUsers.Clear();
        Scan(0f, 0f, 0f, gap + leaderHalf * 2f + Length + 14f, out _, out _, laneUsers, leaderUser);
        foreach (var n in laneUsers)
            if (n.s > leaderNow) return false;

        overtake = OvertakeState.Out;
        overtakeTarget = leaderUser;
        passLateral = lateralPass;
        overtakeSpeed = vMax;
        overtakeEndsAt = Time.time + seconds * 1.8f + 5f;
        lateralTarget = passLateral;
        OvertakesStartedThisSession++;
        return true;
    }

    /// <summary>
    /// Back into the lane from the kerb (or from beside it) only with a gap in the
    /// traffic behind: a bus pulling out of its stop waits for the lane to clear.
    /// </summary>
    void HoldPullOut()
    {
        // Only for pulling away from the kerb after a stop: an ordinary lane change
        // checked its gap before it began, and freezing half-way across two lanes
        // (with an emergency stop) is what gets a car rear-ended.
        if (overtake != OvertakeState.None || Mathf.Abs(laneShift) < .6f || Mathf.Abs(lateralTarget) > .05f) return;
        if (Mission == null || speed > .8f || Mathf.Sign(laneShift) != TrafficLane.SideSign(Graph.DrivesOnLeft)) return;
        if (Mathf.Abs(laneShift) > 2.6f) return; // a whole lane over: a lane change, not a pull-out
        Scan(0f, 0f, 45f, 0f, out _, out Neighbour behind);
        // A follower that is itself standing still (queued for the same stop) is no
        // danger, and waiting for it to move first would deadlock the pair.
        if (!behind.found || behind.speed < 1f) return;
        float closing = behind.speed - speed;
        if (behind.gap > 6f && (closing <= .3f || behind.gap / closing > 4f)) return;
        lateralTarget = laneShift;
        SetStop(s + Length * .5f + .2f, StopReason.PullOut, -1);
    }

    // ------------------------------------------------------------ signals and horn

    void UpdateTurnSignal()
    {
        int signal = 0;
        if (crashed || wrecked) signal = 0;
        else if (overtake == OvertakeState.Out) signal = passLateral > 0f ? 1 : -1;
        else if (pendingLane >= 0) signal = pendingSignal;
        else if (Mathf.Abs(lateralTarget - laneShift) > .3f) signal = lateralTarget > laneShift ? 1 : -1;
        else if (missionKerbShift != 0f && stopReason == StopReason.MissionStop) signal = missionKerbShift > 0f ? 1 : -1;
        else
        {
            float reach = Mathf.Max(35f, speed * 4f);
            for (int k = 1; k + 1 < route.Count; k++)
            {
                float line = path.LinkEnd(k - 1);
                if (line - s > reach) break;
                if (s - Length * .5f > path.LinkStart(k)) continue;
                if (!topology.IsJunction(route[k])) continue;
                if (TurnSide(route[k - 1], route[k], route[k + 1]) == 0) break;
                signal = TurnCross(route[k - 1], route[k], route[k + 1], out _) < 0f ? -1 : 1;
                break;
            }
        }
        TurnSignal = signal;
    }

    void MaybeHonk()
    {
        if (Time.time < nextHonk || !hasLeader || leaderUser == null || !leaderUser.IsPlayerVehicle) return;
        if (speed > .5f || stopReason != StopReason.None || leaderStoppedFor < 7f) return;
        // A bus at its stop is doing its job; one blocking a lane anywhere else is not.
        nextHonk = Time.time + TrafficHorn.PerCarCooldownSeconds + (float)rng.NextDouble() * 4f;
        TrafficHorn.TryHonk(transform.position, leaderStoppedFor > 18f, Seed);
    }
}
