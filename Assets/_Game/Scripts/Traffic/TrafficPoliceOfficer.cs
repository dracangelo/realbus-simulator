using UnityEngine;

/// <summary>
/// A traffic officer on duty at a signal junction, drawn with an imported officer
/// model: any person built from Assets/unity models/pedestrians whose name says
/// police or officer. The officer faces the traffic being held, turning as the
/// phase changes, and while posted the junction runs long police phases.
///
/// Without an officer model nobody is posted and the junction keeps its normal
/// signal cycle: a junction "run by police" with no visible officer, or with a
/// made-up figure, would not be believable. The missing model is logged once.
/// </summary>
public class TrafficPoliceOfficer : MonoBehaviour
{
    TrafficSignalJunction junction;
    Transform body;
    float yaw;
    static GameObject model;
    static bool searched, reported;

    public TrafficSignalJunction Junction => junction;

    /// <summary>Posts an officer at a junction beside one of its signal poles.</summary>
    public static TrafficPoliceOfficer Post(TrafficSignalJunction junction)
    {
        if (junction == null) return null;
        GameObject officerModel = Model();
        if (officerModel == null) return null;
        var go = new GameObject("Traffic Police Officer");
        go.transform.SetParent(junction.transform, false);
        var officer = go.AddComponent<TrafficPoliceOfficer>();
        officer.junction = junction;
        go.transform.position = StandingPoint(junction);
        officer.body = Instantiate(officerModel, go.transform, false).transform;
        foreach (var collider in officer.body.GetComponentsInChildren<Collider>(true)) Destroy(collider);
        junction.SetPoliceControl(true);
        return officer;
    }

    /// <summary>The imported officer model, or null (logged once) when the packs have none.</summary>
    public static GameObject Model()
    {
        if (!searched)
        {
            searched = true;
            foreach (var person in Resources.LoadAll<GameObject>("PedestriansGenerated"))
                if (IsOfficerModel(person != null ? person.name : null)) { model = person; break; }
        }
        if (model == null && !reported)
        {
            reported = true;
            Debug.LogWarning("[TrafficPolice] No traffic officer model, so junctions keep their signals at the peaks. " +
                "Add an officer to Assets/unity models/pedestrians (a name with 'police' or 'officer') and run Build Everything.");
        }
        return model;
    }

    public static bool IsOfficerModel(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        string lower = name.ToLowerInvariant();
        return lower.Contains("police") || lower.Contains("officer") || lower.Contains("policeman") || lower.Contains("cop_");
    }

    /// <summary>Beside a signal pole, a step in toward the junction.</summary>
    static Vector3 StandingPoint(TrafficSignalJunction junction)
    {
        Vector3 centre = junction.transform.position;
        var pole = junction.FirstPole;
        if (pole == null) return centre;
        Vector3 p = pole.transform.position;
        Vector3 toCentre = centre - p;
        toCentre.y = 0f;
        Vector3 point = toCentre.sqrMagnitude > 1f ? p + toCentre.normalized * 1f : p;
        point.y = centre.y;
        return point;
    }

    public void Withdraw()
    {
        if (junction != null) junction.SetPoliceControl(false);
        Destroy(gameObject);
    }

    /// <summary>Which way the officer faces: toward the axis held at red (x for axis 1, z for axis 0), into the junction.</summary>
    public static Vector3 FacingFor(bool axisAMoving, Vector3 officer, Vector3 centre)
    {
        Vector3 toCentre = centre - officer;
        if (axisAMoving) return new Vector3(toCentre.x >= 0f ? 1f : -1f, 0f, 0f);
        return new Vector3(0f, 0f, toCentre.z >= 0f ? 1f : -1f);
    }

    void Update()
    {
        if (junction == null) { Destroy(gameObject); return; }
        var cam = Camera.main;
        if (cam != null && (cam.transform.position - transform.position).sqrMagnitude > 160f * 160f) return;

        bool axisAMoving = TrafficSignalJunction.AllowsAxis(junction.CurrentPhase, 0);
        Vector3 facing = FacingFor(axisAMoving, transform.position, junction.transform.position);
        float targetYaw = Mathf.Atan2(facing.x, facing.z) * Mathf.Rad2Deg;
        yaw = Mathf.MoveTowardsAngle(yaw, targetYaw, 120f * Time.deltaTime);
        body.localRotation = Quaternion.Euler(0f, yaw, 0f);
    }
}
