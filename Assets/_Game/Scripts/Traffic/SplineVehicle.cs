using UnityEngine;
using System.Collections.Generic;

public class SplineVehicle : MonoBehaviour
{
    static readonly List<SplineVehicle> ActiveSplineVehicles = new List<SplineVehicle>();

    [Header("Graph")]
    public AIRoadGraph roadGraph;
    public int currentNodeIndex = -1;
    public int targetNodeIndex = -1;
    public int previousNodeIndex = -1;
    public int laneIndex = 0;
    /// <summary>Preferred cruising lane on multi-lane roads (2 lanes, 4 lanes, etc.).</summary>
    public int preferredLaneIndex = -1;
    public AIVehicleController.VehicleType vehicleType = AIVehicleController.VehicleType.Car;
    float junctionTurnGraceTimer;

    [Header("Motion")]
    public float speedKmh = 0f;
    public float accelKmhPerSec = 16f;
    public float brakeKmhPerSec = 25f;
    public float turnRate = 7f;
    public float minHeadway = 10f;
    public float redLightStopDistance = 18f;
    public float laneChangeMetersPerSecond = 3.2f;
    public float overtakeSpeedMarginKmh = 10f;
    public float minimumOvertakeSpeedKmh = 22f;
    public float overtakeScanDistanceMeters = 36f;
    public float maximumOvertakeSeconds = 9f;
    public float overtakeCooldownSeconds = 4f;
    /// <summary>Per-driver cruise variation, written by VehiclePool. Matches the full-tier controller.</summary>
    public float desiredSpeedFactor = 1f;
    /// <summary>This car's driver, shared with its full-tier controller. Written by VehiclePool.</summary>
    public DriverProfile driver = DriverProfile.Default;
    int signalCommittedFrom = -1, signalCommittedTo = -1;
    bool holdingForSignal;
    /// <summary>Measured body width, written by VehiclePool. The spline tier uses it for the road-edge rail.</summary>
    public float vehicleWidth = 2f;
    /// <summary>Measured body length, written by VehiclePool. Junction approach and
    /// signal clearance must scale with a bus, not a hatchback.</summary>
    public float vehicleLength = 4.2f;

    [Header("Path Cache")]
    public int lookaheadNodes = 8;
    /// <summary>
    /// Seconds between movement and perception steps. VehiclePool raises this for
    /// vehicles far from the bus; zero keeps the original per-frame update. The
    /// step is accumulated rather than skipped, so average speed is unchanged.
    /// </summary>
    [Tooltip("0 = every frame. The pool sets 0.05-0.1 s for distant vehicles.")]
    public float updateIntervalSeconds = 0f;
    float updateAccumulator;
    /// <summary>Return to the slow/nearside lane after a pass when it is safe.</summary>
    public bool returnToCruiseLane = true;
    /// <summary>Grace period after spawning or a tier change before ordinary lane discipline starts.</summary>
    public float laneDisciplineDelaySeconds = 1.5f;
    float emergencyYieldSeconds;
    float stuckSeconds;
    float laneShift;
    float laneShiftTarget;
    float overtakeTimer;
    float overtakeCooldown;
    int overtakeLaneIndex = -1;
    bool returningToCruiseLane;
    float laneDisciplineTimer;
    TrafficParticipant passTarget;
    Vector3 lastProgressPosition;
    public bool IsOvertaking { get; private set; }
    /// <summary>True while the controller is actively slowing or holding at a stop.</summary>
    public bool IsBraking { get; private set; }

    /// <summary>
    /// True while an intentional lane shift is settling: a pass, a turn-lane
    /// change, a kerb shift or a return to the cruise lane. The body is between
    /// two lane lines during that window, so lane-keeping audits must not count
    /// it as drift.
    /// </summary>
    public bool IsChangingLane => IsOvertaking || Mathf.Abs(laneShift) > .05f;
    /// <summary>Indicator: -1 left, 1 right, 0 none. Read by the traffic lamps.</summary>
    public int TurnSignal { get; private set; }
    float signalHoldTimer;
    int heldSignal;
    public static void NotifyEmergency(Vector3 source, float radius, float seconds)
    {
        foreach (var vehicle in ActiveSplineVehicles)
            if (vehicle != null && (vehicle.transform.position - source).sqrMagnitude < radius * radius) vehicle.emergencyYieldSeconds = seconds;
    }
    readonly Queue<int> cachedPath = new Queue<int>();

