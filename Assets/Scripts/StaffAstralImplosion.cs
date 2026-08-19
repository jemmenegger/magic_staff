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
    [SerializeField] float effectRadius = 8f;
    [SerializeField] bool useHorizontalRadius = true;
    [SerializeField] float orbitRadius = 0.62f;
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
    [SerializeField] float auraVisualRadius = 4.2f;
    [SerializeField] float auraLifetime = 4.2f;
    [SerializeField] Color auraColor = new(0.03f, 0.02f, 0.08f, 0.82f);
    [SerializeField] float darkLightIntensity = 2.4f;
    [SerializeField] float darkLightRange = 10f;

    [Header("Audio")]
    [SerializeField] AudioClip outerSpaceClip;
    [SerializeField] [Range(0f, 1f)] float outerSpaceVolume = 0.52f;
    [SerializeField] float outerSpaceFadeInSeconds = 1.1f;
    [SerializeField] float outerSpaceFadeOutSeconds = 1.35f;
    [SerializeField] float outerSpaceMinDistance = 2f;
    [SerializeField] float outerSpaceMaxDistance = 24f;

    Material _auraMat;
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

        var lightGo = new GameObject("DarkCoreLight");
        lightGo.transform.SetParent(root.transform, false);
        lightGo.transform.localPosition = Vector3.up * 0.35f;
        var light = lightGo.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = new Color(0.12f, 0.05f, 0.22f, 1f);
        light.intensity = darkLightIntensity;
        light.range = darkLightRange;
        light.shadows = LightShadows.None;

        CreateAuraParticles(root.transform);
        StartCoroutine(FadeDarkLightRoutine(light));
        return root;
    }

    void CreateAuraParticles(Transform parent)
    {
        var go = new GameObject("BlackAura");
        go.transform.SetParent(parent, false);

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.duration = auraLifetime;
        main.loop = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.35f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.05f, 0.35f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.45f, 1.05f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 72;
        main.playOnAwake = false;

        var emission = ps.emission;
        emission.rateOverTime = 26f;

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = auraVisualRadius;
        shape.radiusThickness = 0.82f;

        var velocity = ps.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.Local;
        velocity.radial = new ParticleSystem.MinMaxCurve(-2.8f);

        var colorOverLifetime = ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(0.08f, 0.03f, 0.14f), 0f),
                new GradientColorKey(new Color(0.02f, 0.01f, 0.03f), 1f)
            },
            new[]
            {
                new GradientAlphaKey(0.72f, 0f),
                new GradientAlphaKey(0.18f, 0.65f),
                new GradientAlphaKey(0f, 1f)
            });
        colorOverLifetime.color = gradient;

        var sizeOverLifetime = ps.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0.35f));

        if (_auraMat == null)
            _auraMat = StaffQuestVfxUtil.CreateParticleMaterial(auraColor);

        var renderer = go.GetComponent<ParticleSystemRenderer>();
        StaffQuestVfxUtil.ConfigureParticleRenderer(ps, _auraMat);
        ps.Play(true);
    }

    IEnumerator FadeDarkLightRoutine(Light light)
    {
        if (light == null)
            yield break;

        var start = light.intensity;
        var elapsed = 0f;
        var duration = auraLifetime;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            var t = elapsed / duration;
            light.intensity = Mathf.Lerp(start, 0f, t * t);
            yield return null;
        }

        light.intensity = 0f;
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
