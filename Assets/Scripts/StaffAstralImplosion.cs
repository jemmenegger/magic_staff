using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Astro Implosion — dark aura that pulls nearby spiders off-path, holds them, then releases back to the path.
/// </summary>
public class StaffAstralImplosion : MonoBehaviour
{
    struct PulledSpider
    {
        public Transform Transform;
        public WalkAlongPath PathWalk;
        public WalkToTarget TargetWalk;
        public Vector3 HoldPoint;
        public float OrbitPhase;
        public float OrbitSpeed;
    }

    [Header("Area")]
    [SerializeField] float effectRadius = 10f;
    [SerializeField] bool useHorizontalRadius = true;
    [SerializeField] float orbitRadius = 0.72f;
    [SerializeField] float groundOffset = 0.02f;

    [Header("Timing")]
    [SerializeField] float pullDuration = 1.15f;
    [SerializeField] float holdDuration = 2.6f;
    [SerializeField] float releaseDuration = 0.35f;
    [SerializeField] int maxConcurrentEffects = 1;

    [Header("Motion")]
    [SerializeField] float pullSpeed = 7.5f;
    [SerializeField] float holdWobbleRadius = 0.08f;
    [SerializeField] float holdWobbleSpeed = 1.35f;

    [Header("Aura")]
    [SerializeField] float auraVisualRadius = 6.8f;
    [SerializeField] float coreVoidRadius = 1.35f;
    [SerializeField] float accretionRingRadius = 5.4f;
    [SerializeField] float auraLifetime = 4.2f;
    [SerializeField] Color auraColor = new(0.03f, 0.02f, 0.08f, 0.88f);
    [SerializeField] Color accretionColor = new(3.2f, 1.6f, 5.8f, 1f);
    [SerializeField] float darkLightIntensity = 5.5f;
    [SerializeField] float darkLightRange = 18f;
    [SerializeField] float rimLightIntensity = 12f;
    [SerializeField] float rimLightRange = 14f;

    [Header("Audio")]
    [SerializeField] AudioClip outerSpaceClip;
    [SerializeField] [Range(0f, 1f)] float outerSpaceVolume = 0.88f;
    [SerializeField] float outerSpaceFadeInSeconds = 1.1f;
    [SerializeField] float outerSpaceFadeOutSeconds = 1.35f;
    [SerializeField] float outerSpaceMinDistance = 2f;
    [SerializeField] float outerSpaceMaxDistance = 24f;

    Material _auraMat;
    Material _rimMat;
    Material _voidMat;
    int _activeEffects;
    Coroutine _outerSpaceRoutine;

    void Awake()
    {
        if (outerSpaceClip != null && outerSpaceClip.loadState != AudioDataLoadState.Loaded)
            outerSpaceClip.LoadAudioData();
    }

    public void PlayImplosion(Vector3 center)
    {
        if (_activeEffects >= maxConcurrentEffects)
            return;

        StartCoroutine(ImplosionRoutine(center));
    }

    IEnumerator ImplosionRoutine(Vector3 center)
    {
        _activeEffects++;
        try
        {
            center = SnapToGround(center);
            var auraRoot = CreateAuraVisual(center);
            PlayOuterSpaceAudio(auraRoot != null ? auraRoot.transform : null, center);
            var pulled = GatherSpiders(center);

            SuspendSpiders(pulled);
            AssignHoldPoints(center, pulled);

            var elapsed = 0f;
            while (elapsed < pullDuration)
            {
                elapsed += Time.deltaTime;
                var t = Mathf.SmoothStep(0f, 1f, elapsed / Mathf.Max(pullDuration, 0.01f));
                UpdatePull(pulled, center, t);
                yield return null;
            }

            UpdatePull(pulled, center, 1f);

            elapsed = 0f;
            while (elapsed < holdDuration)
            {
                elapsed += Time.deltaTime;
                UpdateHold(pulled, elapsed);
                yield return null;
            }

            elapsed = 0f;
            while (elapsed < releaseDuration)
            {
                elapsed += Time.deltaTime;
                yield return null;
            }

            ReleaseSpiders(pulled);

            if (auraRoot != null)
                Destroy(auraRoot, auraLifetime);
        }
        finally
        {
            _activeEffects--;
        }
    }

    Vector3 SnapToGround(Vector3 point)
    {
        var origin = point + Vector3.up * 2f;
        if (Physics.Raycast(origin, Vector3.down, out var hit, 6f, ~0, QueryTriggerInteraction.Ignore))
            return hit.point + Vector3.up * groundOffset;

        point.y = groundOffset;
        return point;
    }