    void OnEnable()
    {
        if (!ActiveSplineVehicles.Contains(this))
            ActiveSplineVehicles.Add(this);
        lastProgressPosition = transform.position;
    }

    void OnDisable()
    {
        ActiveSplineVehicles.Remove(this);
    }

    /// <summary>The driver's call at the signal ahead; a "go" on amber is latched for this approach.</summary>
    bool MustStopForSignalAhead(float distanceToStopLine, float speedMs)
    {
        TrafficLight light = roadGraph.GetTrafficLight(currentNodeIndex, targetNodeIndex);
        if (light == null || light.currentState == TrafficLight.LightState.Green)
        {
            signalCommittedFrom = signalCommittedTo = -1;
            return false;
        }
        if (signalCommittedFrom == currentNodeIndex && signalCommittedTo == targetNodeIndex) return false;
        if (vehicleType == AIVehicleController.VehicleType.Emergency) return light.IsRed();

        bool stop = DriverBehaviour.MustStopForSignal(light.currentState, light.SecondsInState,
            distanceToStopLine, speedMs, driver, brakeKmhPerSec / 3.6f);
        if (!stop) { signalCommittedFrom = currentNodeIndex; signalCommittedTo = targetNodeIndex; }
        return stop;
    }

    public void Init(AIRoadGraph graph, int currentNode, int targetNode, int lane, float initialSpeedKmh, int previousNode = -1)
    {
        roadGraph = graph;
        currentNodeIndex = currentNode;
        targetNodeIndex = targetNode;
        previousNodeIndex = previousNode;
        laneIndex = lane;
        preferredLaneIndex = lane;
        speedKmh = Mathf.Max(0f, initialSpeedKmh);
        ResetLaneChange();
        RebuildPath();
    }

    /// <summary>Clears a pass or yield offset when the body is re-homed or tier-changed.</summary>
    public void ResetLaneChange()
    {
        IsBraking = false;
        laneShift = 0f;
        laneShiftTarget = 0f;
        IsOvertaking = false;
        returningToCruiseLane = false;
        passTarget = null;
        overtakeLaneIndex = -1;
        overtakeTimer = 0f;
        overtakeCooldown = 0f;
        emergencyYieldSeconds = 0f;
        junctionTurnGraceTimer = 0f;
        signalCommittedFrom = signalCommittedTo = -1;
        holdingForSignal = false;
        laneDisciplineTimer = Mathf.Max(0f, laneDisciplineDelaySeconds);
    }

    public void SetVelocityWorld(Vector3 velocity)
    {
        speedKmh = velocity.magnitude * 3.6f;
    }

    public Vector3 GetVelocityWorld()
    {
        return transform.forward * (speedKmh / 3.6f);
    }

    void Update()
    {
        float dt = ConsumeStep(ref updateAccumulator, Time.deltaTime, updateIntervalSeconds);
        if (dt <= 0f)
            return;
        Simulate(dt);
    }

    /// <summary>
    /// Accumulates frame time and returns the step to simulate with, or zero
    /// while a coarse cadence has not elapsed yet. Pure, so the cadence can be
    /// checked without a frame. A zero interval means every frame, which is what
    /// the near tier keeps.
    /// </summary>
    public static float ConsumeStep(ref float accumulated, float deltaTime, float intervalSeconds)
    {
        if (intervalSeconds <= 0.001f)
        {
            accumulated = 0f;
            return deltaTime;
        }

        accumulated += Mathf.Max(0f, deltaTime);
        if (accumulated < intervalSeconds)
            return 0f;

        float step = accumulated;
        accumulated = 0f;
        return step;
    }

    float surfaceRailTimer;

    /// <summary>Cadenced correction onto the drawn road; see the full tier's copy.</summary>
    Vector3 RailToDrawnAsphalt(Vector3 position, float bodyHalfWidth, float dt)
    {
        surfaceRailTimer -= dt;
        if (surfaceRailTimer > 0f) return position;
        surfaceRailTimer = TrafficLane.SurfaceRailIntervalSeconds;

        Vector3 corrected = TrafficLane.ClampToSurface(TrafficLane.RuntimeSurface, position, bodyHalfWidth);
        if ((corrected - position).sqrMagnitude <= .0001f) return position;

        transform.position = corrected;
        return corrected;
    }

