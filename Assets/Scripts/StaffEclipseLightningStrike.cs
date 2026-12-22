using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Sky-to-ground lightning when an Eclipse marker hits a surface.
/// Tutorial-style arc (top flare, traveling bolt that thins, impact sparks + scorch, light flash).
/// Uses MagicStaff/EclipseLightningStrike shader instead of VFX Graph for Quest-friendly cost.
/// </summary>
public class StaffEclipseLightningStrike : MonoBehaviour
{
    [Header("References")]
    [SerializeField] StaffLightningPostFX lightningPostFx;
    [SerializeField] Material boltMaterialTemplate;

    [Header("Strike")]
    [SerializeField] float strikeHeight = 104f;
    [SerializeField] bool snapImpactToGround = true;
    [SerializeField] float groundSnapRayHeight = 12f;
    [SerializeField] LayerMask groundSnapMask = ~0;
    [SerializeField] float groundImpactStemLength = 0.42f;
    [SerializeField] float boltTravelSpeed = 72f;
    [SerializeField] float startCoreWidth = 0.68f;
    [SerializeField] float endCoreWidth = 0.34f;
    [SerializeField] float startHaloWidth = 1.05f;
    [SerializeField] float endHaloWidth = 0.62f;
    [SerializeField] float startOuterWidth = 1.75f;
    [SerializeField] float endOuterWidth = 0.72f;
    [SerializeField] float ghostPathWidth = 0.42f;
    [SerializeField] [Range(0f, 1f)] float ghostPathAlpha = 0.52f;
    [SerializeField] float boltShaderIntensity = 6.2f;
    [SerializeField] float boltShaderEdgeSoftness = 0.1f;
    [SerializeField] int jagSegments = 32;
    [SerializeField] float jagAmount = 1.05f;
    [SerializeField] float wobbleSpeed = 52f;
    [SerializeField] float holdBoltSeconds = 0.09f;
    [SerializeField] float fadeDuration = 0.28f;
    [SerializeField] int maxConcurrentStrikes = 2;
    [Tooltip("Cap how long the sky-to-ground bolt takes to draw (impact FX still fires immediately).")]
    [SerializeField] float maxBoltTravelSeconds = 0.22f;

    [Header("Colors")]
    [SerializeField] Color coreColor = new(0.92f, 0.97f, 1f, 1f);
    [SerializeField] Color haloColor = new(0.72f, 0.88f, 1f, 0.62f);

    [Header("Impact light")]
    [SerializeField] float lightPeakIntensity = 18f;
    [SerializeField] float lightRange = 16f;
    [SerializeField] float lightFadeDuration = 0.16f;
    [SerializeField] Color lightColor = new(0.92f, 0.96f, 1f, 1f);

    [Header("Scorch")]
    [SerializeField] float scorchRadius = 0.95f;
    [SerializeField] float scorchLifetime = 0.8f;
    [SerializeField] bool spawnFloorGlow = false;

    [Header("Floor spikes")]
    [SerializeField] int floorSpikeCount = 3;
    [SerializeField] float floorSpikeLength = 1.35f;
    [SerializeField] float floorSpikeAngleOffset = 180f;
    [SerializeField] int floorSpikeSegments = 9;
    [SerializeField] float floorSpikeJagAmount = 0.24f;
    [SerializeField] float floorSpikeWidth = 0.032f;
    [SerializeField] float floorSpikeHaloWidth = 0.078f;
    [SerializeField] float floorSpikeFadeDuration = 0.22f;

    [Header("AoE damage")]
    [SerializeField] float killRadius = 6f;
    [Tooltip("Measure kill radius on the ground plane (XZ) instead of full 3D distance.")]
    [SerializeField] bool useHorizontalKillRadius = true;

    [Header("Audio")]
    [SerializeField] AudioClip[] strikeClips;
    [SerializeField] float strikeVolume = 0.20f;
    [Tooltip("When on, strike/impact play as 2D global audio instead of at the hit point.")]
    [SerializeField] bool useGlobalStrikeAudio = true;

    struct FloorSpikeFx
    {
        public LineRenderer Core;
        public LineRenderer Halo;
    }

    Material _coreMat;
    Material _haloMat;
    Material _ghostMat;
    Material _outerMat;
    Material _flareMat;
    Material _sparkMat;
    Material _scorchMat;
    Material _scorchGlowMat;
    AudioSource _globalStrikeAudio;
    int _activeStrikes;

    void Awake()
    {
        Warmup();
    }

    public void Warmup()
    {
        if (lightningPostFx == null)
            lightningPostFx = StaffLightningPostFX.Instance;

        EnsureMaterials();
        PreloadClips(strikeClips);
    }

