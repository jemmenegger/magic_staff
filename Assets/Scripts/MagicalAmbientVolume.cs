using UnityEngine;

/// <summary>
/// Soft glowing ambient dots inside a box volume.
/// Uses particle systems already placed as children when present; otherwise builds at runtime.
/// </summary>
public class MagicalAmbientVolume : MonoBehaviour
{
    [Header("Look")]
    [SerializeField] Material dotMaterialTemplate;
    [SerializeField] Texture2D softDotTexture;

    [Header("Volume")]
    [SerializeField] Vector3 volumeSize = new(22f, 3.8f, 22f);
    [SerializeField] Vector3 volumeOffset = new(0f, 1.6f, 0f);

    [Header("Runtime build (only if no child particle systems exist)")]
    [SerializeField] bool spawnMotes = false;

    [Header("Fireflies")]
    [SerializeField] int maxFireflies = 50;
    [SerializeField] float fireflyEmissionRate = 4f;
    [SerializeField] Vector2 fireflyLifetime = new(5f, 11f);
    [SerializeField] Vector2 fireflySize = new(0.018f, 0.055f);
    [SerializeField] Vector2 fireflySpeed = new(0.002f, 0.012f);

    [Header("Soft motes")]
    [SerializeField] int maxMotes = 24;
    [SerializeField] float moteEmissionRate = 3f;
    [SerializeField] Vector2 moteLifetime = new(8f, 16f);
    [SerializeField] Vector2 moteSize = new(0.035f, 0.1f);
    [SerializeField] Vector2 moteSpeed = new(0.003f, 0.018f);

    [Header("Colors")]
    [SerializeField] Color colorA = new(0.55f, 1.35f, 1.65f, 1f);
    [SerializeField] Color colorB = new(1.45f, 1.05f, 0.42f, 1f);
    [SerializeField] Color colorC = new(0.95f, 0.55f, 1.55f, 1f);
    [SerializeField] Color softMoteColor = new(0.35f, 0.75f, 1.05f, 0.35f);

    [Header("Motion")]
    [SerializeField] float wanderNoiseStrength = 0.016f;
    [SerializeField] float wanderNoiseSpeed = 0.042f;
    [SerializeField] float velocityDrag = 0.88f;

    [Header("Narrator reactive")]
    [SerializeField] NarratorAudioLevel audioLevel;
    [SerializeField] float speakEmissionBoost = 2.6f;
    [SerializeField] float speakColorBoost = 3.1f;
    [SerializeField] float speakSizeBoost = 1.45f;
    [SerializeField] float speakBoostFloor = 0.32f;

    struct FireflyLayer
    {
        public ParticleSystem System;
        public ParticleSystemRenderer Renderer;
        public Material Material;
        public float BaseEmissionRate;
        public Color BaseColor;
        public float BaseMaxParticleSize;
    }

    Material _fireflyMat;
    Material _moteMat;
    readonly System.Collections.Generic.List<FireflyLayer> _fireflyLayers = new();
    bool _initialized;

    void Start()
    {
        audioLevel ??= FindAnyObjectByType<NarratorAudioLevel>();
        InitializeIfNeeded();
    }

    void LateUpdate()
    {
        if (!_initialized || _fireflyLayers.Count == 0)
            return;

        ApplyNarratorBoost(GetSpeakLevel());
    }

    float GetSpeakLevel()
    {
        var level = audioLevel != null ? audioLevel.Level : 0f;
        if (audioLevel != null && audioLevel.IsSpeaking)
            level = Mathf.Max(level, speakBoostFloor);
        return Mathf.Clamp01(level);
    }