    void Simulate(float dt)
    {
        if (roadGraph == null || !roadGraph.IsValidNode(currentNodeIndex))
            return;

        EnsureTargetNode();
        if (!roadGraph.IsValidNode(targetNodeIndex))
            return;

        // Match the near-field controller: lanes belong to the directed
        // edge, so clamp after a turn onto a road with fewer lanes.
        laneIndex = Mathf.Clamp(laneIndex, 0, Mathf.Max(1, roadGraph.GetLaneCount(currentNodeIndex, targetNodeIndex)) - 1);

        Vector3 nodeA = roadGraph.GetNodePosition(currentNodeIndex);
        Vector3 nodeB = roadGraph.GetNodePosition(targetNodeIndex);
        Vector3 segment = nodeB - nodeA;
        segment.y = 0f;
        if (segment.sqrMagnitude < .0001f) return;
        segment.Normalize();
        emergencyYieldSeconds = Mathf.Max(0f, emergencyYieldSeconds - dt);

        float distanceToJunction = Vector3.Distance(transform.position, nodeB);
        float desired = roadGraph.GetSpeedLimitKmh(currentNodeIndex, targetNodeIndex) *
                        DriverBehaviour.ClampSpeedFactor(desiredSpeedFactor);
        if (vehicleType != AIVehicleController.VehicleType.Emergency)
            desired *= RushHour.SpeedFactor(RushHour.Volume);
        // Slow for the exit this car has already planned, not the shallowest exit
        // the junction happens to offer.
        int plannedNext = cachedPath.Count > 0 ? cachedPath.Peek() : -1;
        float turnAngle = roadGraph.IsValidNode(plannedNext)
            ? roadGraph.GetTurnAngle(currentNodeIndex, targetNodeIndex, plannedNext)
            : roadGraph.GetLikelyTurnAngle(targetNodeIndex, segment, previousNodeIndex);
        float turnFactor = RealismRules.TurnSpeedFactor(turnAngle);
        if (turnFactor < .999f)
        {
            float approach = Mathf.Clamp(speedKmh / 3.6f * 1.8f + vehicleLength, 10f, 60f);
            desired = RealismRules.ApproachSpeedKmh(desired, desired * turnFactor,
                distanceToJunction, approach);
        }
        UpdateLaneIntent(desired, dt);
        laneShift = AIVehicleController.StepLaneChange(laneShift, laneShiftTarget,
            laneChangeMetersPerSecond, dt);

        float signedTurn = roadGraph.IsValidNode(plannedNext)
            ? DriverBehaviour.SignedTurnAngle(nodeB - nodeA, roadGraph.GetNodePosition(plannedNext) - nodeB)
            : 0f;
        int signal = DriverBehaviour.SignalFor(laneShiftTarget - laneShift, signedTurn, distanceToJunction, speedKmh);
        if (signal != 0) { heldSignal = signal; signalHoldTimer = .8f; }
        else if (signalHoldTimer > 0f) { signalHoldTimer -= dt; signal = heldSignal; }
        TurnSignal = signal;

        // The same lane line as the near-field controller: a lane point at each
        // end of this link, and a lookahead on it, so a low-detail car also stays in
        // its lane instead of cutting diagonally towards the next junction.
        LaneFrame frame = TrafficLane.Frame(roadGraph, currentNodeIndex, targetNodeIndex,
            laneIndex, laneShift);
        Vector3 laneA = frame.IsValid ? frame.Start : nodeA;
        Vector3 laneB = frame.IsValid ? frame.End : nodeB;
        Vector3 laneDir = frame.IsValid ? frame.Direction : segment;
        float laneLength = frame.IsValid ? frame.Length : 0f;
        float along = frame.IsValid ? frame.AlongOf(transform.position) : 1f;
        float lookahead = Mathf.Clamp(speedKmh / 3.6f * 1.1f, 4f, 12f) + vehicleLength * .5f;
        // Near the junction the steering point carries on into the road this car
        // will turn onto. Stopping it at the stop line is what spun waiting cars
        // sideways towards their lane offset.
        LaneFrame exitFrame = default;
        bool aimOnExit = frame.IsValid && along * laneLength + lookahead > laneLength && roadGraph.IsValidNode(plannedNext);
        if (aimOnExit)
            exitFrame = TrafficLane.Frame(roadGraph, targetNodeIndex, plannedNext,
                TrafficLane.ResolveExitLane(roadGraph, currentNodeIndex, targetNodeIndex, plannedNext, laneIndex));
        aimOnExit &= exitFrame.IsValid;
        Vector3 target = frame.IsValid
            ? VehicleKinematics.PursuitPoint(frame, along * laneLength, lookahead, exitFrame)
            : laneA + laneDir * Mathf.Min(laneLength, along * laneLength + lookahead);
        float targetY = frame.IsValid ? Mathf.Lerp(laneA.y, laneB.y, along) : nodeA.y;
        target.y = targetY;

        junctionTurnGraceTimer = Mathf.Max(0f, junctionTurnGraceTimer - dt);
        Vector3 right = Vector3.Cross(Vector3.up, segment);
        float bodyHalfWidth = Mathf.Max(.6f, vehicleWidth * .5f);
        // Same rail as the near-field tier, and likewise never switched off: it is
        // measured to the nearest point of this link's asphalt (and the exit link in
        // the junction mouth), so a corner is steered, not cut over the kerb.
        transform.position = TrafficLane.ClampToRoad(roadGraph, currentNodeIndex, targetNodeIndex,
            plannedNext, transform.position, bodyHalfWidth);
        // Same drawn-asphalt rail as the full tier: the graph can model a link the mesh
        // never paved, and a low-detail car must not be the one seen driving across it.
        transform.position = RailToDrawnAsphalt(transform.position, bodyHalfWidth, dt);

        // Centre on this link's lane while aiming along it; once the point is on the
        // exit road the error against this link is just the turn itself.
        if (!aimOnExit)
            target -= right * Vector3.Dot(transform.position - laneA, right) * AIVehicleController.LaneCenteringGain;
        target.y = targetY;

        Vector3 to = laneB - transform.position;
        to.y = 0f;
        float dist = to.magnitude;
        Vector3 dir = target - transform.position;
        dir.y = 0f;
        if (dir.sqrMagnitude < .0001f) dir = segment;
        else dir.Normalize();

        // Mirror the near-field controller: a steering line behind or far to the
        // side of the body is a hard turn. Without this the spline tier kept its
        // cruise speed and slid sideways across the road while it swung round.
        desired = AIVehicleController.HardTurnSpeedLimitKmh(desired,
            Vector3.Dot(transform.forward, dir));

        if (emergencyYieldSeconds > 0f) desired = Mathf.Min(desired, 8f);
        // Same driver decision as the near-field tier (amber, and a red-runner's
        // first instant of red). Looked at from far enough out to stop gently.
        holdingForSignal = false;
        {
            float signalClearance = vehicleLength * .5f + 3f;
            float signalSpeedMs = speedKmh / 3.6f;
            float signalLookahead = Mathf.Min(80f, Mathf.Max(redLightStopDistance + vehicleLength,
                signalClearance + signalSpeedMs * signalSpeedMs / 3f));
            if (distanceToJunction <= signalLookahead &&
                MustStopForSignalAhead(distanceToJunction - signalClearance, signalSpeedMs))
            {
                holdingForSignal = true;
                desired = Mathf.Min(desired, RealismRules.StoppingSpeedKmh(
                    distanceToJunction, signalClearance, brakeKmhPerSec / 3.6f * 0.65f));
            }
        }

        // The same "never block the box" rule as the full tier: hold at the stop
        // line while the far side of the junction has no room for this body.
        if (roadGraph.IsValidNode(plannedNext))
        {
            float junctionClearance = vehicleLength * .5f + 2f;
            if (distanceToJunction <= junctionClearance + minHeadway + 6f)
            {
                int exitLane = Mathf.Clamp(laneIndex, 0,
                    Mathf.Max(1, roadGraph.GetLaneCount(targetNodeIndex, plannedNext)) - 1);
                LaneFrame exit = TrafficLane.Frame(roadGraph, targetNodeIndex, plannedNext, exitLane);
                if (exit.IsValid)
                {
                    Vector3 exitPoint = exit.Start + exit.Direction * Mathf.Min(8f, exit.Length * .5f);
                    if (!TrafficParticipant.IsSpawnAreaClear(exitPoint,
                            vehicleLength * .5f + 3.5f, transform))
                        desired = Mathf.Min(desired, RealismRules.StoppingSpeedKmh(
                            distanceToJunction, junctionClearance, brakeKmhPerSec / 3.6f * 0.65f));
                }
            }
        }
        if (IsOvertaking)
            desired = Mathf.Min(desired, AIVehicleController.OvertakeSpeedKmh(desired,
                passTarget != null ? passTarget.SpeedKmh : 0f,
                overtakeSpeedMarginKmh, minimumOvertakeSpeedKmh));

        bool clearOfTarget = passTarget == null ||
            TrafficParticipant.IsLateralClear(transform, passTarget.transform);
        Transform ignore = IsOvertaking && passTarget != null && clearOfTarget
            ? passTarget.transform : null;
        float frontLimited = TrafficParticipant.LimitSpeed(transform, desired,
            Mathf.Max(1.6f, 5f * Mathf.Clamp(driver.gapScale, 0.4f, 2f)),
            brakeKmhPerSec / 3.6f * 0.65f, ignore);
        IsBraking = frontLimited < speedKmh - 0.1f ||
                    (frontLimited <= 0.5f && speedKmh <= 1f);
        float rate = frontLimited < speedKmh ? brakeKmhPerSec
            : accelKmhPerSec * Mathf.Clamp(driver.accelScale, 0.5f, 1.6f);
        speedKmh = Mathf.MoveTowards(speedKmh, frontLimited, rate * dt);

        float speedMs = speedKmh / 3.6f;
        // A car travels the way it faces and only turns while it rolls.
        Vector3 heading = VehicleKinematics.SteerHeading(transform.forward, dir, speedMs, vehicleLength, turnRate, dt);
        Vector3 nextPos = transform.position + heading * (speedMs * dt);
        nextPos.y = Mathf.MoveTowards(transform.position.y, targetY, 6f * dt);
        transform.position = nextPos;

        // Post-movement road clamp: MoveTowards can carry a body onto the verge.
        // Snap it back onto the drawn tarmac every frame.
        if (TrafficLane.RuntimeSurface != null && !TrafficLane.RuntimeSurface.IsEmpty)
        {
            Vector3 afterMove = transform.position;
            Vector3 clamped = TrafficLane.ClampToSurface(TrafficLane.RuntimeSurface, afterMove, bodyHalfWidth);
            if ((clamped - afterMove).sqrMagnitude > .0001f)
            {
                clamped.y = targetY;
                transform.position = clamped;
            }
        }

        var splineRb = GetComponent<Rigidbody>();
        if (splineRb != null && splineRb.isKinematic)
            splineRb.position = transform.position;

        UpdateStuckRecovery(dt);

        if (heading.sqrMagnitude > 0.001f)
        {
            transform.rotation = Quaternion.LookRotation(heading, Vector3.up);
            if (splineRb != null && splineRb.isKinematic)
                splineRb.rotation = transform.rotation;
        }

        // A car that cuts the corner on its curve passes the end line without
        // touching the lane point; crossing the line is arriving too.
        if (dist <= 3.5f || (frame.IsValid && VehicleKinematics.PastEnd(frame, transform.position) > -.5f))
        {
            int prev = currentNodeIndex;
            int curr = targetNodeIndex;
            previousNodeIndex = prev;
            currentNodeIndex = curr;
            EnsureTargetNode(forceAdvance: true);
            int next = targetNodeIndex;
            int oldLane = laneIndex;

            if (roadGraph != null && roadGraph.IsValidNode(curr) && roadGraph.IsValidNode(next))
            {
                laneIndex = TrafficLane.ResolveExitLane(roadGraph, prev, curr, next, oldLane);
                // Re-choose the preference for the new link. A lane index means a different
                // place on a one-way link than on a two-way one, so carrying the old index
                // over sent a kerb-lane driver to the fast lane after every such turn.
                preferredLaneIndex = -1;
                preferredLaneIndex = GetEffectivePreferredLane(roadGraph.GetLaneCount(curr, next));
            }

            junctionTurnGraceTimer = 2.0f;
            if (!IsOvertaking && emergencyYieldSeconds <= 0f) laneShiftTarget = 0f;
        }
    }

