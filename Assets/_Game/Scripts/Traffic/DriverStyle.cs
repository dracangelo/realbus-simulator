using UnityEngine;

/// <summary>
/// How one driver drives: the parameters of the car-following model (see
/// <see cref="Idm"/>), of lane changing (see <see cref="Mobil"/>) and of the
/// judgement calls at junctions. Every driver obeys the law; the styles differ
/// in margins, not in whether they run a red light. Only an assertive driver
/// may drift up to five percent over the limit, about what enforcement tolerates.
/// </summary>
public struct DriverStyle
{
    public enum Kind { Cautious, Normal, Assertive }

    public Kind kind;
    /// <summary>Share of the speed limit this driver aims for.</summary>
    public float speedFactor;
    /// <summary>Following gap in seconds (the "two-second rule" is 2).</summary>
    public float timeHeadway;
    /// <summary>Bumper-to-bumper gap kept when stopped, metres.</summary>
    public float minGap;
    /// <summary>Multiplier on the vehicle's maximum acceleration.</summary>
    public float accelScale;
    /// <summary>Multiplier on the vehicle's comfortable braking.</summary>
    public float brakeScale;
    /// <summary>How much other drivers' braking counts when this one changes lane (0..1).</summary>
    public float politeness;
    /// <summary>Gain in acceleration, m/s², a lane change must buy before it is worth making.</summary>
    public float laneChangeThreshold;
    /// <summary>0 never overtakes on a two-way road, 1 overtakes whenever it is safe and legal.</summary>
    public float overtakeWillingness;
    /// <summary>Seconds from a light turning green, or a hazard appearing, to the driver acting.</summary>
    public float reactionTime;
    /// <summary>Gap in seconds this driver needs in priority traffic before pulling out of a side road.</summary>
    public float criticalGap;

    public static DriverStyle Normal => For(Kind.Normal, VehicleClass.Car, .5f);

    /// <summary>A driver drawn from a realistic mix: a quarter cautious, a fifth assertive.</summary>
    public static DriverStyle Roll(int seed, VehicleClass type)
    {
        var random = new System.Random(seed);
        double pick = random.NextDouble();
        Kind kind = pick < .25 ? Kind.Cautious : pick < .8 ? Kind.Normal : Kind.Assertive;
        return For(kind, type, (float)random.NextDouble());
    }

    /// <summary>The style for one kind of driver; <paramref name="jitter"/> (0..1) varies it within its kind.</summary>
    public static DriverStyle For(Kind kind, VehicleClass type, float jitter)
    {
        float j = Mathf.Clamp01(jitter);
        DriverStyle style;
        switch (kind)
        {
            case Kind.Cautious:
                style = new DriverStyle
                {
                    speedFactor = Mathf.Lerp(.86f, .95f, j), timeHeadway = Mathf.Lerp(1.9f, 2.4f, j),
                    minGap = 2.8f, accelScale = .75f, brakeScale = .85f, politeness = .6f,
                    laneChangeThreshold = .35f, overtakeWillingness = .1f,
                    reactionTime = Mathf.Lerp(1.1f, 1.5f, j), criticalGap = Mathf.Lerp(5.5f, 6.5f, j),
                };
                break;
            case Kind.Assertive:
                style = new DriverStyle
                {
                    speedFactor = Mathf.Lerp(1f, 1.05f, j), timeHeadway = Mathf.Lerp(1.1f, 1.4f, j),
                    minGap = 1.8f, accelScale = 1.2f, brakeScale = 1.2f, politeness = .15f,
                    laneChangeThreshold = .12f, overtakeWillingness = .9f,
                    reactionTime = Mathf.Lerp(.55f, .8f, j), criticalGap = Mathf.Lerp(3.8f, 4.5f, j),
                };
                break;
            default:
                style = new DriverStyle
                {
                    speedFactor = Mathf.Lerp(.94f, 1f, j), timeHeadway = Mathf.Lerp(1.5f, 1.9f, j),
                    minGap = 2.2f, accelScale = 1f, brakeScale = 1f, politeness = .35f,
                    laneChangeThreshold = .2f, overtakeWillingness = .5f,
                    reactionTime = Mathf.Lerp(.8f, 1.1f, j), criticalGap = Mathf.Lerp(4.5f, 5.5f, j),
                };
                break;
        }
        style.kind = kind;

        // Heavy vehicles keep longer gaps, rarely overtake and never speed.
        if (type == VehicleClass.Bus || type == VehicleClass.Truck)
        {
            style.speedFactor = Mathf.Min(style.speedFactor, .95f);
            style.timeHeadway += .4f;
            style.minGap += 1f;
            style.overtakeWillingness *= .3f;
            style.criticalGap += 1f;
        }
        return style;
    }
}