    void ApplyNarratorBoost(float level)
    {
        for (var i = 0; i < _fireflyLayers.Count; i++)
        {
            var layer = _fireflyLayers[i];
            if (layer.System == null || layer.Material == null)
                continue;

            var emission = layer.System.emission;
            emission.rateOverTime = Mathf.Lerp(
                layer.BaseEmissionRate,
                layer.BaseEmissionRate * speakEmissionBoost,
                level);

            var boosted = Color.Lerp(layer.BaseColor, layer.BaseColor * speakColorBoost, level);
            if (layer.Material.HasProperty("_BaseColor"))
                layer.Material.SetColor("_BaseColor", boosted);
            else if (layer.Material.HasProperty("_Color"))
                layer.Material.SetColor("_Color", boosted);

            if (layer.Renderer != null)
            {
                layer.Renderer.maxParticleSize = Mathf.Lerp(
                    layer.BaseMaxParticleSize,
                    layer.BaseMaxParticleSize * speakSizeBoost,
                    level);
            }
        }
    }

    void OnDestroy()
    {
        for (var i = 0; i < _fireflyLayers.Count; i++)
        {
            if (_fireflyLayers[i].Material != null)
                Destroy(_fireflyLayers[i].Material);
        }

        _fireflyLayers.Clear();

        if (_fireflyMat != null)
            Destroy(_fireflyMat);
        if (_moteMat != null)
            Destroy(_moteMat);
    }

    void InitializeIfNeeded()
    {
        if (_initialized)
            return;

        EnsureMaterials();

        var existing = GetComponentsInChildren<ParticleSystem>(true);
        if (existing.Length > 0)
        {
            ConfigureSceneLayers(existing);
            CacheFireflyLayers(existing);
            _initialized = true;
            return;
        }

        BuildVolume();
        CacheFireflyLayers(GetComponentsInChildren<ParticleSystem>(true));
        _initialized = true;
    }

    void CacheFireflyLayers(ParticleSystem[] systems)
    {
        _fireflyLayers.Clear();

        for (var i = 0; i < systems.Length; i++)
        {
            var ps = systems[i];
            if (ps == null || ps.name.IndexOf("Mote", System.StringComparison.OrdinalIgnoreCase) >= 0)
                continue;

            var renderer = ps.GetComponent<ParticleSystemRenderer>();
            if (renderer == null)
                continue;

            var material = renderer.material;
            var baseColor = colorA;
            if (material.HasProperty("_BaseColor"))
                baseColor = material.GetColor("_BaseColor");
            else if (material.HasProperty("_Color"))
                baseColor = material.GetColor("_Color");

            _fireflyLayers.Add(new FireflyLayer
            {
                System = ps,
                Renderer = renderer,
                Material = material,
                BaseEmissionRate = ps.emission.rateOverTime.constant,
                BaseColor = baseColor,
                BaseMaxParticleSize = renderer.maxParticleSize
            });
        }
    }

    void ConfigureSceneLayers(ParticleSystem[] systems)
    {
        foreach (var ps in systems)
        {
            if (ps == null)
                continue;

            DisableBrokenVelocityModule(ps);
            ApplyGentleAmbientMotion(ps);
            ConfigureSceneParticle(ps);
        }
    }

    void ApplyGentleAmbientMotion(ParticleSystem ps)
    {
        var main = ps.main;
        main.startSpeed = new ParticleSystem.MinMaxCurve(fireflySpeed.x, fireflySpeed.y);
        main.startLifetime = new ParticleSystem.MinMaxCurve(fireflyLifetime.x, fireflyLifetime.y);
        main.startSize = new ParticleSystem.MinMaxCurve(fireflySize.x, fireflySize.y);
        main.gravityModifier = 0f;

        var emission = ps.emission;
        emission.rateOverTime = fireflyEmissionRate;

        var limitVelocity = ps.limitVelocityOverLifetime;
        limitVelocity.enabled = true;
        limitVelocity.drag = velocityDrag;
        limitVelocity.dampen = 0.18f;
        limitVelocity.multiplyDragByParticleSize = true;
        limitVelocity.multiplyDragByParticleVelocity = true;

        var noise = ps.noise;
        noise.enabled = true;
        noise.strength = wanderNoiseStrength;
        noise.frequency = wanderNoiseSpeed;
        noise.scrollSpeed = wanderNoiseSpeed * 0.22f;
        noise.damping = true;
        noise.quality = ParticleSystemNoiseQuality.Low;

        var colorOverLifetime = ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        colorOverLifetime.color = BuildFireflyTwinkleGradient();
    }

