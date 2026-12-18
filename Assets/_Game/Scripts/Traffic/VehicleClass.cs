using UnityEngine;

/// <summary>
/// What kind of road vehicle a traffic body is. The traffic catalog stores this
/// as a number, so new kinds go at the end and existing ones never move.
/// </summary>
public enum VehicleClass { Car, Truck, Motorcycle, Bus, Emergency }

/// <summary>
/// Physical and performance figures for each class of vehicle, scaled by the
/// measured size of its model where size matters (mass, wheelbase). The numbers
/// are typical road figures, not a particular make: a family car accelerates at
/// about 2.5 m/s², a loaded lorry under half that, and a city bus brakes gently
/// because its passengers may be standing.
/// </summary>
public static class VehicleSpecs
{
    public const float Gravity = 9.81f;

    /// <summary>Kerb mass in kilograms for a body of this class and size.</summary>
    public static float MassKg(VehicleClass type, float lengthMeters, float widthMeters)
    {
        float length = Mathf.Max(1f, lengthMeters);
        float footprint = length * Mathf.Max(.5f, widthMeters);
        switch (type)
        {
            case VehicleClass.Motorcycle: return 230f;
            // Rigid lorries run from a 3.5 t van-based truck to a 16 t three-axle.
            case VehicleClass.Truck: return Mathf.Clamp(5200f * length / 6.4f, 3000f, 16000f);
            // A 12 m city bus is about 11.5 t empty; a 9 m midibus about 8 t.
            case VehicleClass.Bus: return Mathf.Clamp(950f * length, 6000f, 18000f);
            case VehicleClass.Emergency: return Mathf.Clamp(420f * footprint, 2500f, 14000f);
            // A 4.5 x 1.8 m saloon comes out near 1300 kg, a large SUV near 2400 kg.
            default: return Mathf.Clamp(160f * footprint, 950f, 2700f);
        }
    }

    /// <summary>Strongest acceleration the engine gives at low speed, m/s².</summary>
    public static float MaxAcceleration(VehicleClass type)
    {
        switch (type)
        {
            case VehicleClass.Motorcycle: return 3.6f;
            case VehicleClass.Truck: return 1.1f;
            case VehicleClass.Bus: return 1.2f;
            default: return 2.6f;
        }
    }

    /// <summary>Braking a driver uses in normal traffic, m/s².</summary>
    public static float ComfortBraking(VehicleClass type)
    {
        switch (type)
        {
            case VehicleClass.Truck: return 1.8f;
            // Standing passengers: bus drivers brake gently whenever they can.
            case VehicleClass.Bus: return 1.6f;
            default: return 2.5f;
        }
    }

    /// <summary>Emergency stop on dry asphalt, m/s². Wet roads lower it through grip.</summary>
    public static float MaxBraking(VehicleClass type)
    {
        switch (type)
        {
            case VehicleClass.Truck: return 5.5f;
            case VehicleClass.Bus: return 5.0f;
            case VehicleClass.Motorcycle: return 7.0f;
            default: return 7.5f;
        }
    }

    /// <summary>Sideways acceleration a driver accepts in a bend, m/s².</summary>
    public static float ComfortLateralAcceleration(VehicleClass type)
    {
        switch (type)
        {
            case VehicleClass.Truck: return 1.5f;
            case VehicleClass.Bus: return 1.3f;
            case VehicleClass.Motorcycle: return 2.6f;
            default: return 2.2f;
        }
    }

    /// <summary>Distance between the axles for a body this long.</summary>
    public static float Wheelbase(VehicleClass type, float lengthMeters)
    {
        float ratio = type == VehicleClass.Bus ? .55f : type == VehicleClass.Truck ? .56f
            : type == VehicleClass.Motorcycle ? .64f : .6f;
        return Mathf.Max(1.2f, lengthMeters * ratio);
    }

    /// <summary>Largest road-wheel steering angle, degrees.</summary>
    public static float MaxSteerDegrees(VehicleClass type)
        => type == VehicleClass.Bus ? 42f : type == VehicleClass.Truck ? 38f
         : type == VehicleClass.Motorcycle ? 30f : 36f;

    /// <summary>Height of the centre of mass above the road, metres.</summary>
    public static float CentreOfMassHeight(VehicleClass type, float bodyHeight)
    {
        float h = Mathf.Max(.8f, bodyHeight);
        return type == VehicleClass.Bus || type == VehicleClass.Truck
            ? Mathf.Clamp(h * .3f, .7f, 1.1f)
            : Mathf.Clamp(h * .3f, .35f, .6f);
    }

    /// <summary>Natural frequency of the suspension, Hz: soft on big vehicles.</summary>
    public static float SuspensionFrequency(VehicleClass type)
        => type == VehicleClass.Bus ? 1.1f : type == VehicleClass.Truck ? 1.25f : 1.6f;

    /// <summary>Suspension travel from full droop to the rest position, metres.</summary>
    public static float SuspensionTravel(VehicleClass type)
        => type == VehicleClass.Bus || type == VehicleClass.Truck ? .32f : .24f;

    /// <summary>Tyre radius, metres.</summary>
    public static float WheelRadius(VehicleClass type, float lengthMeters)
        => type == VehicleClass.Bus || type == VehicleClass.Truck ? .5f
         : type == VehicleClass.Motorcycle ? .32f : Mathf.Clamp(lengthMeters * .075f, .3f, .4f);

    /// <summary>How fast the body moves sideways during a lane change, m/s.</summary>
    public static float LaneChangeSpeed(VehicleClass type)
        => type == VehicleClass.Bus || type == VehicleClass.Truck ? .75f
         : type == VehicleClass.Motorcycle ? 1.4f : 1.1f;

    /// <summary>Frontal area for aerodynamic drag, m².</summary>
    public static float FrontalArea(float widthMeters, float heightMeters)
        => Mathf.Max(.6f, widthMeters * heightMeters * .85f);

    /// <summary>Drag coefficient.</summary>
    public static float DragCoefficient(VehicleClass type)
        => type == VehicleClass.Bus || type == VehicleClass.Truck ? .65f
         : type == VehicleClass.Motorcycle ? .6f : .33f;
}
