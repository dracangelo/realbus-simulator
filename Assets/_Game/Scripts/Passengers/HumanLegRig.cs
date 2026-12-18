using UnityEngine;

/// <summary>
/// The hip and knee joints of an imported, rigged person, found by bone name
/// (Character Creator <c>CC_Base_L_Thigh</c>, Mixamo <c>LeftUpLeg</c>/<c>LeftLeg</c>,
/// Blender <c>thigh.L</c>/<c>shin.L</c> and similar), so a scanned figure with no
/// animation clips can still sit in a bus seat and step when it walks.
///
/// Angles are applied about the figure's own left-right axis on top of the rest
/// pose, so the rig's per-bone axis conventions do not matter. Which way is
/// "forward" for the legs comes from the feet (toes point forward), so a model
/// authored facing the other way still bends its knees the right way.
/// </summary>
public sealed class HumanLegRig
{
    readonly Transform root;
    readonly Transform[] thigh = new Transform[2];
    readonly Transform[] calf = new Transform[2];
    readonly Quaternion[] thighRest = new Quaternion[2];
    readonly Quaternion[] calfRest = new Quaternion[2];
    readonly float forwardSign;

    /// <summary>Hip to knee, in the root's space: how far the hips drop when the person sits.</summary>
    public float ThighLength { get; }
    /// <summary>Knee to ankle, in the root's space: how high the seat is under a seated person.</summary>
    public float ShinLength { get; }
    /// <summary>Hip joint above the root (the feet) when standing: how far the hips come down onto a seat.</summary>
    public float HipHeight { get; }

    HumanLegRig(Transform root, Transform[] thighs, Transform[] calves, Transform[] feet)
    {
        this.root = root;
        for (int side = 0; side < 2; side++)
        {
            thigh[side] = thighs[side];
            calf[side] = calves[side];
            thighRest[side] = thighs[side].localRotation;
            calfRest[side] = calves[side].localRotation;
        }
        ThighLength = Mathf.Max(.05f, Vector3.Distance(Local(thighs[0].position), Local(calves[0].position)));
        HipHeight = Mathf.Max(.1f, Local(thighs[0].position).y);
        ShinLength = feet[0] != null
            ? Mathf.Max(.05f, Vector3.Distance(Local(calves[0].position), Local(feet[0].position)))
            : ThighLength;

        // Toes sit in front of the ankle. With no foot bones, assume the usual +Z facing.
        forwardSign = 1f;
        for (int side = 0; side < 2; side++)
        {
            Transform toe = feet[side] != null && feet[side].childCount > 0 ? feet[side].GetChild(0) : null;
            if (toe == null) continue;
            float along = Local(toe.position).z - Local(feet[side].position).z;
            if (Mathf.Abs(along) > .01f) { forwardSign = Mathf.Sign(along); break; }
        }
    }

    Vector3 Local(Vector3 world) => root.InverseTransformPoint(world);

    /// <summary>The legs of a rigged person under <paramref name="root"/>, or null for a static scan.</summary>
    public static HumanLegRig Find(Transform root)
    {
        if (root == null) return null;
        var thighs = new Transform[2];
        var calves = new Transform[2];
        var feet = new Transform[2];
        foreach (Transform bone in root.GetComponentsInChildren<Transform>(true))
        {
            int side = SideOf(bone.name);
            if (side < 0) continue;
            switch (JointOf(bone.name))
            {
                case Joint.Thigh: if (thighs[side] == null) thighs[side] = bone; break;
                case Joint.Calf: if (calves[side] == null) calves[side] = bone; break;
                case Joint.Foot: if (feet[side] == null) feet[side] = bone; break;
            }
        }
        for (int side = 0; side < 2; side++)
        {
            if (thighs[side] == null || calves[side] == null) return null;
            if (!calves[side].IsChildOf(thighs[side])) return null;
        }
        return new HumanLegRig(root, thighs, calves, feet);
    }

    /// <summary>
    /// Poses both legs: positive hip angles swing a thigh forward, positive knee
    /// angles fold the shin back. Every call starts again from the rest pose.
    /// </summary>
    public void Pose(float hipLeft, float hipRight, float kneeLeft, float kneeRight)
    {
        Vector3 axis = root.right * forwardSign;
        Apply(0, hipLeft, kneeLeft, axis);
        Apply(1, hipRight, kneeRight, axis);
    }

    void Apply(int side, float hip, float knee, Vector3 axis)
    {
        thigh[side].localRotation = thighRest[side];
        calf[side].localRotation = calfRest[side];
        if (hip != 0f) thigh[side].rotation = Quaternion.AngleAxis(-hip, axis) * thigh[side].rotation;
        if (knee != 0f) calf[side].rotation = Quaternion.AngleAxis(knee, axis) * calf[side].rotation;
    }

    public void Reset()
    {
        for (int side = 0; side < 2; side++)
        {
            thigh[side].localRotation = thighRest[side];
            calf[side].localRotation = calfRest[side];
        }
    }

    /// <summary>Current hip angle of one leg away from rest, in degrees (for tests and diagnostics).</summary>
    public float HipAngle(int side) => Quaternion.Angle(thigh[side].localRotation, thighRest[side]);

    enum Joint { None, Thigh, Calf, Foot }

    static Joint JointOf(string boneName)
    {
        string name = boneName.ToLowerInvariant();
        // Twist and roll helpers sit beside the real joints in CC and Rigify rigs.
        if (name.Contains("twist") || name.Contains("roll") || name.Contains("share") || name.Contains("end")) return Joint.None;
        if (name.Contains("thigh") || name.Contains("upleg") || name.Contains("upperleg")) return Joint.Thigh;
        if (name.Contains("calf") || name.Contains("shin") || name.Contains("lowerleg") || name.Contains("knee")) return Joint.Calf;
        if (name.Contains("foot") || name.Contains("ankle")) return Joint.Foot;
        // Mixamo: "mixamorig:LeftLeg" is the shin (the thigh is "LeftUpLeg").
        if (name.EndsWith("leftleg") || name.EndsWith("rightleg")) return Joint.Calf;
        return Joint.None;
    }

    /// <summary>0 for the left side, 1 for the right, -1 when the name has no side.</summary>
    static int SideOf(string boneName)
    {
        string name = boneName.ToLowerInvariant();
        if (name.Contains("left")) return 0;
        if (name.Contains("right")) return 1;
        foreach (string token in name.Split('_', '.', ' ', ':', '-'))
        {
            if (token == "l") return 0;
            if (token == "r") return 1;
        }
        return -1;
    }
}