    List<PulledSpider> GatherSpiders(Vector3 center)
    {
        var results = new List<PulledSpider>();
        var radiusSqr = effectRadius * effectRadius;
        var spiders = FindObjectsByType<SpiderEnemy>(FindObjectsInactive.Exclude);

        for (var i = 0; i < spiders.Length; i++)
        {
            var spider = spiders[i];
            if (spider == null || spider.IsDead)
                continue;

            var delta = spider.transform.position - center;
            if (useHorizontalRadius)
                delta.y = 0f;

            if (delta.sqrMagnitude > radiusSqr)
                continue;

            results.Add(new PulledSpider
            {
                Transform = spider.transform,
                PathWalk = spider.GetComponent<WalkAlongPath>(),
                TargetWalk = spider.GetComponent<WalkToTarget>(),
                OrbitPhase = Random.Range(0f, Mathf.PI * 2f),
                OrbitSpeed = Random.Range(0.8f, 1.4f)
            });
        }

        return results;
    }

    static void SuspendSpiders(List<PulledSpider> spiders)
    {
        for (var i = 0; i < spiders.Count; i++)
        {
            var entry = spiders[i];
            if (entry.PathWalk != null)
                entry.PathWalk.SetMovementSuspended(true);
            if (entry.TargetWalk != null)
                entry.TargetWalk.enabled = false;
            spiders[i] = entry;
        }
    }

    void AssignHoldPoints(Vector3 center, List<PulledSpider> spiders)
    {
        for (var i = 0; i < spiders.Count; i++)
        {
            var entry = spiders[i];
            var angle = (i / (float)Mathf.Max(spiders.Count, 1)) * Mathf.PI * 2f + Random.Range(-0.35f, 0.35f);
            var offset = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * orbitRadius;
            entry.HoldPoint = center + offset;
            entry.HoldPoint.y = entry.Transform.position.y;
            spiders[i] = entry;
        }
    }

    void UpdatePull(List<PulledSpider> spiders, Vector3 center, float t)
    {
        for (var i = 0; i < spiders.Count; i++)
        {
            var entry = spiders[i];
            if (entry.Transform == null)
                continue;

            var speed = pullSpeed * Mathf.Lerp(0.55f, 1f, t);
            entry.Transform.position = Vector3.MoveTowards(
                entry.Transform.position,
                entry.HoldPoint,
                speed * Time.deltaTime);

            FaceCenter(entry.Transform, center);
        }
    }

    void UpdateHold(List<PulledSpider> spiders, float elapsed)
    {
        for (var i = 0; i < spiders.Count; i++)
        {
            var entry = spiders[i];
            if (entry.Transform == null)
                continue;

            var wobble = new Vector3(
                Mathf.Cos(elapsed * holdWobbleSpeed * entry.OrbitSpeed + entry.OrbitPhase),
                0f,
                Mathf.Sin(elapsed * holdWobbleSpeed * entry.OrbitSpeed + entry.OrbitPhase)) * holdWobbleRadius;

            entry.Transform.position = entry.HoldPoint + wobble;
        }
    }

    static void ReleaseSpiders(List<PulledSpider> spiders)
    {
        for (var i = 0; i < spiders.Count; i++)
        {
            var entry = spiders[i];
            if (entry.Transform == null)
                continue;

            if (entry.PathWalk != null)
            {
                entry.PathWalk.SyncDistanceToCurrentPosition();
                entry.PathWalk.SetMovementSuspended(false);
            }

            if (entry.TargetWalk != null)
                entry.TargetWalk.enabled = true;
        }
    }

    static void FaceCenter(Transform target, Vector3 center)
    {
        var flat = center - target.position;
        flat.y = 0f;
        if (flat.sqrMagnitude < 1e-6f)
            return;

        target.rotation = Quaternion.Slerp(
            target.rotation,
            Quaternion.LookRotation(flat.normalized, Vector3.up),
            8f * Time.deltaTime);
    }

