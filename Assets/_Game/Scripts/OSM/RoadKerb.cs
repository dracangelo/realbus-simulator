using UnityEngine;

/// <summary>
/// Marks a road-edge boundary collider: the low wall that keeps the player's bus
/// on the carriageway. AI traffic follows its own lanes and ignores these, because
/// the mapped edge does not match the traffic lanes closely enough everywhere for a
/// lane-centred car to clear it.
/// </summary>
[DisallowMultipleComponent]
public sealed class RoadKerb : MonoBehaviour
{
    public static bool Is(Collider collider) => collider != null && collider.TryGetComponent(out RoadKerb _);
}