    static void DisableBrokenVelocityModule(ParticleSystem ps)
    {
        var velocity = ps.velocityOverLifetime;
        if (!velocity.enabled)
            return;

        // Mixed x/y/z curve modes break simulation ("Velocity curves must all be in the same mode").
        velocity.enabled = false;
    }

    void ConfigureSceneParticle(ParticleSystem ps)
    {
        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        if (renderer == null)
            return;

        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.minParticleSize = 0f;
        renderer.maxParticleSize = 12f;
        renderer.sortMode = ParticleSystemSortMode.Distance;

        var mat = renderer.material;
        StaffQuestVfxUtil.EnsureTransparentParticleMaterial(mat);
        StaffQuestVfxUtil.BindParticleTexture(mat, ResolveDotTexture());

        if (!ps.isPlaying)
            ps.Play(true);
    }

    void ConfigureParticleSystem(ParticleSystem ps, Material templateMaterial)
    {
        DisableBrokenVelocityModule(ps);

        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        if (renderer == null)
            return;

        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.minParticleSize = 0f;
        renderer.maxParticleSize = 12f;
        renderer.sortMode = ParticleSystemSortMode.Distance;

        if (templateMaterial != null)
        {
            var mat = new Material(templateMaterial);
            StaffQuestVfxUtil.ConfigureParticleRenderer(ps, mat, ResolveDotTexture());
        }
        else
        {
            ConfigureSceneParticle(ps);
        }

        if (!ps.isPlaying)
            ps.Play(true);
    }

    void BuildVolume()
    {
        EnsureMaterials();

        var fireflies = CreateLayer(
            "MagicAmbient_Fireflies",
            maxFireflies,
            fireflyEmissionRate,
            fireflyLifetime,
            fireflySize,
            fireflySpeed,
            _fireflyMat,
            brightTwinkle: true);

        ParticleSystem motes = null;
        if (spawnMotes)
        {
            motes = CreateLayer(
                "MagicAmbient_Motes",
                maxMotes,
                moteEmissionRate,
                moteLifetime,
                moteSize,
                moteSpeed,
                _moteMat,
                brightTwinkle: false);
        }

        fireflies?.Play(true);
        motes?.Play(true);
    }

    void EnsureMaterials()
    {
        if (_fireflyMat == null)
            _fireflyMat = CreateDotMaterial(colorA);

        if (_moteMat == null)
            _moteMat = CreateDotMaterial(softMoteColor);
    }

    Material CreateDotMaterial(Color hdrColor)
    {
        if (dotMaterialTemplate == null)
        {
            Debug.LogWarning("MagicalAmbientVolume: assign dotMaterialTemplate (MagicalStardust.mat).", this);
            return null;
        }

        var mat = new Material(dotMaterialTemplate);
        StaffQuestVfxUtil.EnsureTransparentParticleMaterial(mat);
        if (mat.HasProperty("_BaseColor"))
            mat.SetColor("_BaseColor", hdrColor);

        ApplyDotTexture(mat);
        return mat;
    }

    Texture2D ResolveDotTexture()
    {
        if (softDotTexture != null)
            return softDotTexture;

        return StaffQuestVfxUtil.GetSoftDotTexture();
    }

    void ApplyDotTexture(Material mat)
    {
        var tex = ResolveDotTexture();
        if (mat == null || tex == null)
            return;

        StaffQuestVfxUtil.BindParticleTexture(mat, tex);
    }

