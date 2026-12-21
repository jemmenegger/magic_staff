using UnityEngine;

[RequireComponent(typeof(BoxCollider))]
[DisallowMultipleComponent]
public sealed class StaffSpellBoundary : MonoBehaviour
{
    internal const string LayerName = "StaffSpellBoundary";

    enum ImpactHeightMode
    {
        Terrain,
        FixedWorldHeight,
        HitHeight
    }

    [Tooltip("Terrain follows the Unity terrain at the hit X/Z. Fixed World Height uses the baseline. Hit Height keeps the original hit Y.")]
    [SerializeField] ImpactHeightMode impactHeight;
    [Tooltip("World-space Y for Fixed World Height, and the fallback outside Unity terrain.")]
    [SerializeField] float baselineWorldY;

    internal Vector3 ResolveImpactPoint(Vector3 hitPoint)
    {
        if (impactHeight == ImpactHeightMode.HitHeight)
            return hitPoint;

        if (impactHeight == ImpactHeightMode.Terrain &&
            SpiderGroundQuery.TrySampleTerrainHeight(hitPoint, out var terrainPoint))
            return terrainPoint;

        hitPoint.y = baselineWorldY;
        return hitPoint;
    }

    void Reset()
    {
        GetComponent<BoxCollider>().isTrigger = true;
        var layer = LayerMask.NameToLayer(LayerName);
        if (layer >= 0)
            gameObject.layer = layer;
    }

    void OnDrawGizmosSelected()
    {
        var box = GetComponent<BoxCollider>();
        Gizmos.color = new Color(0.2f, 0.85f, 1f);
        var oldMatrix = Gizmos.matrix;
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.DrawWireCube(box.center, box.size);
        Gizmos.matrix = oldMatrix;

        if (impactHeight != ImpactHeightMode.HitHeight)
        {
            var center = transform.TransformPoint(box.center);
            var impact = ResolveImpactPoint(center);
            Gizmos.DrawLine(center, impact);
            Gizmos.DrawWireSphere(impact, 0.2f);
        }
    }
}