    void UpdateStuckRecovery(float dt)
    {
        float moved = Vector3.Distance(transform.position, lastProgressPosition); lastProgressPosition = transform.position;
        bool legitimateStop = emergencyYieldSeconds > 0f || holdingForSignal || roadGraph.IsRedSignal(currentNodeIndex, targetNodeIndex) || TrafficParticipant.HasVehicleAhead(transform, minHeadway + 2f);
        if (moved > 0.025f || speedKmh > 1.5f || legitimateStop) { stuckSeconds = 0f; return; }
        stuckSeconds += dt;
        if (stuckSeconds >= 18f)
        {
            cachedPath.Clear();
            int next = roadGraph != null ? roadGraph.GetRandomNextNode(currentNodeIndex, previousNodeIndex) : -1;
            if (roadGraph != null && roadGraph.IsValidNode(next)) targetNodeIndex = next;
            stuckSeconds = 0f;
        }
    }

    /// <summary>
    /// Cheap-tier counterpart of the near-field controller's intent pass. The spline body
    /// still steers to one lane line, but the line may temporarily sit in the
    /// offside lane so a slow or stopped vehicle can be passed without a near-field
    /// body forcing it to a crawl.
    /// </summary>
    void UpdateLaneIntent(float desiredKmh, float dt)
    {
        overtakeCooldown = Mathf.Max(0f, overtakeCooldown - dt);
        laneDisciplineTimer = Mathf.Max(0f, laneDisciplineTimer - dt);
        int laneCount = Mathf.Max(1, roadGraph.GetLaneCount(currentNodeIndex, targetNodeIndex));
        laneIndex = Mathf.Clamp(laneIndex, 0, laneCount - 1);
        float shiftLimit = Mathf.Max(3f, roadGraph.GetLaneWidth(currentNodeIndex, targetNodeIndex));
        float distanceToJunction = Vector3.Distance(transform.position,
            roadGraph.GetNodePosition(targetNodeIndex));

        if (emergencyYieldSeconds > 0f)
        {
            laneShiftTarget = AIVehicleController.KerbShift(roadGraph, currentNodeIndex,
                targetNodeIndex, laneIndex, shiftLimit);
            return;
        }

        if (IsOvertaking)
        {
            overtakeTimer += dt;
            bool targetGone = passTarget == null || !passTarget.isActiveAndEnabled;
            bool passed = !targetGone &&
                Vector3.Dot(transform.forward, passTarget.transform.position - transform.position) < -5f;
            bool tooCloseToJunction = distanceToJunction < 7f;
            bool laneGone = overtakeLaneIndex < 0 || overtakeLaneIndex >= laneCount;
            // A leader that has picked its speed back up leaves nothing to pass.
            bool targetOutpaced = !targetGone && passTarget.SpeedKmh >= desiredKmh - 4f;
            if (targetGone || passed || tooCloseToJunction || targetOutpaced ||
                roadGraph.IsRedSignal(currentNodeIndex, targetNodeIndex) || laneGone ||
                overtakeTimer >= Mathf.Max(2f, maximumOvertakeSeconds))
            {
                EndOvertake();
                return;
            }

            // The passing lane is a committed lane now. Keep it until the slow
            // vehicle is behind and the return lane is clear.
            laneShiftTarget = 0f;
            return;
        }

        if (returningToCruiseLane && TryReturnToCruiseLane(distanceToJunction))
            return;

        if (Mathf.Abs(laneShift) > .05f)
        {
            laneShiftTarget = 0f;
            return;
        }

        // No lane changes inside a red light's stop zone: a queue that shuffles
        // sideways while it waits ends up straddling two lanes and the kerb.
        if (roadGraph.IsRedSignal(currentNodeIndex, targetNodeIndex) &&
            distanceToJunction < Mathf.Max(18f, vehicleLength * 2f + speedKmh / 3.6f))
        {
            laneShiftTarget = 0f;
            return;
        }

        int nextNode = cachedPath.Count > 0 ? cachedPath.Peek() : -1;
        if (roadGraph != null && distanceToJunction < 55f)
        {
            if (nextNode < 0)
                nextNode = roadGraph.GetRandomNextNode(targetNodeIndex, currentNodeIndex);
            if (nextNode >= 0 && laneDisciplineTimer <= 0f && !IsOvertaking && Mathf.Abs(laneShift) < 0.05f)
            {
                int turnLane = TrafficLane.ResolveTurnLane(roadGraph, currentNodeIndex, targetNodeIndex, nextNode);
                if (turnLane >= 0 && turnLane < laneCount && turnLane != laneIndex)
                {
                    int step = turnLane > laneIndex ? 1 : -1;
                    int nextLane = laneIndex + step;
                    float side = AIVehicleController.LaneOffsetDelta(roadGraph, currentNodeIndex, targetNodeIndex, laneIndex, nextLane);
                    float clearLength = Mathf.Max(16f, speedKmh / 3.6f + 6f);
                    if (Mathf.Abs(side) > 0.05f && TrafficParticipant.PassingLaneClear(transform, side, clearLength))
                    {
                        BeginLaneChange(nextLane);
                        return;
                    }
                }
            }
        }

        if (overtakeCooldown <= 0f && !roadGraph.IsRedSignal(currentNodeIndex, targetNodeIndex) &&
            RealismRules.HasOvertakeRunway(distanceToJunction, speedKmh))
        {
            int passLane = AIVehicleController.PassingLaneIndex(roadGraph, currentNodeIndex,
                targetNodeIndex, laneIndex);
            if (passLane < 0 && (roadGraph.IsOneWay(currentNodeIndex, targetNodeIndex) || laneCount >= 3))
                passLane = AIVehicleController.KerbLaneIndex(roadGraph, currentNodeIndex, targetNodeIndex, laneIndex);

            if (passLane >= 0 && passLane < laneCount && passLane != laneIndex)
            {
                float scan = Mathf.Max(18f, overtakeScanDistanceMeters + speedKmh / 3.6f * .8f);
                float halfLane = Mathf.Max(1.65f,
                    roadGraph.GetLaneWidth(currentNodeIndex, targetNodeIndex) * .5f);
                if (TrafficParticipant.TryFindAhead(transform, scan, halfLane,
                        out TrafficParticipant leader, out float gap) &&
                    AIVehicleController.ShouldStartOvertake(desiredKmh, leader.SpeedKmh, gap,
                        minHeadway * Mathf.Max(0.3f, driver.overtakeEagerness), true, distanceToJunction))
                {
                    float passSide = AIVehicleController.LaneOffsetDelta(roadGraph,
                        currentNodeIndex, targetNodeIndex, laneIndex, passLane);
                    float clearLength = Mathf.Max(25f, speedKmh / 3.6f * 1.4f + 12f);
                    if (Mathf.Abs(passSide) > .05f &&
                        TrafficParticipant.PassingLaneClear(transform, passSide, clearLength))
                    {
                        StartOvertake(leader, passLane);
                        return;
                    }
                }
            }
        }

        // Multi-lane cruising and lane balance for the spline tier
        int targetPreferred = GetEffectivePreferredLane(laneCount);
        if (laneDisciplineTimer <= 0f && laneCount > 1 &&
            distanceToJunction > Mathf.Max(12f, vehicleLength * 1.8f))
        {
            if (targetPreferred != laneIndex)
            {
                int step = targetPreferred > laneIndex ? 1 : -1;
                int stepLane = laneIndex + step;
                float side = AIVehicleController.LaneOffsetDelta(roadGraph, currentNodeIndex,
                    targetNodeIndex, laneIndex, stepLane);
                float clearLength = Mathf.Max(18f, speedKmh / 3.6f + 8f);
                if (Mathf.Abs(side) > .05f &&
                    TrafficParticipant.PassingLaneClear(transform, side, clearLength))
                {
                    BeginLaneChange(stepLane);
                    return;
                }
            }
        }

        laneShiftTarget = 0f;
    }