    public void PlayStrike(Vector3 impactPoint, Vector3 impactNormal, System.Action onBoltLanded = null,
        bool impactHeightResolved = false, System.Action<int, string> result = null)
    {
        if (_activeStrikes >= maxConcurrentStrikes)
        {
            result?.Invoke(-1, "eclipse_effect_limit");
            return;
        }

        StartCoroutine(StrikeRoutine(impactPoint, impactNormal, onBoltLanded, impactHeightResolved, result));
    }

    public void PlaySpectralStrike(Vector3 impactPoint)
    {
        StartCoroutine(StrikeRoutineInternal(impactPoint, Vector3.up, spectral: true));
    }

    IEnumerator StrikeRoutine(Vector3 impactPoint, Vector3 impactNormal, System.Action onBoltLanded,
        bool impactHeightResolved, System.Action<int, string> result)
    {
        _activeStrikes++;
        try
        {
            yield return StrikeRoutineInternal(impactPoint, impactNormal, onBoltLanded: onBoltLanded,
                impactHeightResolved: impactHeightResolved, result: result);
        }
        finally
        {
            _activeStrikes--;
        }
    }

    IEnumerator StrikeRoutineInternal(Vector3 impactPoint, Vector3 impactNormal, bool spectral = false,
        System.Action onBoltLanded = null, bool impactHeightResolved = false, System.Action<int, string> result = null)
    {
        EnsureMaterials();

        var normal = impactNormal.sqrMagnitude > 1e-6f ? impactNormal.normalized : Vector3.up;
        if (!impactHeightResolved)
            impactPoint = ResolveGroundImpact(impactPoint, ref normal);

        var skyOrigin = impactPoint + Vector3.up * strikeHeight;
        var direction = (impactPoint - skyOrigin).normalized;
        var straightLength = Vector3.Distance(skyOrigin, impactPoint);

        var right = Vector3.Cross(direction, Vector3.up);
        if (right.sqrMagnitude < 1e-4f)
            right = Vector3.Cross(direction, Vector3.forward);
        right.Normalize();
        var sideways = Vector3.Cross(right, direction).normalized;

        var boltRoot = new GameObject("EclipseBolt");
        var ghost = CreateBoltLine(boltRoot.transform, "GhostPath", ghostPathWidth, haloColor, 0);
        var outer = CreateBoltLine(boltRoot.transform, "OuterGlow", startOuterWidth, haloColor, 1);
        var core = CreateBoltLine(boltRoot.transform, "Core", startCoreWidth, coreColor, 2);
        var halo = CreateBoltLine(boltRoot.transform, "Halo", startHaloWidth, haloColor, 3);
        ghost.material = _ghostMat;
        outer.material = _outerMat;
        core.material = _coreMat;
        halo.material = _haloMat;

        var flarePs = CreateTopFlare(null, skyOrigin, -direction);
        var sparkPs = CreateImpactSparks(null, impactPoint, normal);

        if (spectral)
        {
            StaffQuestVfxUtil.TintSpectral(boltRoot);
            StaffQuestVfxUtil.TintSpectral(flarePs.gameObject);
            StaffQuestVfxUtil.TintSpectral(sparkPs.gameObject);
        }

        flarePs.Play(true);
        Destroy(flarePs.gameObject, 0.35f);

        if (!spectral)
            PlayStrikeSound();
        TriggerGroundImpact(impactPoint, normal, sparkPs, spectral, result);

        var headDistance = 0f;
        var travelDone = false;
        var holdingBolt = false;
        var holdElapsed = 0f;
        var fadeElapsed = 0f;
        var wobblePhase = Random.Range(0f, 100f);
        var segmentCount = Mathf.Clamp(Mathf.RoundToInt(straightLength * 0.38f), jagSegments, 64);
        Vector3[] finalPath = null;
        float pathLength = straightLength;
        var travelSpeed = ResolveBoltTravelSpeed(pathLength);

        while (true)
        {
            wobblePhase += Time.deltaTime * wobbleSpeed;
            finalPath = BuildJaggedPath(skyOrigin, impactPoint, direction, right, sideways, straightLength, segmentCount, jagAmount, wobblePhase);
            pathLength = ComputePathLength(finalPath);

            if (!travelDone)
            {
                headDistance += travelSpeed * Time.deltaTime;
                if (headDistance >= pathLength)
                {
                    headDistance = pathLength;
                    travelDone = true;
                }

                var progress = Mathf.Clamp01(headDistance / Mathf.Max(pathLength, 0.01f));
                var coreWidth = Mathf.Lerp(startCoreWidth, endCoreWidth, progress);
                var haloWidth = Mathf.Lerp(startHaloWidth, endHaloWidth, progress);
                var outerWidth = Mathf.Lerp(startOuterWidth, endOuterWidth, progress);

                UpdateBoltLine(ghost, finalPath, pathLength, ghostPathWidth, haloColor, ghostPathAlpha);
                UpdateBoltLine(outer, finalPath, headDistance, outerWidth, coreColor, 0.85f);
                UpdateBoltLine(core, finalPath, headDistance, coreWidth, coreColor, 1f);
                UpdateBoltLine(halo, finalPath, headDistance, haloWidth, haloColor, 0.95f);

                if (travelDone)
                    onBoltLanded?.Invoke();
                yield return null;
                continue;
            }

            if (!holdingBolt && holdBoltSeconds > 0f)
                holdingBolt = true;

            if (holdingBolt && holdElapsed < holdBoltSeconds)
            {
                holdElapsed += Time.deltaTime;
                UpdateBoltLine(ghost, finalPath, pathLength, ghostPathWidth, haloColor, ghostPathAlpha);
                UpdateBoltLine(outer, finalPath, pathLength, endOuterWidth, coreColor, 0.95f);
                UpdateBoltLine(core, finalPath, pathLength, endCoreWidth, coreColor, 1f);
                UpdateBoltLine(halo, finalPath, pathLength, endHaloWidth, haloColor, 1f);
                yield return null;
                continue;
            }

            fadeElapsed += Time.deltaTime;
            if (fadeElapsed >= fadeDuration)
                break;

            var intensity = 1f - fadeElapsed / fadeDuration;
            var tailWidthCore = endCoreWidth * intensity;
            var tailWidthHalo = endHaloWidth * intensity;
            var tailWidthOuter = endOuterWidth * intensity;
            UpdateBoltLine(ghost, finalPath, pathLength, ghostPathWidth, haloColor, ghostPathAlpha * intensity);
            UpdateBoltLine(outer, finalPath, pathLength, tailWidthOuter, coreColor, 0.85f * intensity);
            UpdateBoltLine(core, finalPath, pathLength, tailWidthCore, coreColor, intensity);
            UpdateBoltLine(halo, finalPath, pathLength, tailWidthHalo, haloColor, intensity);
            yield return null;
        }

        Destroy(boltRoot);
    }

