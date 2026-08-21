using System.Collections.Generic;
using UnityEngine;

/// <summary>Ground raycasts for spiders — skips spider bodies so feet and paths stay on the floor.</summary>
public static class SpiderGroundQuery
{
    static readonly RaycastHit[] HitBuffer = new RaycastHit[16];

    public static bool TryGetGroundPoint(
        Vector3 samplePoint,
        float raycastHeight,
        float raycastDistance,
        LayerMask groundLayer,
        out Vector3 groundPoint)
    {
        groundPoint = samplePoint;
        if (raycastDistance <= 0f)
            return false;

        var origin = samplePoint + Vector3.up * raycastHeight;
        var maxDistance = raycastHeight + raycastDistance;
        var hitCount = Physics.RaycastNonAlloc(
            origin,
            Vector3.down,
            HitBuffer,
            maxDistance,
            groundLayer,
            QueryTriggerInteraction.Ignore);

        if (hitCount <= 0)
            return false;

        var bestDistance = float.MaxValue;
        var found = false;

        for (var i = 0; i < hitCount; i++)
        {
            var hit = HitBuffer[i];
            if (IsSpiderCollider(hit.collider))
                continue;

            if (hit.distance >= bestDistance)
                continue;

            bestDistance = hit.distance;
            groundPoint = hit.point;
            found = true;
        }

        return found;
    }

    public static Vector3 SnapToGround(Vector3 point, float raycastHeight, float raycastDistance, LayerMask groundLayer)
    {
        return TryGetGroundPoint(point, raycastHeight, raycastDistance, groundLayer, out var ground)
            ? ground
            : point;
    }

    static bool IsSpiderCollider(Collider collider)
    {
        if (collider == null)
            return false;

        return collider.GetComponentInParent<SpiderEnemy>() != null;
    }
}
