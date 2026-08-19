using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Cyan crystal splash stain left on the floor where a spider dies. Fades out slowly.
/// </summary>
public class SpiderDeathFloorSplash : MonoBehaviour
{
    public static readonly Color DefaultCrystalColor = new(0.48f, 0.96f, 0.82f, 0.52f);

    [SerializeField] float holdSeconds = 10f;
    [SerializeField] float fadeSeconds = 16f;
    [SerializeField] int splatterCount = 4;
    [SerializeField] float splashBurstRadius = 0.42f;

    readonly List<StainMaterial> _materials = new();
    Color _baseColor;
    float _peakAlpha;

    struct StainMaterial
    {
        public Material Mat;
        public float AlphaScale;
    }

    const float SurfaceOffset = 0.004f;

    public static void Spawn(Vector3 origin, Color color, float stainRadius, float lifetime)
    {
        if (!TryGetFloorPoint(origin, out var point, out var normal))
        {
            point = new Vector3(origin.x, origin.y, origin.z);
            if (!TrySampleTerrainHeight(origin, out point))
                point.y = origin.y;

            normal = Vector3.up;
        }

        var go = new GameObject("SpiderCrystalFloorSplash");
        var splash = go.AddComponent<SpiderDeathFloorSplash>();
        splash.Initialize(point, normal, color, stainRadius, lifetime);
    }

    static bool TryGetFloorPoint(Vector3 origin, out Vector3 point, out Vector3 normal)
    {
        point = default;
        normal = Vector3.up;

        var rayOrigin = origin + Vector3.up * 8f;
        const float maxDistance = 24f;
        var hits = Physics.RaycastAll(rayOrigin, Vector3.down, maxDistance, ~0, QueryTriggerInteraction.Ignore);
        if (hits.Length == 0)
            return false;

        System.Array.Sort(hits, static (a, b) => a.point.y.CompareTo(b.point.y));

        RaycastHit? terrainHit = null;
        for (var i = 0; i < hits.Length; i++)
        {
            if (hits[i].collider is TerrainCollider)
            {
                terrainHit = hits[i];
                break;
            }
        }

        var chosen = terrainHit ?? hits[0];
        point = chosen.point;
        normal = chosen.normal.sqrMagnitude > 1e-6f ? chosen.normal : Vector3.up;

        if (TrySampleTerrainHeight(origin, out var terrainPoint))
        {
            // Prefer the visible terrain height when physics and mesh disagree.
            if (Mathf.Abs(terrainPoint.y - point.y) > 0.02f)
            {
                point = terrainPoint;
                if (TryGetTerrainNormal(origin, out var terrainNormal))
                    normal = terrainNormal;
            }
        }

        point += normal * SurfaceOffset;
        return true;
    }

    static bool TrySampleTerrainHeight(Vector3 worldPosition, out Vector3 point)
    {
        point = default;
        var terrains = Terrain.activeTerrains;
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

    static bool TryGetTerrainNormal(Vector3 worldPosition, out Vector3 normal)
    {
        normal = Vector3.up;
        var terrains = Terrain.activeTerrains;
        if (terrains == null)
            return false;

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

            var normalizedX = Mathf.Clamp01(localX / size.x);
            var normalizedZ = Mathf.Clamp01(localZ / size.z);
            normal = terrain.terrainData.GetInterpolatedNormal(normalizedX, normalizedZ);
            return true;
        }

        return false;
    }

    void Initialize(Vector3 floorPoint, Vector3 floorNormal, Color color, float stainRadius, float lifetime)
    {
        _baseColor = color;
        _peakAlpha = color.a;

        transform.SetPositionAndRotation(
            floorPoint,
            Quaternion.FromToRotation(Vector3.up, floorNormal));

        CreateStain(stainRadius);
        CreateSplashBurst(floorNormal);

        var fadeDuration = Mathf.Max(0.5f, lifetime - holdSeconds);
        holdSeconds = Mathf.Min(holdSeconds, lifetime * 0.45f);
        fadeSeconds = fadeDuration;

        StartCoroutine(FadeRoutine());
    }

    void CreateStain(float stainRadius)
    {
        AddStainBlob(Vector3.zero, stainRadius, 1f, Random.Range(0f, 360f));

        for (var i = 0; i < splatterCount; i++)
        {
            var angle = Random.Range(0f, Mathf.PI * 2f);
            var distance = Random.Range(stainRadius * 0.35f, stainRadius * 0.95f);
            var offset = new Vector3(Mathf.Cos(angle) * distance, 0f, Mathf.Sin(angle) * distance);
            var blobRadius = stainRadius * Random.Range(0.22f, 0.46f);
            AddStainBlob(offset, blobRadius, Random.Range(0.45f, 0.82f), angle * Mathf.Rad2Deg);
        }
    }

