using System.Collections;
using UnityEngine;

/// <summary>
/// Sky-to-ground lightning when an Eclipse marker hits a surface.
/// Tutorial-style arc (top flare, traveling bolt that thins, impact sparks + scorch, light flash).
/// Uses MagicStaff/EclipseLightningStrike shader instead of VFX Graph for Quest-friendly cost.
/// </summary>
public class StaffEclipseLightningStrike : MonoBehaviour
{
    [Header("References")]
    [SerializeField] Material strikeMaterial;
    [SerializeField] StaffLightningPostFX lightningPostFx;

    [Header("Strike")]
    [SerializeField] float strikeHeight = 12f;
    [SerializeField] float boltTravelSpeed = 95f;
    [SerializeField] float startCoreWidth = 0.11f;
    [SerializeField] float endCoreWidth = 0.012f;
    [SerializeField] float startHaloWidth = 0.2f;
    [SerializeField] float endHaloWidth = 0.028f;
    [SerializeField] int jagSegments = 16;
    [SerializeField] float jagAmount = 0.22f;
    [SerializeField] float wobbleSpeed = 48f;
    [SerializeField] float fadeDuration = 0.08f;
    [SerializeField] int maxConcurrentStrikes = 2;

    [Header("Colors")]
    [SerializeField] Color coreColor = new(1f, 0.92f, 0.72f, 1f);
    [SerializeField] Color haloColor = new(1f, 0.72f, 0.28f, 0.35f);

    [Header("Impact light")]
    [SerializeField] float lightPeakIntensity = 18f;
    [SerializeField] float lightRange = 14f;
    [SerializeField] float lightFadeDuration = 0.35f;
    [SerializeField] Color lightColor = new(1f, 0.82f, 0.45f, 1f);

    [Header("Scorch")]
    [SerializeField] float scorchRadius = 0.45f;
    [SerializeField] float scorchLifetime = 1.8f;

    [Header("Audio")]
    [SerializeField] AudioClip[] strikeClips;
    [SerializeField] AudioClip[] impactClips;
    [SerializeField] float strikeVolume = 0.9f;
    [SerializeField] float impactVolume = 1f;
    [SerializeField] float audibleRange = 28f;

    Material _coreMat;
    Material _haloMat;
    Material _flareMat;
    Material _scorchMat;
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

        var root = new GameObject("EclipseLightningStrike");
        var core = CreateBoltLine(root.transform, "Core", startCoreWidth, coreColor, 2);
        var halo = CreateBoltLine(root.transform, "Halo", startHaloWidth, haloColor, 1);
        core.sharedMaterial = _coreMat;
        halo.sharedMaterial = _haloMat;

        var flarePs = CreateTopFlare(root.transform, skyOrigin, -direction);
        var sparkPs = CreateImpactSparks(root.transform, impactPoint, normal);
        var scorch = CreateScorchQuad(root.transform, impactPoint, normal);
        var flashLight = CreateFlashLight(root.transform, impactPoint);

        PlayStrikeSound(skyOrigin);
        lightningPostFx ??= StaffLightningPostFX.Instance;
        lightningPostFx?.PulseLightning();

        flarePs.Play(true);

        var headDistance = 0f;
        var travelDone = false;
        var impactPlayed = false;
        var fadeElapsed = 0f;
        var wobblePhase = Random.Range(0f, 100f);
        var segmentCount = Mathf.Clamp(Mathf.RoundToInt(length * 0.35f), jagSegments, 32);