    int GetEffectivePreferredLane(int laneCount)
    {
        if (preferredLaneIndex >= 0 && preferredLaneIndex < laneCount)
            return preferredLaneIndex;
        preferredLaneIndex = TrafficLane.PickLaneForVehicle(roadGraph, currentNodeIndex, targetNodeIndex,
            vehicleType, desiredSpeedFactor, transform.GetHashCode());
        return preferredLaneIndex;
    }

    void StartOvertake(TrafficParticipant leader, int passLane)
    {
        IsOvertaking = true;
        returningToCruiseLane = false;
        passTarget = leader;
        overtakeLaneIndex = passLane;
        overtakeTimer = 0f;
        BeginLaneChange(passLane);
        laneShiftTarget = 0f;
    }

    void EndOvertake()
    {
        IsOvertaking = false;
        passTarget = null;
        overtakeLaneIndex = -1;
        laneShiftTarget = 0f;
        overtakeCooldown = Mathf.Max(0f, overtakeCooldownSeconds) / Mathf.Max(0.3f, driver.overtakeEagerness);
        returningToCruiseLane = roadGraph != null &&
            roadGraph.IsValidNode(currentNodeIndex) && roadGraph.IsValidNode(targetNodeIndex);
    }

    /// <summary>Persisted lane change: move the lane index, keep the pose with a decaying offset.</summary>
    void BeginLaneChange(int targetLane)
    {
        if (roadGraph == null || !roadGraph.IsValidNode(currentNodeIndex) ||
            !roadGraph.IsValidNode(targetNodeIndex))
            return;
        int lanes = Mathf.Max(1, roadGraph.GetLaneCount(currentNodeIndex, targetNodeIndex));
        if (targetLane < 0 || targetLane >= lanes || targetLane == laneIndex)
            return;

        // Ease across from the old lane line to the new one, using the shared
        // offset geometry for both instead of a second local computation.
        laneShift -= TrafficLane.OffsetDelta(roadGraph, currentNodeIndex, targetNodeIndex,
            laneIndex, targetLane);
        laneIndex = targetLane;
        laneShiftTarget = 0f;
    }