    void AddStainBlob(Vector3 localOffset, float radius, float alphaScale, float yawDegrees)
    {
        var blob = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        blob.name = "CrystalStain";
        blob.transform.SetParent(transform, false);
        blob.transform.localPosition = localOffset;
        blob.transform.localRotation = Quaternion.Euler(0f, yawDegrees, 0f);

        var stretch = Random.Range(0.82f, 1.18f);
        blob.transform.localScale = new Vector3(radius * 2f * stretch, 0.0035f, radius * 2f / stretch);

        var collider = blob.GetComponent<Collider>();
        if (collider != null)
            Destroy(collider);

        var renderer = blob.GetComponent<Renderer>();
        if (renderer == null)
            return;

        var tint = _baseColor;
        tint.a = _peakAlpha * alphaScale;
        var hdr = new Color(tint.r * 1.25f, tint.g * 1.25f, tint.b * 1.25f, tint.a);
        var mat = StaffQuestVfxUtil.CreateParticleMaterial(hdr);
        StaffQuestVfxUtil.EnsureTransparentParticleMaterial(mat);
        _materials.Add(new StainMaterial { Mat = mat, AlphaScale = alphaScale });

        renderer.material = mat;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }

    void CreateSplashBurst(Vector3 floorNormal)
    {
        var burstRoot = new GameObject("CrystalSplashBurst");
        burstRoot.transform.SetParent(transform, false);
        burstRoot.transform.localPosition = Vector3.up * 0.02f;

        var ps = burstRoot.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.duration = 0.35f;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.85f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.45f, 1.35f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.16f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.gravityModifier = 0.15f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 36;
        main.playOnAwake = false;

        var startColor = main.startColor;
        startColor.mode = ParticleSystemGradientMode.Color;
        startColor.color = new Color(_baseColor.r * 1.35f, _baseColor.g * 1.35f, _baseColor.b * 1.35f, 0.85f);

        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[]
        {
            new ParticleSystem.Burst(0f, 22),
            new ParticleSystem.Burst(0.04f, 10)
        });

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = splashBurstRadius;
        shape.radiusThickness = 0.35f;
        shape.rotation = Quaternion.FromToRotation(Vector3.forward, floorNormal).eulerAngles;

        var velocityOverLifetime = ps.velocityOverLifetime;
        velocityOverLifetime.enabled = true;
        velocityOverLifetime.space = ParticleSystemSimulationSpace.Local;
        velocityOverLifetime.radial = new ParticleSystem.MinMaxCurve(0.8f, 1.8f);

        var sizeOverLifetime = ps.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0.2f));

        var colorOverLifetime = ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(_baseColor.r, _baseColor.g, _baseColor.b), 0f),
                new GradientColorKey(new Color(_baseColor.r * 0.85f, _baseColor.g * 0.85f, _baseColor.b * 0.85f), 1f)
            },
            new[]
            {
                new GradientAlphaKey(0.9f, 0f),
                new GradientAlphaKey(0.45f, 0.45f),
                new GradientAlphaKey(0f, 1f)
            });
        colorOverLifetime.color = gradient;

        var mat = StaffQuestVfxUtil.CreateParticleMaterial(new Color(_baseColor.r * 1.4f, _baseColor.g * 1.4f, _baseColor.b * 1.4f, 0.9f));
        StaffQuestVfxUtil.ConfigureParticleRenderer(ps, mat);
        ps.Play(true);

        Destroy(burstRoot, 1.4f);
    }

    IEnumerator FadeRoutine()
    {
        if (holdSeconds > 0f)
            yield return new WaitForSeconds(holdSeconds);

        var elapsed = 0f;
        while (elapsed < fadeSeconds)
        {
            elapsed += Time.deltaTime;
            var t = Mathf.Clamp01(elapsed / fadeSeconds);
            SetAlpha(1f - t);
            yield return null;
        }

        Destroy(gameObject);
    }

    void SetAlpha(float normalizedAlpha)
    {
        for (var i = 0; i < _materials.Count; i++)
        {
            var entry = _materials[i];
            var mat = entry.Mat;
            if (mat == null)
                continue;

            var alpha = _peakAlpha * entry.AlphaScale * normalizedAlpha;
            var hdrScale = 1.25f;

            if (mat.HasProperty("_BaseColor"))
            {
                var c = mat.GetColor("_BaseColor");
                c.a = alpha;
                mat.SetColor("_BaseColor", new Color(_baseColor.r * hdrScale, _baseColor.g * hdrScale, _baseColor.b * hdrScale, alpha));
            }

            if (mat.HasProperty("_Color"))
            {
                var c = mat.GetColor("_Color");
                c.a = alpha;
                mat.SetColor("_Color", new Color(_baseColor.r, _baseColor.g, _baseColor.b, alpha));
            }
        }
    }

    void OnDestroy()
    {
        for (var i = 0; i < _materials.Count; i++)
        {
            if (_materials[i].Mat != null)
                Destroy(_materials[i].Mat);
        }
    }
}
