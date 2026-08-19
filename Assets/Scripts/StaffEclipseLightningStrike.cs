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
    [SerializeField] float boltTravelSpeed = 165f;
    [SerializeField] float startCoreWidth = 0.38f;
    [SerializeField] float endCoreWidth = 0.045f;
    [SerializeField] float startHaloWidth = 0.72f;
    [SerializeField] float endHaloWidth = 0.09f;
    [SerializeField] int jagSegments = 32;
    [SerializeField] float jagAmount = 0.88f;
    [SerializeField] float wobbleSpeed = 48f;
    [SerializeField] float fadeDuration = 0.38f;
    [SerializeField] int maxConcurrentStrikes = 2;

    [Header("Colors")]
    [SerializeField] Color coreColor = new(0.92f, 0.97f, 1f, 1f);
    [SerializeField] Color haloColor = new(0.72f, 0.88f, 1f, 0.62f);

    [Header("Impact light")]
    [SerializeField] float lightPeakIntensity = 68f;
    [SerializeField] float lightRange = 48f;
    [SerializeField] float lightFadeDuration = 0.55f;
    [SerializeField] Color lightColor = new(0.88f, 0.94f, 1f, 1f);

    [Header("Scorch")]
    [SerializeField] float scorchRadius = 4f;
    [SerializeField] float scorchLifetime = 2.6f;
    [SerializeField] float floorEffectDelay = 0.05f;

    [Header("Floor spikes")]
    [SerializeField] int floorSpikeCount = 12;
    [SerializeField] float floorSpikeLength = 3.8f;
    [SerializeField] float floorSpikeWidth = 0.055f;
    [SerializeField] float floorSpikeFadeDuration = 0.65f;

    [Header("AoE damage")]
    [SerializeField] float killRadius = 6f;
    [Tooltip("Measure kill radius on the ground plane (XZ) instead of full 3D distance.")]
    [SerializeField] bool useHorizontalKillRadius = true;

    [Header("Audio")]
    [SerializeField] AudioClip[] strikeClips;
    [SerializeField] AudioClip[] impactClips;
    [SerializeField] float strikeVolume = 0.9f;
    [SerializeField] float impactVolume = 1f;
    [SerializeField] float audibleRange = 28f;

    Material _coreMat;
    Material _haloMat;
    Material _flareMat;
    Material _sparkMat;
    Material _scorchMat;
    Material _scorchGlowMat;
    int _activeStrikes;

    void Awake()
    {
        if (lightningPostFx == null)
            lightningPostFx = StaffLightningPostFX.Instance;

        EnsureMaterials();
    }

    public void PlayStrike(Vector3 impactPoint, Vector3 impactNormal)
    {
        if (_activeStrikes >= maxConcurrentStrikes)
            return;

        StartCoroutine(StrikeRoutine(impactPoint, impactNormal));
    }

    IEnumerator StrikeRoutine(Vector3 impactPoint, Vector3 impactNormal)
    {
        _activeStrikes++;
        try
        {
            yield return StrikeRoutineInternal(impactPoint, impactNormal);
        }
        finally
        {
            _activeStrikes--;
        }
    }

    IEnumerator StrikeRoutineInternal(Vector3 impactPoint, Vector3 impactNormal)
    {
        EnsureMaterials();

        var normal = impactNormal.sqrMagnitude > 1e-6f ? impactNormal.normalized : Vector3.up;
        var skyOrigin = impactPoint + Vector3.up * strikeHeight;
        var direction = (impactPoint - skyOrigin).normalized;
        var length = Vector3.Distance(skyOrigin, impactPoint);

        var right = Vector3.Cross(direction, Vector3.up);
        if (right.sqrMagnitude < 1e-4f)
            right = Vector3.Cross(direction, Vector3.forward);
        right.Normalize();
        var sideways = Vector3.Cross(right, direction).normalized;

        var boltRoot = new GameObject("EclipseBolt");
        var core = CreateBoltLine(boltRoot.transform, "Core", startCoreWidth, coreColor, 2);
        var halo = CreateBoltLine(boltRoot.transform, "Halo", startHaloWidth, haloColor, 1);
        core.material = _coreMat;
        halo.material = _haloMat;

        var flarePs = CreateTopFlare(null, skyOrigin, -direction);
        var sparkPs = CreateImpactSparks(null, impactPoint, normal);

        PlayStrikeAudioAtStart(impactPoint);
        lightningPostFx ??= StaffLightningPostFX.Instance;
        lightningPostFx?.PulseLightning();

        flarePs.Play(true);
        Destroy(flarePs.gameObject, 0.45f);

        var headDistance = 0f;
        var travelDone = false;
        var impactHandled = false;
        var fadeElapsed = 0f;
        var wobblePhase = Random.Range(0f, 100f);
        var segmentCount = Mathf.Clamp(Mathf.RoundToInt(length * 0.38f), jagSegments, 64);
        Vector3[] finalPath = null;

        while (true)
        {
            wobblePhase += Time.deltaTime * wobbleSpeed;
            finalPath = BuildJaggedPath(skyOrigin, direction, right, sideways, length, segmentCount, jagAmount, wobblePhase);

            if (!travelDone)
            {
                headDistance += boltTravelSpeed * Time.deltaTime;
                if (headDistance >= length)
                {
                    headDistance = length;
                    travelDone = true;
                }

                var progress = Mathf.Clamp01(headDistance / Mathf.Max(length, 0.01f));
                var coreWidth = Mathf.Lerp(startCoreWidth, endCoreWidth, progress);
                var haloWidth = Mathf.Lerp(startHaloWidth, endHaloWidth, progress);

                UpdateBoltLine(core, finalPath, headDistance, coreWidth, coreColor, 1f);
                UpdateBoltLine(halo, finalPath, headDistance, haloWidth, haloColor, 1f);

                if (travelDone && !impactHandled)
                {
                    impactHandled = true;
                    sparkPs.Play(true);
                    KillSpidersInRadius(impactPoint);
                    Destroy(sparkPs.gameObject, 1.4f);
                }

                yield return null;
                continue;
            }

            fadeElapsed += Time.deltaTime;
            if (fadeElapsed >= fadeDuration)
                break;

            var intensity = 1f - fadeElapsed / fadeDuration;
            var tailWidthCore = endCoreWidth * intensity;
            var tailWidthHalo = endHaloWidth * intensity;
            UpdateBoltLine(core, finalPath, length, tailWidthCore, coreColor, intensity);
            UpdateBoltLine(halo, finalPath, length, tailWidthHalo, haloColor, intensity);
            yield return null;
        }

        Destroy(boltRoot);

        if (floorEffectDelay > 0f)
            yield return new WaitForSeconds(floorEffectDelay);

        var impactRoot = new GameObject("EclipseImpactFx");
        impactRoot.transform.position = impactPoint;

        var scorch = CreateScorchQuad(impactRoot.transform, impactPoint, normal);
        var floorGlow = CreateFloorGlowBurst(impactRoot.transform, impactPoint, normal);
        var floorSpikes = CreateFloorSpikes(impactRoot.transform, impactPoint, normal);
        var flashLight = CreateFlashLight(impactRoot.transform, impactPoint);

        floorGlow.Play(true);
        StartCoroutine(FadeFloorSpikesRoutine(floorSpikes));
        StartCoroutine(FadeLightRoutine(flashLight));
        StartCoroutine(FadeScorchRoutine(scorch, impactRoot));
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

    IEnumerator FadeScorchRoutine(GameObject scorch, GameObject impactRoot)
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
        var elapsed = 0f;
        while (elapsed < scorchLifetime)
        {
            elapsed += Time.deltaTime;
            var t = elapsed / scorchLifetime;
            var alpha = Mathf.Lerp(0.9f, 0f, t * t);
            ApplyScorchAlpha(mat, alpha);
            yield return null;
        }

        if (impactRoot != null)
            Destroy(impactRoot);
    }

    void EnsureMaterials()
    {
        if (_coreMat == null)
            _coreMat = StaffQuestVfxUtil.CreateSolidBoltLineMaterial(new Color(5.5f, 6.2f, 9.5f, 1f));

        if (_haloMat == null)
            _haloMat = StaffQuestVfxUtil.CreateSolidBoltLineMaterial(new Color(3.2f, 4.2f, 7f, 0.55f));

        if (_flareMat == null)
            _flareMat = StaffQuestVfxUtil.CreateParticleMaterial(new Color(4.2f, 4.9f, 7.2f, 1f), additive: true);

        if (_sparkMat == null)
            _sparkMat = StaffQuestVfxUtil.CreateParticleMaterial(new Color(5.2f, 5.9f, 8.5f, 1f), additive: true);

        if (_scorchMat == null)
            _scorchMat = StaffQuestVfxUtil.CreateParticleMaterial(new Color(0.08f, 0.1f, 0.14f, 0.88f), alphaBlend: true);

        if (_scorchGlowMat == null)
            _scorchGlowMat = StaffQuestVfxUtil.CreateParticleMaterial(new Color(3.8f, 4.5f, 6.5f, 0.72f), additive: true);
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
        main.duration = 0.12f;
        main.loop = false;
        main.startLifetime = 0.22f;
        main.startSpeed = 5f;
        main.startSize = 1.85f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 16;
        main.playOnAwake = false;

        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 12) });

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.38f;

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
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.22f, 0.5f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(3f, 8.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.32f, 0.62f);
        main.gravityModifier = 0.35f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 40;
        main.playOnAwake = false;

        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 32) });

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Hemisphere;
        shape.radius = 0.48f;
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
        main.duration = 0.4f;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.65f, 1.25f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.2f, 0.95f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.75f, 1.55f);
        main.gravityModifier = 0.05f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 36;
        main.playOnAwake = false;

        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 28) });

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = scorchRadius * 0.72f;

        var colorOverLifetime = ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(0.95f, 0.98f, 1f), 0f),
                new GradientColorKey(new Color(0.82f, 0.92f, 1f), 1f)
            },
            new[] { new GradientAlphaKey(0.82f, 0f), new GradientAlphaKey(0f, 1f) });
        colorOverLifetime.color = gradient;

        var sizeOverLifetime = ps.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.75f, 1f, 1.25f));

        var renderer = go.GetComponent<ParticleSystemRenderer>();
        StaffQuestVfxUtil.ConfigureParticleRenderer(ps, _scorchGlowMat, additive: true);
        return ps;
    }

    List<LineRenderer> CreateFloorSpikes(Transform parent, Vector3 position, Vector3 normal)
    {
        var spikes = new List<LineRenderer>();
        if (floorSpikeCount <= 0 || floorSpikeLength <= 0f)
            return spikes;

        GetFloorBasis(normal, out var tangent, out var bitangent);

        for (var i = 0; i < floorSpikeCount; i++)
        {
            var angle = (i / (float)floorSpikeCount) * Mathf.PI * 2f + Random.Range(-0.18f, 0.18f);
            var dir = (tangent * Mathf.Cos(angle) + bitangent * Mathf.Sin(angle)).normalized;
            var length = floorSpikeLength * Random.Range(0.72f, 1.08f);
            var origin = position + normal * 0.018f;
            var line = CreateBoltLine(parent, $"FloorSpike_{i}", floorSpikeWidth, coreColor, 0);
            line.material = _coreMat;
            line.positionCount = 2;
            line.SetPosition(0, origin);
            line.SetPosition(1, origin + dir * length);
            line.startColor = coreColor;
            line.endColor = new Color(haloColor.r, haloColor.g, haloColor.b, haloColor.a * 0.35f);
            spikes.Add(line);
        }

        return spikes;
    }

    static void GetFloorBasis(Vector3 normal, out Vector3 tangent, out Vector3 bitangent)
    {
        tangent = Vector3.Cross(normal, Vector3.up);
        if (tangent.sqrMagnitude < 1e-4f)
            tangent = Vector3.Cross(normal, Vector3.forward);
        tangent.Normalize();
        bitangent = Vector3.Cross(normal, tangent).normalized;
    }

    IEnumerator FadeFloorSpikesRoutine(List<LineRenderer> spikes)
    {
        if (spikes == null || spikes.Count == 0)
            yield break;

        var elapsed = 0f;
        var duration = Mathf.Max(floorSpikeFadeDuration, 0.05f);
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            var alpha = 1f - Mathf.Clamp01(elapsed / duration);
            for (var i = 0; i < spikes.Count; i++)
            {
                var spike = spikes[i];
                if (spike == null)
                    continue;

                var core = new Color(coreColor.r, coreColor.g, coreColor.b, coreColor.a * alpha);
                var tip = new Color(haloColor.r, haloColor.g, haloColor.b, haloColor.a * alpha * 0.35f);
                spike.startColor = core;
                spike.endColor = tip;
            }

            yield return null;
        }

        for (var i = 0; i < spikes.Count; i++)
        {
            if (spikes[i] != null)
                Destroy(spikes[i].gameObject);
        }
    }

    GameObject CreateScorchQuad(Transform parent, Vector3 position, Vector3 normal)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        go.name = "Scorch";
        go.transform.SetParent(parent, false);
        go.transform.SetPositionAndRotation(position + normal * 0.012f, Quaternion.LookRotation(normal));
        go.transform.localScale = Vector3.one * (scorchRadius * 2f);

        var collider = go.GetComponent<Collider>();
        if (collider != null)
            Destroy(collider);

        var renderer = go.GetComponent<Renderer>();
        renderer.material = _scorchMat;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return go;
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

    void PlayStrikeAudioAtStart(Vector3 impactPoint)
    {
        PlayStrikeSound(impactPoint);
        PlayImpactSound(impactPoint);
    }

    void KillSpidersInRadius(Vector3 center)
    {
        if (killRadius <= 0f)
            return;

        var radiusSqr = killRadius * killRadius;
        var spiders = FindObjectsByType<SpiderEnemy>(FindObjectsInactive.Exclude);
        for (var i = 0; i < spiders.Length; i++)
        {
            var spider = spiders[i];
            if (spider == null)
                continue;

            var delta = spider.transform.position - center;
            if (useHorizontalKillRadius)
                delta.y = 0f;

            if (delta.sqrMagnitude <= radiusSqr)
                spider.DieFromLightning(center);
        }
    }

    void PlayStrikeSound(Vector3 position)
    {
        PlaySpatialClip(strikeClips, position, strikeVolume);
    }

    void PlayImpactSound(Vector3 position)
    {
        PlaySpatialClip(impactClips, position, impactVolume);
    }

    void PlaySpatialClip(AudioClip[] clips, Vector3 position, float volume)
    {
        if (clips == null || clips.Length == 0)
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

        var go = new GameObject("EclipseStrikeSfx");
        go.transform.position = position;

        var source = go.AddComponent<AudioSource>();
        source.clip = clip;
        source.volume = volume;
        source.spatialBlend = 1f;
        source.rolloffMode = AudioRolloffMode.Logarithmic;
        source.minDistance = 1f;
        source.maxDistance = audibleRange;
        source.dopplerLevel = 0f;
        source.playOnAwake = false;
        source.Play();

        Destroy(go, clip.length + 0.2f);
    }

    static Vector3[] BuildJaggedPath(
        Vector3 origin,
        Vector3 direction,
        Vector3 right,
        Vector3 up,
        float length,
        int segments,
        float jagAmount,
        float wobblePhase)
    {
        segments = Mathf.Max(segments, 3);
        var path = new Vector3[segments + 1];

        for (var i = 0; i <= segments; i++)
        {
            var t = i / (float)segments;
            var point = origin + direction * (length * t);
            if (i > 0 && i < segments)
            {
                var wave = Mathf.Sin((i * 2.17f) * 1.9f + wobblePhase);
                var wave2 = Mathf.Cos((i * 1.31f) * 2.4f + wobblePhase * 1.35f);
                var falloff = Mathf.Sin(t * Mathf.PI);
                point += (right * wave + up * wave2) * (jagAmount * falloff);
            }

            path[i] = point;
        }

        return path;
    }

    static LineRenderer CreateBoltLine(Transform parent, string name, float width, Color color, int sortingOrder)
    {
        var child = new GameObject(name);
        child.transform.SetParent(parent, false);

        var line = child.AddComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        line.numCapVertices = 6;
        line.numCornerVertices = 3;
        line.textureMode = LineTextureMode.Stretch;
        line.alignment = LineAlignment.View;
        line.widthMultiplier = width;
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
        var c = new Color(color.r, color.g, color.b, color.a * alpha);
        line.startColor = c;
        line.endColor = new Color(c.r * 0.92f, c.g * 0.96f, c.b, c.a * 0.28f);
    }
}