    bool TryReturnToCruiseLane(float distanceToJunction)
    {
        if (roadGraph == null || !roadGraph.IsValidNode(currentNodeIndex) ||
            !roadGraph.IsValidNode(targetNodeIndex))
        {
            returningToCruiseLane = false;
            return false;
        }

        int lanes = Mathf.Max(1, roadGraph.GetLaneCount(currentNodeIndex, targetNodeIndex));
        int targetLane = (returnToCruiseLane || vehicleType == AIVehicleController.VehicleType.Bus || vehicleType == AIVehicleController.VehicleType.Truck)
            ? AIVehicleController.CruiseLaneIndex(roadGraph, currentNodeIndex, targetNodeIndex)
            : GetEffectivePreferredLane(lanes);
        if (targetLane == laneIndex || lanes <= 1)
        {
            returningToCruiseLane = false;
            return false;
        }

        if (Mathf.Abs(laneShift) > .35f || distanceToJunction < 8f)
            return true;

        float side = AIVehicleController.LaneOffsetDelta(roadGraph, currentNodeIndex,
            targetNodeIndex, laneIndex, targetLane);
        float clearLength = Mathf.Max(18f, speedKmh / 3.6f + 8f);
        if (Mathf.Abs(side) > .05f &&
            TrafficParticipant.PassingLaneClear(transform, side, clearLength))
        {
            BeginLaneChange(targetLane);
            returningToCruiseLane = false;
            laneShiftTarget = 0f;
        }
        return true;
    }