    void TriggerGroundImpact(Vector3 impactPoint, Vector3 normal, ParticleSystem sparkPs, bool spectral,
        System.Action<int, string> result)
    {
        if (sparkPs != null)
        {
            sparkPs.Play(true);
            Destroy(sparkPs.gameObject, 0.7f);
        }

        if (!spectral)
        {
            lightningPostFx ??= StaffLightningPostFX.Instance;
            lightningPostFx?.PulseLightning();
            int spidersHit = KillSpidersInRadius(impactPoint);
            result?.Invoke(spidersHit, "eclipse_area");
        }
        SpawnGroundImpactFx(impactPoint, normal, spectral);
    }

    float ResolveBoltTravelSpeed(float pathLength)
    {
        if (maxBoltTravelSeconds <= 1e-4f)
            return boltTravelSpeed;

        var cappedSpeed = pathLength / maxBoltTravelSeconds;
        return Mathf.Max(boltTravelSpeed, cappedSpeed);
    }

    void SpawnGroundImpactFx(Vector3 impactPoint, Vector3 normal, bool spectral)
    {
        var impactRoot = new GameObject("EclipseImpactFx");
        impactRoot.transform.position = impactPoint;

        var scorch = CreateIrregularScorchMark(impactRoot.transform, impactPoint, normal);
        ParticleSystem floorGlow = null;
        if (spawnFloorGlow)
            floorGlow = CreateFloorGlowBurst(impactRoot.transform, impactPoint, normal);
        var floorSpikes = CreateFloorSpikes(impactRoot.transform, impactPoint, normal);
        var groundStem = CreateGroundImpactStem(impactRoot.transform, impactPoint, normal);
        var flashLight = CreateFlashLight(impactRoot.transform, impactPoint);

        if (spectral)
            StaffQuestVfxUtil.TintSpectral(impactRoot);

        if (floorGlow != null)
            floorGlow.Play(true);
        StartCoroutine(FadeFloorSpikesRoutine(floorSpikes, groundStem));
        StartCoroutine(FadeLightRoutine(flashLight));
        StartCoroutine(FadeScorchRoutine(scorch, impactRoot, spectral));
    }