    ParticleSystem CreateLayer(
        string layerName,
        int maxParticles,
        float emissionRate,
        Vector2 lifetimeRange,
        Vector2 sizeRange,
        Vector2 speedRange,
        Material material,
        bool brightTwinkle)
    {
        if (material == null)
            return null;

        var go = new GameObject(layerName);
        go.transform.SetParent(transform, false);
        go.transform.localPosition = volumeOffset;

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.duration = 5f;
        main.loop = true;
        main.prewarm = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(lifetimeRange.x, lifetimeRange.y);
        main.startSpeed = new ParticleSystem.MinMaxCurve(speedRange.x, speedRange.y);
        main.startSize = new ParticleSystem.MinMaxCurve(sizeRange.x, sizeRange.y);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.gravityModifier = 0f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = maxParticles;
        main.playOnAwake = true;

        var startColor = main.startColor;
        startColor.mode = ParticleSystemGradientMode.RandomColor;
        startColor.gradient = BuildStartGradient(brightTwinkle);

        var emission = ps.emission;
        emission.rateOverTime = emissionRate;

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.position = Vector3.zero;
        shape.rotation = Vector3.zero;
        shape.scale = volumeSize;
        shape.randomDirectionAmount = 0.04f;

        var limitVelocity = ps.limitVelocityOverLifetime;
        limitVelocity.enabled = true;
        limitVelocity.drag = velocityDrag;
        limitVelocity.dampen = 0.18f;
        limitVelocity.multiplyDragByParticleSize = true;
        limitVelocity.multiplyDragByParticleVelocity = true;

        var noise = ps.noise;
        noise.enabled = true;
        noise.strength = wanderNoiseStrength;
        noise.frequency = wanderNoiseSpeed;
        noise.scrollSpeed = wanderNoiseSpeed * 0.35f;
        noise.damping = true;
        noise.quality = ParticleSystemNoiseQuality.Low;

        var colorOverLifetime = ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        colorOverLifetime.color = brightTwinkle ? BuildFireflyTwinkleGradient() : BuildSoftMoteGradient();

        var sizeOverLifetime = ps.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, brightTwinkle
            ? AnimationCurve.EaseInOut(0f, 0.55f, 0.5f, 1f)
            : AnimationCurve.EaseInOut(0f, 0.75f, 1f, 0.6f));

        StaffQuestVfxUtil.ConfigureParticleRenderer(ps, material, ResolveDotTexture());

        return ps;
    }

    Gradient BuildStartGradient(bool bright)
    {
        var gradient = new Gradient();
        if (bright)
        {
            gradient.SetKeys(
                new[]
                {
                    new GradientColorKey(colorA, 0f),
                    new GradientColorKey(colorB, 0.5f),
                    new GradientColorKey(colorC, 1f)
                },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
        }
        else
        {
            gradient.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(colorA.r, colorA.g, colorA.b, 1f), 0f),
                    new GradientColorKey(new Color(colorC.r, colorC.g, colorC.b, 1f), 1f)
                },
                new[] { new GradientAlphaKey(0.55f, 0f), new GradientAlphaKey(0.55f, 1f) });
        }

        return gradient;
    }

    Gradient BuildFireflyTwinkleGradient()
    {
        var gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(Color.white, 0f),
                new GradientColorKey(Color.white, 1f)
            },
            new[]
            {
                new GradientAlphaKey(0.35f, 0f),
                new GradientAlphaKey(0.72f, 0.2f),
                new GradientAlphaKey(0.55f, 0.5f),
                new GradientAlphaKey(0.68f, 0.72f),
                new GradientAlphaKey(0.42f, 0.88f),
                new GradientAlphaKey(0.2f, 1f)
            });
        return gradient;
    }

    Gradient BuildSoftMoteGradient()
    {
        var gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(Color.white, 0f),
                new GradientColorKey(Color.white, 1f)
            },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(0.38f, 0.25f),
                new GradientAlphaKey(0.24f, 0.6f),
                new GradientAlphaKey(0f, 1f)
            });
        return gradient;
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.45f, 0.85f, 1f, 0.35f);
        var center = transform.position + volumeOffset;
        Gizmos.DrawWireCube(center, volumeSize);

        Gizmos.color = new Color(0.75f, 0.95f, 1f, 0.12f);
        Gizmos.DrawCube(center, volumeSize);
    }
}