        while (true)
        {
            wobblePhase += Time.deltaTime * wobbleSpeed;
            var path = BuildJaggedPath(skyOrigin, direction, right, sideways, length, segmentCount, jagAmount, wobblePhase);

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

                UpdateBoltLine(core, path, headDistance, coreWidth, coreColor, 1f);
                UpdateBoltLine(halo, path, headDistance, haloWidth, haloColor, 1f);

                if (travelDone && !impactPlayed)
                {
                    impactPlayed = true;
                    sparkPs.Play(true);
                    PlayImpactSound(impactPoint);
                    StartCoroutine(FadeLightRoutine(flashLight));
                    StartCoroutine(FadeScorchRoutine(scorch));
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
            UpdateBoltLine(core, path, length, tailWidthCore, coreColor, intensity);
            UpdateBoltLine(halo, path, length, tailWidthHalo, haloColor, intensity);
            yield return null;
        }

        Destroy(root);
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

    IEnumerator FadeScorchRoutine(GameObject scorch)
    {
        if (scorch == null)
            yield break;

        var renderer = scorch.GetComponent<Renderer>();
        if (renderer == null)
        {
            Destroy(scorch, scorchLifetime);
            yield break;
        }

        var mat = renderer.material;
        var elapsed = 0f;
        while (elapsed < scorchLifetime)
        {
            elapsed += Time.deltaTime;
            var t = elapsed / scorchLifetime;
            var alpha = Mathf.Lerp(0.75f, 0f, t * t);
            ApplyScorchAlpha(mat, alpha);
            yield return null;
        }

        Destroy(scorch);
    }

    void EnsureMaterials()
    {
        if (_coreMat == null)
        {
            _coreMat = CreateStrikeMaterial(new Color(2.8f, 3.4f, 5.5f, 1f));
            _coreMat.SetFloat("_EdgeSoftness", 0.28f);
            _coreMat.SetFloat("_Intensity", 2.6f);
        }

        if (_haloMat == null)
        {
            _haloMat = CreateStrikeMaterial(new Color(2.2f, 1.6f, 0.55f, 0.45f));
            _haloMat.SetFloat("_EdgeSoftness", 0.55f);
            _haloMat.SetFloat("_Intensity", 1.6f);
        }

        if (_flareMat == null)
        {
            _flareMat = CreateFallbackParticleMaterial(new Color(3f, 2.4f, 1.1f, 1f));
        }

        if (_scorchMat == null)
        {
            _scorchMat = CreateFallbackParticleMaterial(new Color(0.08f, 0.06f, 0.04f, 0.75f));
            if (_scorchMat.HasProperty("_Surface"))
                _scorchMat.SetFloat("_Surface", 1f);
            if (_scorchMat.HasProperty("_Blend"))
                _scorchMat.SetFloat("_Blend", 0f);
        }
    }

    Material CreateStrikeMaterial(Color hdrColor)
    {
        if (strikeMaterial != null)
        {
            var mat = new Material(strikeMaterial);
            if (mat.HasProperty("_BaseColor"))
                mat.SetColor("_BaseColor", hdrColor);
            return mat;
        }

        var shader = Shader.Find("MagicStaff/EclipseLightningStrike")
            ?? Shader.Find("Universal Render Pipeline/Particles/Unlit");
        var fallback = new Material(shader);
        if (fallback.HasProperty("_BaseColor"))
            fallback.SetColor("_BaseColor", hdrColor);
        else if (fallback.HasProperty("_Color"))
            fallback.SetColor("_Color", hdrColor);
        return fallback;
    }

    static Material CreateFallbackParticleMaterial(Color hdrColor)
    {
        var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
            ?? Shader.Find("Sprites/Default");
        var mat = new Material(shader);
        if (mat.HasProperty("_Surface"))
            mat.SetFloat("_Surface", 1f);
        if (mat.HasProperty("_Blend"))
            mat.SetFloat("_Blend", 1f);
        if (mat.HasProperty("_BaseColor"))
            mat.SetColor("_BaseColor", hdrColor);
        else if (mat.HasProperty("_Color"))
            mat.SetColor("_Color", hdrColor);
        return mat;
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
        go.transform.SetParent(parent, false);
        go.transform.SetPositionAndRotation(position, Quaternion.LookRotation(direction));

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.duration = 0.15f;
        main.loop = false;
        main.startLifetime = 0.12f;
        main.startSpeed = 2.5f;
        main.startSize = 0.35f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 8;
        main.playOnAwake = false;

        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 6) });

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.04f;

        var colorOverLifetime = ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(1f, 0.95f, 0.75f), 0f),
                new GradientColorKey(new Color(1f, 0.55f, 0.15f), 1f)
            },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        colorOverLifetime.color = gradient;

        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.material = _flareMat;
        return ps;
    }

    ParticleSystem CreateImpactSparks(Transform parent, Vector3 position, Vector3 normal)
    {
        var go = new GameObject("ImpactSparks");
        go.transform.SetParent(parent, false);
        go.transform.SetPositionAndRotation(position + normal * 0.01f, Quaternion.LookRotation(normal));

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.duration = 0.2f;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.08f, 0.22f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.5f, 4.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.008f, 0.02f);
        main.gravityModifier = 0.8f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 24;
        main.playOnAwake = false;

        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 18) });

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = 0.06f;

        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.material = _flareMat;
        return ps;
    }

    GameObject CreateScorchQuad(Transform parent, Vector3 position, Vector3 normal)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        go.name = "Scorch";
        go.transform.SetParent(parent, false);
        go.transform.SetPositionAndRotation(position + normal * 0.005f, Quaternion.LookRotation(normal));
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
        line.numCapVertices = 3;
        line.numCornerVertices = 2;
        line.textureMode = LineTextureMode.Stretch;
        line.alignment = LineAlignment.View;
        line.widthMultiplier = width;
        line.sortingOrder = sortingOrder;
        line.startColor = color;
        line.endColor = color;
        line.positionCount = 2;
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
        line.endColor = new Color(c.r * 0.85f, c.g * 0.75f, c.b * 0.55f, c.a * 0.2f);
    }
}