    IEnumerator FadeLightRoutine(Light light)
    {
        if (light == null)
            yield break;

        var elapsed = 0f;
        while (elapsed < lightFadeDuration)
        {
            elapsed += Time.deltaTime;
            var t = elapsed / lightFadeDuration;
            light.intensity = Mathf.Lerp(lightPeakIntensity, 0f, t * t);
            yield return null;
        }

        light.intensity = 0f;
    }

    IEnumerator FadeScorchRoutine(GameObject scorch, GameObject impactRoot, bool spectral)
    {
        if (scorch == null)
        {
            if (impactRoot != null)
                Destroy(impactRoot, scorchLifetime);
            yield break;
        }

        var renderer = scorch.GetComponent<Renderer>();
        if (renderer == null)
        {
            if (impactRoot != null)
                Destroy(impactRoot, scorchLifetime);
            yield break;
        }

        var mat = renderer.material;
        if (spectral)
        {
            string property = mat.HasProperty("_BaseColor") ? "_BaseColor" : "_Color";
            if (mat.HasProperty(property))
                mat.SetColor(property, StaffQuestVfxUtil.SpectralColor(mat.GetColor(property)));
            renderer.SetPropertyBlock(null);
        }

        var elapsed = 0f;
        while (elapsed < scorchLifetime)
        {
            elapsed += Time.deltaTime;
            var t = elapsed / scorchLifetime;
            var alpha = Mathf.Lerp(spectral ? 0.1456f : 0.28f, 0f, t * t);
            ApplyScorchAlpha(mat, alpha);
            yield return null;
        }

        if (impactRoot != null)
            Destroy(impactRoot);
    }

    void EnsureMaterials()
    {
        if (_coreMat == null)
        {
            _coreMat = StaffQuestVfxUtil.CreateLightningBoltMaterial(
                new Color(5.5f, 7.2f, 11f, 1f),
                boltShaderIntensity,
                boltShaderEdgeSoftness,
                boltMaterialTemplate);
        }

        if (_haloMat == null)
        {
            _haloMat = StaffQuestVfxUtil.CreateLightningBoltMaterial(
                new Color(2.8f, 4.2f, 7.5f, 1f),
                boltShaderIntensity * 0.72f,
                Mathf.Clamp(boltShaderEdgeSoftness + 0.18f, 0.12f, 0.55f),
                boltMaterialTemplate);
        }

        if (_ghostMat == null)
        {
            _ghostMat = StaffQuestVfxUtil.CreateLightningBoltMaterial(
                new Color(1.8f, 2.8f, 5.2f, 1f),
                boltShaderIntensity * 0.48f,
                Mathf.Clamp(boltShaderEdgeSoftness + 0.28f, 0.18f, 0.65f),
                boltMaterialTemplate);
        }

        if (_outerMat == null)
            _outerMat = StaffQuestVfxUtil.CreateParticleMaterial(new Color(1.4f, 2.2f, 4.2f, 0.65f), additive: true);

        if (_flareMat == null)
            _flareMat = StaffQuestVfxUtil.CreateParticleMaterial(new Color(3.6f, 4.2f, 6.2f, 1f), additive: true);

        if (_sparkMat == null)
            _sparkMat = StaffQuestVfxUtil.CreateParticleMaterial(new Color(4.2f, 4.8f, 7f, 1f), additive: true);

        if (_scorchMat == null)
            _scorchMat = StaffQuestVfxUtil.CreateParticleMaterial(new Color(0.12f, 0.14f, 0.18f, 0.28f), alphaBlend: true);

        if (_scorchGlowMat == null)
            _scorchGlowMat = StaffQuestVfxUtil.CreateParticleMaterial(new Color(1.4f, 1.8f, 2.6f, 0.16f), additive: true);
    }

    static void ApplyScorchAlpha(Material mat, float alpha)
    {
        if (mat == null)
            return;

        if (mat.HasProperty("_BaseColor"))
        {
            var c = mat.GetColor("_BaseColor");
            c.a = alpha;
            mat.SetColor("_BaseColor", c);
        }
        else if (mat.HasProperty("_Color"))
        {
            var c = mat.GetColor("_Color");
            c.a = alpha;
            mat.SetColor("_Color", c);
        }
    }