    GameObject CreateAuraVisual(Vector3 center)
    {
        var root = new GameObject("AstralImplosion");
        root.transform.position = center;

        CreateCoreVoid(root.transform);

        var darkLightGo = new GameObject("DarkCoreLight");
        darkLightGo.transform.SetParent(root.transform, false);
        darkLightGo.transform.localPosition = Vector3.up * 0.55f;
        var darkLight = darkLightGo.AddComponent<Light>();
        darkLight.type = LightType.Point;
        darkLight.color = new Color(0.18f, 0.08f, 0.32f, 1f);
        darkLight.intensity = darkLightIntensity;
        darkLight.range = darkLightRange;
        darkLight.shadows = LightShadows.None;

        var rimLightGo = new GameObject("MagicRimLight");
        rimLightGo.transform.SetParent(root.transform, false);
        rimLightGo.transform.localPosition = Vector3.up * 0.25f;
        var rimLight = rimLightGo.AddComponent<Light>();
        rimLight.type = LightType.Point;
        rimLight.color = new Color(0.62f, 0.38f, 1f, 1f);
        rimLight.intensity = rimLightIntensity;
        rimLight.range = rimLightRange;
        rimLight.shadows = LightShadows.None;

        CreateAuraParticles(root.transform);
        CreateAccretionRing(root.transform);
        CreateMagicSparks(root.transform);
        StartCoroutine(FadeLightsRoutine(darkLight, rimLight));
        return root;
    }

    void CreateCoreVoid(Transform parent)
    {
        EnsureMaterials();

        var pit = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        pit.name = "VoidPit";
        pit.transform.SetParent(parent, false);
        pit.transform.localPosition = new Vector3(0f, 0.004f, 0f);
        pit.transform.localScale = new Vector3(coreVoidRadius * 2f, 0.01f, coreVoidRadius * 2f);
        DestroyCollider(pit);
        ConfigureVoidRenderer(pit.GetComponent<Renderer>(), _voidMat);

        var rim = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        rim.name = "VoidMagicRim";
        rim.transform.SetParent(parent, false);
        rim.transform.localPosition = new Vector3(0f, 0.008f, 0f);
        rim.transform.localScale = new Vector3(coreVoidRadius * 2.55f, 0.004f, coreVoidRadius * 2.55f);
        DestroyCollider(rim);
        ConfigureVoidRenderer(rim.GetComponent<Renderer>(), _rimMat);

        var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        sphere.name = "VoidDepth";
        sphere.transform.SetParent(parent, false);
        sphere.transform.localPosition = new Vector3(0f, coreVoidRadius * 0.55f, 0f);
        sphere.transform.localScale = Vector3.one * (coreVoidRadius * 1.15f);
        DestroyCollider(sphere);
        ConfigureVoidRenderer(sphere.GetComponent<Renderer>(), _voidMat);
    }

    static void DestroyCollider(GameObject go)
    {
        var collider = go.GetComponent<Collider>();
        if (collider != null)
            Destroy(collider);
    }

    static void ConfigureVoidRenderer(Renderer renderer, Material mat)
    {
        if (renderer == null || mat == null)
            return;

        renderer.material = mat;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }

