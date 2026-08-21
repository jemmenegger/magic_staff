using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Queue at a path/goal end — spiders wait spaced behind each other, advance when one dies.
/// </summary>
public class SpiderGoalLine : MonoBehaviour
{
    struct Entry
    {
        public SpiderGoalSpit Spit;
        public WalkAlongPath PathWalk;
        public WalkToTarget TargetWalk;
    }

    [Tooltip("Minimum empty space between spider collider edges.")]
    [SerializeField] float gapBetweenSpiders = 0.42f;
    [Tooltip("Small buffer added to each spider's collider half-length.")]
    [SerializeField] float colliderPadding = 0.14f;
    [Tooltip("Used only when no capsule collider is found.")]
    [SerializeField] float fallbackHalfLength = 0.75f;

    readonly List<Entry> _entries = new();

    public void Register(SpiderGoalSpit spit, WalkAlongPath pathWalk, WalkToTarget targetWalk)
    {
        if (spit == null)
            return;

        for (var i = 0; i < _entries.Count; i++)
        {
            if (_entries[i].Spit == spit)
                return;
        }

        _entries.Add(new Entry
        {
            Spit = spit,
            PathWalk = pathWalk,
            TargetWalk = targetWalk
        });

        ApplySlots();
    }

    public void Unregister(SpiderGoalSpit spit)
    {
        if (spit == null)
            return;

        for (var i = _entries.Count - 1; i >= 0; i--)
        {
            if (_entries[i].Spit != spit)
                continue;

            _entries.RemoveAt(i);
            ApplySlots();
            return;
        }
    }

    void ApplySlots()
    {
        var holdFromEnd = 0f;

        for (var slot = 0; slot < _entries.Count; slot++)
        {
            if (slot > 0)
            {
                var ahead = _entries[slot - 1].Spit;
                var current = _entries[slot].Spit;
                holdFromEnd += GetPathwiseHalfExtent(ahead)
                    + gapBetweenSpiders
                    + GetPathwiseHalfExtent(current);
            }

            var entry = _entries[slot];

            if (entry.PathWalk != null)
                entry.PathWalk.SetQueueHoldFromEnd(holdFromEnd);
            if (entry.TargetWalk != null)
                entry.TargetWalk.SetQueueHoldFromGoal(holdFromEnd);
        }
    }

    float GetPathwiseHalfExtent(SpiderGoalSpit spit)
    {
        if (spit == null)
            return fallbackHalfLength;

        var capsule = spit.GetComponent<CapsuleCollider>();
        if (capsule != null)
            return GetCapsuleHalfExtent(spit.transform, capsule);

        return GetRendererHalfExtent(spit.transform) + colliderPadding;
    }

    float GetCapsuleHalfExtent(Transform root, CapsuleCollider capsule)
    {
        var scale = root.lossyScale;
        var maxScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z), 0.01f);

        var radius = capsule.radius * maxScale;
        var halfHeight = capsule.height * 0.5f * maxScale;

        // Spiders face the goal; treat capsule length as depth along the queue axis.
        var alongPath = capsule.direction switch
        {
            0 => halfHeight * Mathf.Abs(scale.x) / maxScale,
            1 => halfHeight * Mathf.Abs(scale.y) / maxScale,
            _ => halfHeight * Mathf.Abs(scale.z) / maxScale
        };

        return Mathf.Max(alongPath, radius) + colliderPadding;
    }

    float GetRendererHalfExtent(Transform root)
    {
        var renderers = root.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0)
            return fallbackHalfLength;

        var bounds = renderers[0].bounds;
        for (var i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);

        var forward = root.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 1e-6f)
            forward = Vector3.forward;
        forward.Normalize();

        var right = Vector3.Cross(Vector3.up, forward);
        var depth = Mathf.Abs(Vector3.Dot(bounds.extents, forward))
            + Mathf.Abs(Vector3.Dot(bounds.extents, right));
        return Mathf.Max(depth, fallbackHalfLength * 0.5f);
    }

    void OnDisable()
    {
        _entries.Clear();
    }
}