    ParticleSystem CreateTopFlare(Transform parent, Vector3 position, Vector3 direction)
    {
        var go = new GameObject("TopFlare");
        if (parent != null)
            go.transform.SetParent(parent, false);
        go.transform.SetPositionAndRotation(position, Quaternion.LookRotation(direction));

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.duration = 0.18f;
        main.loop = false;
        main.startLifetime = 0.32f;
        main.startSpeed = 6f;
        main.startSize = 2.4f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 24;
        main.playOnAwake = false;

        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 20) });

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.42f;

        var colorOverLifetime = ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(0.95f, 0.98f, 1f), 0f),
                new GradientColorKey(new Color(0.72f, 0.86f, 1f), 1f)
            },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        colorOverLifetime.color = gradient;

        var sizeOverLifetime = ps.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0.35f));

        var renderer = go.GetComponent<ParticleSystemRenderer>();
        StaffQuestVfxUtil.ConfigureParticleRenderer(ps, _flareMat, additive: true);
        return ps;
    }

    ParticleSystem CreateImpactSparks(Transform parent, Vector3 position, Vector3 normal)
    {
        var go = new GameObject("ImpactSparks");
        if (parent != null)
            go.transform.SetParent(parent, false);
        go.transform.SetPositionAndRotation(position + normal * 0.02f, Quaternion.LookRotation(normal));

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.duration = 0.18f;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.18f, 0.38f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(2f, 5.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.1f, 0.22f);
        main.gravityModifier = 0.35f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 22;
        main.playOnAwake = false;

        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 14) });

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Hemisphere;
        shape.radius = 0.12f;
        shape.arc = 360f;

        var colorOverLifetime = ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(0.96f, 0.98f, 1f), 0f),
                new GradientColorKey(new Color(0.78f, 0.9f, 1f), 1f)
            },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        colorOverLifetime.color = gradient;

        var sizeOverLifetime = ps.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0.2f));

        var renderer = go.GetComponent<ParticleSystemRenderer>();
        StaffQuestVfxUtil.ConfigureParticleRenderer(ps, _sparkMat, additive: true);
        return ps;
    }

    ParticleSystem CreateFloorGlowBurst(Transform parent, Vector3 position, Vector3 normal)
    {
        var go = new GameObject("FloorGlow");
        go.transform.SetParent(parent, false);
        go.transform.SetPositionAndRotation(position + normal * 0.015f, Quaternion.LookRotation(normal));

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.duration = 0.22f;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.65f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.08f, 0.35f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.22f, 0.42f);
        main.gravityModifier = 0.02f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 10;
        main.playOnAwake = false;

        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 6) });

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = scorchRadius * 0.42f;

        var colorOverLifetime = ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(0.95f, 0.98f, 1f), 0f),
                new GradientColorKey(new Color(0.82f, 0.92f, 1f), 1f)
            },
            new[] { new GradientAlphaKey(0.28f, 0f), new GradientAlphaKey(0f, 1f) });
        colorOverLifetime.color = gradient;

        var sizeOverLifetime = ps.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.75f, 1f, 1.25f));

        var renderer = go.GetComponent<ParticleSystemRenderer>();
        StaffQuestVfxUtil.ConfigureParticleRenderer(ps, _scorchGlowMat, additive: true);
        return ps;
    }

    List<FloorSpikeFx> CreateFloorSpikes(Transform parent, Vector3 position, Vector3 normal)
    {
        var spikes = new List<FloorSpikeFx>();
        if (floorSpikeCount <= 0 || floorSpikeLength <= 0f)
            return spikes;

        GetFloorBasis(normal, out var tangent, out var bitangent);
        var segments = Mathf.Max(floorSpikeSegments, 4);

        for (var i = 0; i < floorSpikeCount; i++)
        {
            var angle = (i / (float)floorSpikeCount) * Mathf.PI * 2f
                + floorSpikeAngleOffset * Mathf.Deg2Rad
                + Random.Range(-0.18f, 0.18f);
            var dir = (tangent * Mathf.Cos(angle) + bitangent * Mathf.Sin(angle)).normalized;
            var perp = Vector3.Cross(normal, dir).normalized;
            var length = floorSpikeLength * Random.Range(0.72f, 1.08f);
            var origin = position + normal * 0.018f;
            var path = BuildFloorLightningPath(origin, dir, perp, length, segments, floorSpikeJagAmount, Random.Range(0, 100000));

            var core = CreateBoltLine(parent, $"FloorSpikeCore_{i}", floorSpikeWidth, coreColor, 0);
            core.material = _coreMat;
            SetFullBoltLine(core, path, floorSpikeWidth, coreColor,
                new Color(haloColor.r, haloColor.g, haloColor.b, haloColor.a * 0.35f));

            var halo = CreateBoltLine(parent, $"FloorSpikeHalo_{i}", floorSpikeHaloWidth, haloColor, 1);
            halo.material = _haloMat;
            SetFullBoltLine(halo, path, floorSpikeHaloWidth, haloColor,
                new Color(haloColor.r, haloColor.g, haloColor.b, haloColor.a * 0.22f));

            spikes.Add(new FloorSpikeFx { Core = core, Halo = halo });
        }

        return spikes;
    }

    LineRenderer CreateGroundImpactStem(Transform parent, Vector3 position, Vector3 normal)
    {
        if (groundImpactStemLength <= 0f)
            return null;

        var line = CreateBoltLine(parent, "GroundImpactStem", endCoreWidth * 1.15f, coreColor, 2);
        line.material = _coreMat;
        line.positionCount = 2;
        line.SetPosition(0, position + normal * 0.02f);
        line.SetPosition(1, position - normal * groundImpactStemLength);
        line.startColor = coreColor;
        line.endColor = haloColor;
        return line;
    }

    static void GetFloorBasis(Vector3 normal, out Vector3 tangent, out Vector3 bitangent)
    {
        tangent = Vector3.Cross(normal, Vector3.up);
        if (tangent.sqrMagnitude < 1e-4f)
            tangent = Vector3.Cross(normal, Vector3.forward);
        tangent.Normalize();
        bitangent = Vector3.Cross(normal, tangent).normalized;
    }

    IEnumerator FadeFloorSpikesRoutine(List<FloorSpikeFx> spikes, LineRenderer groundStem)
    {
        var elapsed = 0f;
        var duration = Mathf.Max(floorSpikeFadeDuration, 0.05f);
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            var alpha = 1f - Mathf.Clamp01(elapsed / duration);

            if (groundStem != null)
            {
                var stemCore = new Color(coreColor.r, coreColor.g, coreColor.b, coreColor.a * alpha);
                var stemTip = new Color(haloColor.r, haloColor.g, haloColor.b, haloColor.a * alpha * 0.5f);
                groundStem.startColor = stemCore;
                groundStem.endColor = stemTip;
            }

            if (spikes != null)
            {
                for (var i = 0; i < spikes.Count; i++)
                {
                    var spike = spikes[i];
                    var core = new Color(coreColor.r, coreColor.g, coreColor.b, coreColor.a * alpha);
                    var tip = new Color(haloColor.r, haloColor.g, haloColor.b, haloColor.a * alpha * 0.35f);
                    var haloTint = new Color(haloColor.r, haloColor.g, haloColor.b, haloColor.a * alpha * 0.75f);

                    if (spike.Core != null)
                    {
                        spike.Core.startColor = core;
                        spike.Core.endColor = tip;
                    }

                    if (spike.Halo != null)
                    {
                        spike.Halo.startColor = haloTint;
                        spike.Halo.endColor = tip;
                    }
                }
            }

            yield return null;
        }

        if (groundStem != null)
            Destroy(groundStem.gameObject);

        if (spikes == null)
            yield break;

        for (var i = 0; i < spikes.Count; i++)
        {
            if (spikes[i].Core != null)
                Destroy(spikes[i].Core.gameObject);
            if (spikes[i].Halo != null)
                Destroy(spikes[i].Halo.gameObject);
        }
    }

    GameObject CreateIrregularScorchMark(Transform parent, Vector3 position, Vector3 normal)
    {
        var go = new GameObject("Scorch");
        go.transform.SetParent(parent, false);
        go.transform.SetPositionAndRotation(position + normal * 0.012f, Quaternion.LookRotation(normal));
        go.transform.Rotate(0f, 0f, Random.Range(0f, 360f));

        var meshFilter = go.AddComponent<MeshFilter>();
        var meshRenderer = go.AddComponent<MeshRenderer>();
        meshFilter.sharedMesh = BuildIrregularScorchMesh(scorchRadius, Random.Range(0, 100000));

        meshRenderer.material = _scorchMat;
        meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        meshRenderer.receiveShadows = false;
        return go;
    }

    static Mesh BuildIrregularScorchMesh(float radius, int seed)
    {
        var rng = new System.Random(seed);
        var rimCount = rng.Next(8, 13);
        var vertices = new Vector3[rimCount + 1];
        var uvs = new Vector2[vertices.Length];
        vertices[0] = Vector3.zero;
        uvs[0] = new Vector2(0.5f, 0.5f);

        for (var i = 0; i < rimCount; i++)
        {
            var angle = (i / (float)rimCount) * Mathf.PI * 2f + (float)(rng.NextDouble() * 0.55 - 0.275);
            var r = radius * (0.52f + (float)rng.NextDouble() * 0.48f);
            vertices[i + 1] = new Vector3(Mathf.Cos(angle) * r, Mathf.Sin(angle) * r, 0f);
            uvs[i + 1] = new Vector2(
                0.5f + Mathf.Cos(angle) * 0.46f,
                0.5f + Mathf.Sin(angle) * 0.46f);
        }

        var triangles = new int[rimCount * 3];
        for (var i = 0; i < rimCount; i++)
        {
            var tri = i * 3;
            triangles[tri] = 0;
            triangles[tri + 1] = i + 1;
            triangles[tri + 2] = i == rimCount - 1 ? 1 : i + 2;
        }

        var mesh = new Mesh { name = "IrregularScorch" };
        mesh.vertices = vertices;
        mesh.uv = uvs;
        mesh.triangles = triangles;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    Light CreateFlashLight(Transform parent, Vector3 position)
    {
        var go = new GameObject("ImpactFlash");
        go.transform.SetParent(parent, false);
        go.transform.position = position + Vector3.up * 0.05f;

        var light = go.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = lightColor;
        light.intensity = lightPeakIntensity;
        light.range = lightRange;
        light.shadows = LightShadows.None;
        return light;
    }

    int KillSpidersInRadius(Vector3 center)
    {
        if (killRadius <= 0f)
            return 0;

        int targets = 0;

        var radiusSqr = killRadius * killRadius;
        var spiders = SpiderEnemy.AllActive;
        for (var i = 0; i < spiders.Count; i++)
        {
            var spider = spiders[i];
            if (spider == null || spider.IsDead)
                continue;

            var delta = spider.transform.position - center;
            if (useHorizontalKillRadius)
                delta.y = 0f;

            if (delta.sqrMagnitude <= radiusSqr)
            {
                spider.DieFromLightning(center);
                targets++;
            }
        }
        return targets;
    }

    void PlayStrikeSound()
    {
        PlayStrikeClip(strikeClips, strikeVolume);
    }

    void EnsureGlobalStrikeAudio()
    {
        if (_globalStrikeAudio != null)
            return;

        _globalStrikeAudio = gameObject.AddComponent<AudioSource>();
        _globalStrikeAudio.playOnAwake = false;
        _globalStrikeAudio.loop = false;
        _globalStrikeAudio.spatialBlend = 0f;
        _globalStrikeAudio.spatialize = false;
        _globalStrikeAudio.priority = 32;
        _globalStrikeAudio.dopplerLevel = 0f;
    }

    void PlayStrikeClip(AudioClip[] clips, float volume)
    {
        if (clips == null || clips.Length == 0 || volume <= 0.001f)
            return;

        AudioClip clip = null;
        for (var attempt = 0; attempt < clips.Length; attempt++)
        {
            var candidate = clips[Random.Range(0, clips.Length)];
            if (candidate != null)
            {
                clip = candidate;
                break;
            }
        }

        if (clip == null)
            return;

        if (clip.loadState != AudioDataLoadState.Loaded)
            clip.LoadAudioData();

        if (useGlobalStrikeAudio)
        {
            EnsureGlobalStrikeAudio();
            _globalStrikeAudio.PlayOneShot(clip, volume);
            return;
        }

        StaffSpatialSfxPool.TryPlay(
            clip,
            transform.position,
            volume,
            1f,
            40f,
            new Vector2(0.94f, 1.06f),
            StaffSpatialSfxPool.Category.Combat);
    }

    static void PreloadClips(AudioClip[] clips)
    {
        if (clips == null)
            return;

        for (var i = 0; i < clips.Length; i++)
        {
            var clip = clips[i];
            if (clip != null && clip.loadState != AudioDataLoadState.Loaded)
                clip.LoadAudioData();
        }
    }

    Vector3 ResolveGroundImpact(Vector3 point, ref Vector3 normal)
    {
        if (SpiderGroundQuery.TrySampleTerrainHeight(point, out var terrainPoint))
        {
            normal = Vector3.up;
            return terrainPoint;
        }

        if (!snapImpactToGround)
            return point;

        var groundPoint = SnapImpactToGround(point, normal);
        if (groundPoint != point)
            normal = Vector3.up;
        return groundPoint;
    }

    Vector3 SnapImpactToGround(Vector3 point, Vector3 normal)
    {
        var rayOrigin = point + Vector3.up * groundSnapRayHeight;
        if (Physics.Raycast(rayOrigin, Vector3.down, out var hit, groundSnapRayHeight + 40f, groundSnapMask, QueryTriggerInteraction.Ignore))
            return hit.point;

        if (Physics.Raycast(point + normal * 0.35f, -normal, out hit, 8f, groundSnapMask, QueryTriggerInteraction.Ignore))
            return hit.point;

        return point;
    }

    static float ComputePathLength(Vector3[] path)
    {
        if (path == null || path.Length < 2)
            return 0f;

        var length = 0f;
        for (var i = 1; i < path.Length; i++)
            length += Vector3.Distance(path[i - 1], path[i]);
        return length;
    }

    static Vector3[] BuildJaggedPath(
        Vector3 origin,
        Vector3 impactPoint,
        Vector3 direction,
        Vector3 right,
        Vector3 sideways,
        float straightLength,
        int segments,
        float jagAmount,
        float wobblePhase)
    {
        segments = Mathf.Max(segments, 3);
        var path = new Vector3[segments + 1];
        path[0] = origin;

        for (var i = 1; i < segments; i++)
        {
            var t = i / (float)segments;
            var point = origin + direction * (straightLength * t);
            var wave = Mathf.Sin((i * 2.17f) * 1.9f + wobblePhase);
            var wave2 = Mathf.Cos((i * 1.31f) * 2.4f + wobblePhase * 1.35f);
            var falloff = Mathf.Sin(t * Mathf.PI);
            point += (right * wave + sideways * wave2) * (jagAmount * falloff);
            path[i] = point;
        }

        path[segments] = impactPoint;
        return path;
    }

    static Vector3[] BuildFloorLightningPath(
        Vector3 origin,
        Vector3 direction,
        Vector3 perpendicular,
        float length,
        int segments,
        float jagAmount,
        int seed)
    {
        segments = Mathf.Max(segments, 4);
        var path = new Vector3[segments + 1];
        var tip = origin + direction * length;
        path[0] = tip;

        var rng = new System.Random(seed);
        var step = length / segments;
        var sideSign = rng.NextDouble() > 0.5 ? 1f : -1f;
        var current = tip;

        for (var i = 1; i <= segments; i++)
        {
            if (i == segments)
            {
                path[i] = origin;
                break;
            }

            var t = i / (float)segments;
            var falloff = Mathf.Lerp(1f, 0.08f, t);
            var jag = jagAmount * falloff * sideSign * (0.75f + (float)rng.NextDouble() * 0.5f);
            sideSign *= -1f;
            current += -direction * step + perpendicular * jag;
            path[i] = current;
        }

        return path;
    }

    static void SetFullBoltLine(
        LineRenderer line,
        Vector3[] path,
        float width,
        Color startColor,
        Color endColor)
    {
        if (line == null || path == null || path.Length < 2)
            return;

        line.positionCount = path.Length;
        for (var i = 0; i < path.Length; i++)
            line.SetPosition(i, path[i]);

        line.widthMultiplier = width;
        line.widthCurve = BuildBoltWidthCurve();
        line.startColor = startColor;
        line.endColor = endColor;
    }

    static LineRenderer CreateBoltLine(Transform parent, string name, float width, Color color, int sortingOrder)
    {
        var child = new GameObject(name);
        child.transform.SetParent(parent, false);

        var line = child.AddComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        line.numCapVertices = 10;
        line.numCornerVertices = 6;
        line.textureMode = LineTextureMode.Stretch;
        line.alignment = LineAlignment.View;
        line.widthMultiplier = width;
        line.widthCurve = BuildBoltWidthCurve();
        line.sortingOrder = sortingOrder;
        line.startColor = color;
        line.endColor = color;
        line.positionCount = 2;
        line.generateLightingData = false;
        return line;
    }

    static void UpdateBoltLine(
        LineRenderer line,
        Vector3[] path,
        float headDistance,
        float width,
        Color color,
        float alpha)
    {
        if (path == null || path.Length < 2)
            return;

        if (headDistance <= 1e-5f)
        {
            line.positionCount = 2;
            line.SetPosition(0, path[0]);
            line.SetPosition(1, path[0]);
            return;
        }

        var count = 1;
        var travelled = 0f;
        for (var i = 1; i < path.Length; i++)
        {
            var seg = Vector3.Distance(path[i - 1], path[i]);
            if (travelled + seg >= headDistance)
            {
                var segT = (headDistance - travelled) / Mathf.Max(seg, 1e-5f);
                line.positionCount = count + 1;
                for (var p = 0; p < count; p++)
                    line.SetPosition(p, path[p]);
                line.SetPosition(count, Vector3.Lerp(path[i - 1], path[i], segT));
                break;
            }

            travelled += seg;
            count = i + 1;
            if (i == path.Length - 1)
            {
                line.positionCount = count;
                for (var p = 0; p < count; p++)
                    line.SetPosition(p, path[p]);
            }
        }

        line.widthMultiplier = width;
        line.widthCurve = BuildBoltWidthCurve();
        var c = new Color(color.r, color.g, color.b, color.a * alpha);
        line.startColor = c;
        line.endColor = new Color(c.r * 0.96f, c.g * 0.98f, c.b, c.a * 0.82f);
    }

    static AnimationCurve BuildBoltWidthCurve()
    {
        return AnimationCurve.Linear(0f, 1f, 1f, 0.88f);
    }
}