    void CreateAccretionRing(Transform parent)
    {
        EnsureMaterials();

        var go = new GameObject("AccretionRing");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = Vector3.up * 0.06f;
        go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.duration = auraLifetime;
        main.loop = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.55f, 1.05f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.15f, 0.55f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.18f, 0.42f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.maxParticles = 64;
        main.playOnAwake = false;

        var emission = ps.emission;
        emission.rateOverTime = 38f;

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = accretionRingRadius;
        shape.radiusThickness = 0.08f;

        var velocity = ps.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.Local;
        velocity.orbitalZ = new ParticleSystem.MinMaxCurve(1.8f, 3.2f);
        velocity.radial = new ParticleSystem.MinMaxCurve(-0.35f, 0.15f);

        var colorOverLifetime = ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(0.85f, 0.55f, 1f), 0f),
                new GradientColorKey(new Color(0.35f, 0.15f, 0.65f), 1f)
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(0.55f, 0.5f),
                new GradientAlphaKey(0f, 1f)
            });
        colorOverLifetime.color = gradient;

        var sizeOverLifetime = ps.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.85f, 1f, 0.2f));

        StaffQuestVfxUtil.ConfigureParticleRenderer(ps, _rimMat, additive: true);
        ps.Play(true);
    }

    void CreateMagicSparks(Transform parent)
    {
        EnsureMaterials();

        var go = new GameObject("MagicSparks");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = Vector3.up * 0.12f;

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.duration = 0.35f;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.95f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.35f, 1.1f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.12f, 0.28f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 24;
        main.playOnAwake = false;

        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 18) });

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = accretionRingRadius * 0.92f;
        shape.radiusThickness = 0.12f;
        shape.rotation = new Vector3(90f, 0f, 0f);

        var colorOverLifetime = ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(0.95f, 0.75f, 1f), 0f),
                new GradientColorKey(new Color(0.45f, 0.25f, 0.95f), 1f)
            },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        colorOverLifetime.color = gradient;

        StaffQuestVfxUtil.ConfigureParticleRenderer(ps, _rimMat, additive: true);
        ps.Play(true);
        Destroy(go, 1.4f);
    }

    void EnsureMaterials()
    {
        if (_auraMat == null)
            _auraMat = StaffQuestVfxUtil.CreateParticleMaterial(auraColor);

        if (_rimMat == null)
            _rimMat = StaffQuestVfxUtil.CreateParticleMaterial(accretionColor, additive: true);

        if (_voidMat == null)
            _voidMat = StaffQuestVfxUtil.CreateParticleMaterial(new Color(0.008f, 0.004f, 0.018f, 0.96f), alphaBlend: true);
    }

    void CreateAuraParticles(Transform parent)
    {
        EnsureMaterials();

        var go = new GameObject("BlackAura");
        go.transform.SetParent(parent, false);

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.duration = auraLifetime;
        main.loop = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.85f, 1.45f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.08f, 0.42f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.55f, 1.35f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 88;
        main.playOnAwake = false;

        var emission = ps.emission;
        emission.rateOverTime = 32f;

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = auraVisualRadius;
        shape.radiusThickness = 0.78f;

        var velocity = ps.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.Local;
        velocity.radial = new ParticleSystem.MinMaxCurve(-3.4f);

        var colorOverLifetime = ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(0.42f, 0.18f, 0.72f), 0f),
                new GradientColorKey(new Color(0.04f, 0.02f, 0.08f), 0.55f),
                new GradientColorKey(new Color(0.01f, 0.005f, 0.02f), 1f)
            },
            new[]
            {
                new GradientAlphaKey(0.88f, 0f),
                new GradientAlphaKey(0.42f, 0.55f),
                new GradientAlphaKey(0f, 1f)
            });
        colorOverLifetime.color = gradient;

        var sizeOverLifetime = ps.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0.3f));

        StaffQuestVfxUtil.ConfigureParticleRenderer(ps, _auraMat);
        ps.Play(true);
    }

    IEnumerator FadeLightsRoutine(Light darkLight, Light rimLight)
    {
        var darkStart = darkLight != null ? darkLight.intensity : 0f;
        var rimStart = rimLight != null ? rimLight.intensity : 0f;
        var elapsed = 0f;
        var duration = auraLifetime;

        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            var t = elapsed / duration;
            var fade = 1f - t * t;

            if (darkLight != null)
                darkLight.intensity = darkStart * fade;

            if (rimLight != null)
                rimLight.intensity = rimStart * fade;

            yield return null;
        }

        if (darkLight != null)
            darkLight.intensity = 0f;

        if (rimLight != null)
            rimLight.intensity = 0f;
    }

    void PlayOuterSpaceAudio(Transform parent, Vector3 center)
    {
        if (outerSpaceClip == null)
            return;

        if (_outerSpaceRoutine != null)
            StopCoroutine(_outerSpaceRoutine);

        _outerSpaceRoutine = StartCoroutine(OuterSpaceAudioRoutine(parent, center));
    }

    IEnumerator OuterSpaceAudioRoutine(Transform parent, Vector3 center)
    {
        if (outerSpaceClip.loadState != AudioDataLoadState.Loaded)
            outerSpaceClip.LoadAudioData();

        var go = new GameObject("OuterSpaceSfx");
        if (parent != null)
            go.transform.SetParent(parent, false);
        go.transform.position = center;

        var source = go.AddComponent<AudioSource>();
        source.clip = outerSpaceClip;
        source.loop = true;
        source.volume = 0f;
        source.spatialBlend = 1f;
        source.rolloffMode = AudioRolloffMode.Linear;
        source.minDistance = outerSpaceMinDistance;
        source.maxDistance = outerSpaceMaxDistance;
        source.dopplerLevel = 0f;
        source.playOnAwake = false;
        source.Play();

        var fadeIn = Mathf.Max(outerSpaceFadeInSeconds, 0.01f);
        var elapsed = 0f;
        while (elapsed < fadeIn)
        {
            elapsed += Time.deltaTime;
            var t = Mathf.SmoothStep(0f, 1f, elapsed / fadeIn);
            source.volume = outerSpaceVolume * t;
            yield return null;
        }

        source.volume = outerSpaceVolume;

        var fadeOut = Mathf.Max(outerSpaceFadeOutSeconds, 0.01f);
        elapsed = 0f;
        while (elapsed < fadeOut)
        {
            elapsed += Time.deltaTime;
            var t = Mathf.SmoothStep(0f, 1f, elapsed / fadeOut);
            source.volume = outerSpaceVolume * (1f - t);
            yield return null;
        }

        source.volume = 0f;
        source.Stop();
        Destroy(go);
        _outerSpaceRoutine = null;
    }
}
