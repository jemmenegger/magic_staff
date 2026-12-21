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

    public static bool TrySampleTerrainHeight(Vector3 worldPosition, out Vector3 point) =>
        TrySampleTerrainHeight(worldPosition, Terrain.activeTerrains, out point);

    public static bool TrySampleTerrainHeight(Vector3 worldPosition, Terrain[] terrains, out Vector3 point)
    {
        point = default;
        if (terrains == null || terrains.Length == 0)
            return false;

        Terrain bestTerrain = null;
        var bestHeight = float.NegativeInfinity;

        for (var i = 0; i < terrains.Length; i++)
        {
            var terrain = terrains[i];
            if (terrain == null || terrain.terrainData == null)
                continue;

            var terrainPos = terrain.transform.position;
            var size = terrain.terrainData.size;
            var localX = worldPosition.x - terrainPos.x;
            var localZ = worldPosition.z - terrainPos.z;
            if (localX < 0f || localZ < 0f || localX > size.x || localZ > size.z)
                continue;

            var height = terrain.SampleHeight(worldPosition) + terrainPos.y;
            if (bestTerrain == null || height > bestHeight)
            {
                bestTerrain = terrain;
                bestHeight = height;
            }
        }

        if (bestTerrain == null)
            return false;

        point = new Vector3(worldPosition.x, bestHeight, worldPosition.z);
        return true;
    }

    static bool IsSpiderCollider(Collider collider)
    {
        if (collider == null)
            return false;

        return collider.GetComponentInParent<SpiderEnemy>() != null;
    }
}