    void EnsureTargetNode(bool forceAdvance = false)
    {
        if (roadGraph == null) return;

        bool invalid = !roadGraph.IsValidNode(targetNodeIndex) || targetNodeIndex == currentNodeIndex;
        if (forceAdvance || invalid)
        {
            if (cachedPath.Count == 0)
                RebuildPath();
            if (cachedPath.Count > 0)
                targetNodeIndex = cachedPath.Dequeue();
            else
                targetNodeIndex = roadGraph.GetRandomNextNode(currentNodeIndex, previousNodeIndex);

            if (targetNodeIndex == currentNodeIndex)
                targetNodeIndex = roadGraph.GetRandomNextNode(currentNodeIndex, -1);
        }
    }

    void RebuildPath()
    {
        cachedPath.Clear();
        if (roadGraph == null || !roadGraph.IsValidNode(currentNodeIndex))
            return;

        // The queue starts after the current target. Walk the chain with the node
        // just left excluded, so a two-way road does not make the cached path
        // alternate backwards and forwards at every segment.
        int cursor = roadGraph.IsValidNode(targetNodeIndex) && targetNodeIndex != currentNodeIndex
            ? targetNodeIndex
            : currentNodeIndex;
        int previous = cursor == targetNodeIndex ? currentNodeIndex : previousNodeIndex;
        for (int i = 0; i < lookaheadNodes; i++)
        {
            int next = roadGraph.GetRandomNextNode(cursor, previous);
            if (!roadGraph.IsValidNode(next))
                break;
            cachedPath.Enqueue(next);
            previous = cursor;
            cursor = next;
        }
    }
}
