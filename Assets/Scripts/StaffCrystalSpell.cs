using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Crystal light stages (only change when an infinity completes):
/// 1 idle (very dim) → 2 infinity alone → 3 infinity + "eclipse…" said while drawing.
/// Ding + burst play only on stage 3 at infinity completion.
/// </summary>
public class StaffCrystalSpell : MonoBehaviour
{
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");
    static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
    static readonly int MainTexId = Shader.PropertyToID("_MainTex");
    static readonly int EmissionMapId = Shader.PropertyToID("_EmissionMap");
    static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");

    struct MaterialPropertySnapshot
    {
        public Color BaseColor;
        public Color EmissionColor;
        public Texture BaseMap;
        public Texture EmissionMap;
        public float Smoothness;
    }

    struct CrystalMaterialSlot
    {
        public Renderer Renderer;
        public int MaterialIndex;
        public Material RuntimeMaterial;
        public Color IdleBase;
        public Color IdleEmission;
        public float TintWeight;
        public bool IsOuterShell;
        public MaterialPropertySnapshot IdleOuterSnapshot;
        public bool HasIdleOuterSnapshot;
    }

    [Header("Crystal")]
    [SerializeField] Renderer crystalInnerRenderer;
    [SerializeField] Renderer crystalOuterRenderer;
    [SerializeField] float outerTintWeight = 1f;
    [SerializeField] Light crystalLight;
    [SerializeField] Transform effectAnchor;

    [Header("Outer shell materials")]
    [Tooltip("Blue outer look for infinity / eclipse summons.")]
    [SerializeField] Material outerBluePreset;
    [Tooltip("Red outer look for astral / spiral-astral summons.")]
    [SerializeField] Material outerRedPreset;
    [SerializeField] bool blendOuterShellMaterials = true;
    [Tooltip("When the outer albedo texture swaps during a fade (0–1 along the transition).")]
    [SerializeField] float outerTextureSwapAt = 0.42f;

    [Header("Stage 1 — idle (very dim)")]
    [SerializeField] float idleLightIntensity = 0.003f;
    [SerializeField] float idleEmissionScale = 0.2f;

    [Header("Optional crystal color presets")]
    [Tooltip("If assigned, the runtime crystal material smoothly lerps toward these preset colors.")]
    [SerializeField] Material infinityCrystalPreset;
    [SerializeField] Material eclipseCrystalPreset;
    [SerializeField] Material spiralCrystalPreset;
    [SerializeField] Material astralCrystalPreset;

    [Header("Tint mode")]
    [Tooltip("When no preset material is assigned, shift idle colors toward spell targets.")]
    [SerializeField] bool tintFromIdleMaterial = true;
    [SerializeField] float summonTintStrength = 0.9f;
    [SerializeField] bool previewTintWhileQueued = true;
    [SerializeField] float queuedPreviewTintStrength = 0.58f;
    [SerializeField] float queuedPreviewFadeSeconds = 0.25f;
    [SerializeField] bool logCrystalSetup;

    [Header("Eclipse tint (blue — infinity + eclipse phrase)")]
    [SerializeField] Color eclipseBaseTint = new(0.68f, 0.58f, 1.42f, 1f);
    [SerializeField] Color eclipseEmissionTint = new(0.42f, 0.72f, 2.15f, 1f);
    [SerializeField] Color eclipseLightTint = new(0.42f, 0.72f, 2.15f, 1f);

    [Header("Astral tint (red — spiral + astro implosion phrase)")]
    [SerializeField] Color astralBaseTint = new(1.35f, 0.45f, 0.24f, 1f);
    [SerializeField] Color astralEmissionTint = new(2.6f, 0.48f, 0.16f, 1f);
    [SerializeField] Color astralLightTint = new(2.6f, 0.48f, 0.16f, 1f);

    [Header("Basic infinity tint (blue)")]
    [SerializeField] Color circleBaseTint = new(0.68f, 0.58f, 1.42f, 1f);
    [SerializeField] Color circleEmissionTint = new(0.42f, 0.72f, 2.15f, 1f);
    [SerializeField] Color circleLightTint = new(0.42f, 0.72f, 2.15f, 1f);

    [Header("Basic spiral tint")]
    [SerializeField] Color spiralBaseTint = new(0.62f, 1.05f, 0.82f, 1f);
    [SerializeField] Color spiralEmissionTint = new(0.38f, 1.05f, 0.72f, 1f);
    [SerializeField] Color spiralLightTint = new(0.55f, 0.95f, 0.82f, 1f);

    [Header("Stage 2 — infinity completed (absolute colors if tint mode off)")]
    [SerializeField] Color circleLightColor = new(0.22f, 0.48f, 1f, 1f);
    [SerializeField] float circleLightIntensity = 0.035f;
    [SerializeField] Color circleBaseColor = new(0.62f, 0.22f, 0.95f, 1f);
    [SerializeField] Color circleEmission = new(0.42f, 0.72f, 2.15f, 1f);

    [Header("Stage 3 — eclipse (absolute colors if tint mode off)")]
    [SerializeField] Color eclipseLightColor = new(0.22f, 0.48f, 1f, 1f);
    [SerializeField] float eclipseLightIntensity = 0.26f;
    [SerializeField] Color eclipseBaseColor = new(0.62f, 0.22f, 0.95f, 1f);
    [SerializeField] Color eclipseEmission = new(7f, 12f, 36f, 1f);

    [Header("Spiral — completed (absolute colors if tint mode off)")]
    [SerializeField] Color spiralLightColor = new(0.35f, 0.95f, 0.72f, 1f);
    [SerializeField] float spiralLightIntensity = 0.035f;
    [SerializeField] Color spiralBaseColor = new(0.28f, 0.55f, 0.42f, 1f);
    [SerializeField] Color spiralEmission = new(0.22f, 0.55f, 0.38f, 1f);

    [Header("Spiral + astral (absolute colors if tint mode off)")]
    [SerializeField] Color astralLightColor = new(1f, 0.24f, 0.08f, 1f);
    [SerializeField] float astralLightIntensity = 0.28f;
    [SerializeField] Color astralBaseColor = new(0.95f, 0.45f, 0.18f, 1f);
    [SerializeField] Color astralEmission = new(36f, 6.5f, 2.2f, 1f);

    [Header("Completion feedback (stage 3 only)")]
    [SerializeField] AudioClip dingClip;
    [SerializeField] float dingVolume = 0.75f;
    [Tooltip("Burst sphere alpha at peak; RGB comes from the active spell emission.")]
    [SerializeField] Color burstColor = new(1f, 1f, 1f, 0.45f);
    [SerializeField] float burstStartScale = 0.04f;
    [SerializeField] float burstEndScale = 0.2f;
    [SerializeField] float burstDuration = 0.55f;

    [Header("Timing")]
    [SerializeField] float fadeInSeconds = 0.4f;
    [SerializeField] float enhancedFadeInSeconds = 0.7f;
    [SerializeField] float holdSeconds = 8f;
    [SerializeField] float fadeOutSeconds = 0.85f;

    [Header("Failed summon")]
    [SerializeField] int cancelFlickerCount = 4;
    [SerializeField] float cancelFlickerUpSeconds = 0.06f;
    [SerializeField] float cancelFlickerDownSeconds = 0.09f;
    [SerializeField] float cancelFlickerIntensityScale = 5f;

    Color _idleLightColor;
    readonly List<CrystalMaterialSlot> _crystalSlots = new();
    AudioSource _audio;
    Coroutine _activeRoutine;
    Coroutine _previewRoutine;
    Coroutine _cancelRoutine;
    string _status = "Stage 1 (dim)";

    public string DiagnosticLines => $"Crystal: {_status}";

    void Awake()
    {
        if (crystalInnerRenderer == null)
            crystalInnerRenderer = FindCrystalRenderer(preferInner: true);

        if (crystalLight == null)
            crystalLight = FindCrystalLight();

        if (effectAnchor == null)
            effectAnchor = crystalLight != null ? crystalLight.transform : crystalInnerRenderer?.transform;

        ResolveCrystalRenderers();
        CacheIdleState();
        EnsureAudio();
        ApplyStage1Idle();
        LogCrystalSetup("Awake");
    }

    void Start()
    {
        if (_crystalSlots.Count == 0)
        {
            ResolveCrystalRenderers();
            CacheIdleState();
            ApplyStage1Idle();
        }
    }

    void ResolveCrystalRenderers()
    {
        _crystalSlots.Clear();

        if (crystalInnerRenderer == null)
            crystalInnerRenderer = FindCrystalRenderer(preferInner: true);
        if (crystalOuterRenderer == null)
            crystalOuterRenderer = FindCrystalRenderer(preferInner: false);

        if (crystalInnerRenderer != null)
        {
            AddRendererSlots(crystalInnerRenderer, 1f);
        }
        else
        {
            foreach (var renderer in GetComponentsInChildren<Renderer>(true))
            {
                if (!IsCrystalCandidate(renderer))
                    continue;

                var score = ScoreCrystalRenderer(renderer, preferInner: true);
                if (score >= 100)
                    AddRendererSlots(renderer, 1f);
            }
        }

        if (crystalOuterRenderer != null && crystalOuterRenderer != crystalInnerRenderer && !ContainsSlotForRenderer(crystalOuterRenderer))
            AddRendererSlots(crystalOuterRenderer, outerTintWeight);
        else if (outerTintWeight > 0f)
        {
            var outer = FindCrystalRenderer(preferInner: false);
            if (outer != null && !ContainsSlotForRenderer(outer))
                AddRendererSlots(outer, outerTintWeight);
        }

        if (_crystalSlots.Count == 0)
            Debug.LogWarning("StaffCrystalSpell: no crystal renderer found under staff.", this);
        else
            LogCrystalSetup("ResolveCrystalRenderers");
    }

    void AddRendererSlots(Renderer renderer, float tintWeight)
    {
        if (renderer == null || tintWeight <= 0f)
            return;

        var sharedMaterials = renderer.sharedMaterials;
        for (var i = 0; i < sharedMaterials.Length; i++)
        {
            if (sharedMaterials[i] == null)
                continue;

            _crystalSlots.Add(new CrystalMaterialSlot
            {
                Renderer = renderer,
                MaterialIndex = i,
                TintWeight = tintWeight,
                IsOuterShell = tintWeight < 0.999f
                    || renderer == crystalOuterRenderer
                    || ContainsIgnoreCase(renderer.gameObject.name, "OuterCrystal")
            });
        }
    }

    bool ContainsSlotForRenderer(Renderer renderer)
    {
        for (var i = 0; i < _crystalSlots.Count; i++)
        {
            if (_crystalSlots[i].Renderer == renderer)
                return true;
        }

        return false;
    }

    void LogCrystalSetup(string phase)
    {
        if (!logCrystalSetup)
            return;

        for (var i = 0; i < _crystalSlots.Count; i++)
        {
            var slot = _crystalSlots[i];
            var materialName = slot.RuntimeMaterial != null ? slot.RuntimeMaterial.name : "(none)";
            Debug.Log(
                $"StaffCrystalSpell [{phase}] slot {i}: {slot.Renderer?.name} mat[{slot.MaterialIndex}]={materialName} idleBase={slot.IdleBase} idleEmission={slot.IdleEmission}",
                slot.Renderer);
        }
    }

    void CacheIdleState()
    {
        for (var i = 0; i < _crystalSlots.Count; i++)
        {
            var slot = _crystalSlots[i];
            if (slot.Renderer == null)
                continue;

            var sharedMaterials = slot.Renderer.sharedMaterials;
            if (slot.MaterialIndex < 0 || slot.MaterialIndex >= sharedMaterials.Length)
                continue;

            var runtimeMaterials = slot.Renderer.materials;
            slot.RuntimeMaterial = new Material(sharedMaterials[slot.MaterialIndex]);
            runtimeMaterials[slot.MaterialIndex] = slot.RuntimeMaterial;
            slot.Renderer.materials = runtimeMaterials;
            EnableEmission(slot.RuntimeMaterial);

            slot.IdleBase = ReadMaterialColor(slot.RuntimeMaterial, BaseColorId, Color.white);
            slot.IdleEmission = ReadMaterialColor(slot.RuntimeMaterial, EmissionColorId, Color.black);
            if (slot.IsOuterShell)
            {
                slot.IdleOuterSnapshot = CaptureMaterialSnapshot(slot.RuntimeMaterial);
                slot.HasIdleOuterSnapshot = true;
            }

            _crystalSlots[i] = slot;
        }

        if (crystalLight != null)
        {
            _idleLightColor = crystalLight.color;
            crystalLight.enabled = true;
        }
    }

    void EnsureAudio()
    {
        if (dingClip == null)
            return;

        var audioHost = crystalLight != null ? crystalLight.gameObject : gameObject;
        _audio = audioHost.GetComponent<AudioSource>();
        if (_audio == null)
            _audio = audioHost.AddComponent<AudioSource>();

        _audio.playOnAwake = false;
        _audio.spatialBlend = 0.65f;
        _audio.volume = 1f;
        _audio.minDistance = 0.08f;
        _audio.maxDistance = 12f;
        _audio.rolloffMode = AudioRolloffMode.Linear;
        _audio.dopplerLevel = 0f;
    }

    void ApplyStage1Idle()
    {
        for (var i = 0; i < _crystalSlots.Count; i++)
        {
            var slot = _crystalSlots[i];
            if (slot.RuntimeMaterial == null)
                continue;

            if (slot.IsOuterShell && slot.HasIdleOuterSnapshot)
                ApplyMaterialSnapshot(slot.RuntimeMaterial, slot.IdleOuterSnapshot, idleEmissionScale);
            else
            {
                SetMaterialColor(slot.RuntimeMaterial, BaseColorId, slot.IdleBase);
                SetMaterialColor(slot.RuntimeMaterial, EmissionColorId, slot.IdleEmission * idleEmissionScale);
            }
        }

        if (crystalLight != null)
        {
            crystalLight.color = _idleLightColor;
            crystalLight.intensity = idleLightIntensity;
        }

        _status = _crystalSlots.Count == 0 ? "No crystal renderer" : "Stage 1 (dim)";
    }

    Renderer FindCrystalRenderer(bool preferInner)
    {
        Renderer best = null;
        var bestScore = int.MinValue;

        foreach (var renderer in GetComponentsInChildren<Renderer>(true))
        {
            if (!IsCrystalCandidate(renderer))
                continue;

            var score = ScoreCrystalRenderer(renderer, preferInner);
            if (score > bestScore)
            {
                bestScore = score;
                best = renderer;
            }
        }

        return bestScore > 0 ? best : null;
    }

    static bool IsCrystalCandidate(Renderer renderer)
    {
        return renderer is MeshRenderer or SkinnedMeshRenderer;
    }

    static int ScoreCrystalRenderer(Renderer renderer, bool preferInner)
    {
        if (renderer == null)
            return 0;

        var score = 0;
        var objectName = renderer.gameObject.name;
        if (ContainsIgnoreCase(objectName, "InnerCrystal") || ContainsIgnoreCase(objectName, "CrystalInner"))
            score += preferInner ? 120 : 10;
        if (ContainsIgnoreCase(objectName, "OuterCrystal"))
            score += preferInner ? 10 : 120;
        if (ContainsIgnoreCase(objectName, "inner") && ContainsIgnoreCase(objectName, "crystal"))
            score += preferInner ? 80 : 5;
        if (ContainsIgnoreCase(objectName, "outer") && ContainsIgnoreCase(objectName, "crystal"))
            score += preferInner ? 5 : 80;

        var material = renderer.sharedMaterial;
        if (material != null)
        {
            var materialName = material.name;
            if (ContainsIgnoreCase(materialName, "gemstoneInner")
                || ContainsIgnoreCase(materialName, "Inntercrystal")
                || ContainsIgnoreCase(materialName, "crystalInner"))
                score += preferInner ? 150 : 8;
            if (ContainsIgnoreCase(materialName, "outer"))
                score += preferInner ? 8 : 130;
        }

        return score;
    }

    static bool ContainsIgnoreCase(string value, string fragment)
    {
        return !string.IsNullOrEmpty(value)
            && !string.IsNullOrEmpty(fragment)
            && value.IndexOf(fragment, System.StringComparison.OrdinalIgnoreCase) >= 0;
    }

    static Color ReadMaterialColor(Material material, int propertyId, Color fallback)
    {
        if (material == null)
            return fallback;

        if (material.HasProperty(propertyId))
            return material.GetColor(propertyId);

        if (propertyId == BaseColorId && material.HasProperty(ColorId))
            return material.GetColor(ColorId);

        return fallback;
    }

    static void EnableEmission(Material material)
    {
        if (material == null)
            return;

        material.EnableKeyword("_EMISSION");
        material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
    }

    Light FindCrystalLight()
    {
        foreach (var t in GetComponentsInChildren<Transform>(true))
        {
            if (t.name != "CrystalLight")
                continue;

            var light = t.GetComponent<Light>();
            if (light != null)
                return light;
        }

        return null;
    }

    /// <summary>Called when eclipse phrase is heard mid-draw.</summary>
    public void NotifyEclipseQueued()
    {
        _status = "Eclipse queued";
        QueuePreviewTint(StaffSummonKind.InfinityEclipse);
    }

    public void NotifyAstralQueued()
    {
        _status = "Astral queued";
        QueuePreviewTint(StaffSummonKind.SpiralAstral);
    }

    public void NotifyDrawingDisarmed()
    {
        if (_previewRoutine != null)
        {
            StopCoroutine(_previewRoutine);
            _previewRoutine = null;
        }

        if (_activeRoutine != null)
            return;

        ApplyStage1Idle();
    }

    /// <summary>Shape/voice mismatch or draw window expired with a queued phrase.</summary>
    public void NotifySpellCancelled()
    {
        if (_previewRoutine != null)
        {
            StopCoroutine(_previewRoutine);
            _previewRoutine = null;
        }

        if (_activeRoutine != null)
            return;

        if (_cancelRoutine != null)
            StopCoroutine(_cancelRoutine);

        _cancelRoutine = StartCoroutine(CancelFlickerRoutine());
    }

    IEnumerator CancelFlickerRoutine()
    {
        _status = "Spell fizzled";
        ApplyStage1Idle();

        if (crystalLight == null)
        {
            _cancelRoutine = null;
            yield break;
        }

        var peakIntensity = Mathf.Max(idleLightIntensity * cancelFlickerIntensityScale, idleLightIntensity + 0.02f);
        for (var i = 0; i < cancelFlickerCount; i++)
        {
            crystalLight.color = _idleLightColor;
            crystalLight.intensity = peakIntensity;
            yield return new WaitForSeconds(cancelFlickerUpSeconds);

            crystalLight.intensity = idleLightIntensity;
            yield return new WaitForSeconds(cancelFlickerDownSeconds);
        }

        crystalLight.color = _idleLightColor;
        crystalLight.intensity = idleLightIntensity;
        ApplyStage1Idle();
        _status = "Stage 1 (dim)";
        _cancelRoutine = null;
    }

    void QueuePreviewTint(StaffSummonKind kind)
    {
        if (!previewTintWhileQueued || _activeRoutine != null)
            return;

        if (_previewRoutine != null)
            StopCoroutine(_previewRoutine);
        _previewRoutine = StartCoroutine(PreviewTintRoutine(kind));
    }

    IEnumerator PreviewTintRoutine(StaffSummonKind kind)
    {
        GetLightTarget(kind, queuedPreviewTintStrength, out var lightColor, out var lightIntensity);
        yield return FadeToKind(kind, queuedPreviewTintStrength, lightColor, lightIntensity, queuedPreviewFadeSeconds);
        _previewRoutine = null;
    }

    public void ActivateSummon(StaffSummonKind kind)
    {
        if (_previewRoutine != null)
        {
            StopCoroutine(_previewRoutine);
            _previewRoutine = null;
        }

        if (_activeRoutine != null)
            StopCoroutine(_activeRoutine);

        _activeRoutine = StartCoroutine(SummonRoutine(kind));
    }

    void PlayCompletionDing()
    {
        if (_audio == null || dingClip == null)
        {
            Debug.LogWarning("StaffCrystalSpell: Ding clip or AudioSource missing.", this);
            return;
        }

        _audio.PlayOneShot(dingClip, dingVolume);
    }

    IEnumerator SummonRoutine(StaffSummonKind kind)
    {
        if (_crystalSlots.Count == 0)
        {
            ResolveCrystalRenderers();
            CacheIdleState();
        }

        var enhanced = kind is StaffSummonKind.InfinityEclipse or StaffSummonKind.SpiralAstral;
        var tintStrength = enhanced ? 1f : summonTintStrength;
        GetLightTarget(kind, tintStrength, out var targetLightColor, out var targetLightIntensity);

        _status = kind switch
        {
            StaffSummonKind.InfinityEclipse => "Stage 3 (eclipse!)",
            StaffSummonKind.SpiralAstral => "Astral implosion!",
            StaffSummonKind.Spiral => "Spiral cast",
            _ => "Stage 2 (infinity)"
        };
#if UNITY_EDITOR
        Debug.Log($"StaffCrystalSpell: summon complete → {kind}", this);
#endif

        if (enhanced)
            PlayCompletionDing();

        yield return FadeToKind(kind, tintStrength, targetLightColor, targetLightIntensity,
            enhanced ? enhancedFadeInSeconds : fadeInSeconds);

        if (holdSeconds > 0f)
            yield return new WaitForSeconds(holdSeconds);

        _status = "Fading to dim";
        yield return FadeToIdle(idleLightIntensity, fadeOutSeconds);

        _activeRoutine = null;
    }

    void GetLightTarget(
        StaffSummonKind kind,
        float tintStrength,
        out Color targetLightColor,
        out float targetLightIntensity)
    {
        tintStrength = Mathf.Clamp01(tintStrength);
        var enhanced = kind is StaffSummonKind.InfinityEclipse or StaffSummonKind.SpiralAstral;

        if (enhanced)
        {
            var spellColor = kind == StaffSummonKind.InfinityEclipse ? eclipseLightColor : astralLightColor;
            var spellIntensity = kind == StaffSummonKind.InfinityEclipse ? eclipseLightIntensity : astralLightIntensity;
            targetLightColor = Color.Lerp(_idleLightColor, spellColor, tintStrength);
            targetLightIntensity = Mathf.Lerp(idleLightIntensity, spellIntensity, tintStrength);
            return;
        }

        targetLightColor = kind switch
        {
            StaffSummonKind.Spiral => spiralLightColor,
            _ => circleLightColor
        };
        targetLightIntensity = kind switch
        {
            StaffSummonKind.Spiral => spiralLightIntensity,
            _ => circleLightIntensity
        };

        if (tintStrength < 0.999f)
        {
            targetLightColor = Color.Lerp(_idleLightColor, targetLightColor, tintStrength);
            targetLightIntensity = Mathf.Lerp(idleLightIntensity, targetLightIntensity, tintStrength);
        }
    }

    void GetSlotTargets(
        StaffSummonKind kind,
        float tintStrength,
        int slotIndex,
        out Color targetBase,
        out Color targetEmission)
    {
        var slot = _crystalSlots[slotIndex];
        var weightedStrength = Mathf.Clamp01(tintStrength * slot.TintWeight);
        GetKindAbsoluteColors(kind, out var absoluteBase, out var absoluteEmission);

        if (TryGetPresetColors(kind, out var presetBase, out var presetEmission))
        {
            targetBase = Color.Lerp(slot.IdleBase, presetBase, weightedStrength);
            targetEmission = Color.Lerp(slot.IdleEmission, presetEmission, weightedStrength);
            return;
        }

        var enhanced = kind is StaffSummonKind.InfinityEclipse or StaffSummonKind.SpiralAstral;
        if (enhanced || !tintFromIdleMaterial)
        {
            targetBase = Color.Lerp(slot.IdleBase, absoluteBase, weightedStrength);
            targetEmission = Color.Lerp(slot.IdleEmission, absoluteEmission, weightedStrength);
            return;
        }

        switch (kind)
        {
            case StaffSummonKind.InfinityEclipse:
                targetBase = ResolveBaseColor(slot.IdleBase, absoluteBase, eclipseBaseTint, weightedStrength);
                targetEmission = ResolveEmissionColor(slot.IdleEmission, absoluteEmission, eclipseEmissionTint, weightedStrength);
                break;
            case StaffSummonKind.Spiral:
                targetBase = ResolveBaseColor(slot.IdleBase, absoluteBase, spiralBaseTint, weightedStrength);
                targetEmission = ResolveEmissionColor(slot.IdleEmission, absoluteEmission, spiralEmissionTint, weightedStrength);
                break;
            case StaffSummonKind.SpiralAstral:
                targetBase = ResolveBaseColor(slot.IdleBase, absoluteBase, astralBaseTint, weightedStrength);
                targetEmission = ResolveEmissionColor(slot.IdleEmission, absoluteEmission, astralEmissionTint, weightedStrength);
                break;
            default:
                targetBase = ResolveBaseColor(slot.IdleBase, absoluteBase, circleBaseTint, weightedStrength);
                targetEmission = ResolveEmissionColor(slot.IdleEmission, absoluteEmission, circleEmissionTint, weightedStrength);
                break;
        }
    }

    void GetKindAbsoluteColors(StaffSummonKind kind, out Color baseColor, out Color emission)
    {
        switch (kind)
        {
            case StaffSummonKind.InfinityEclipse:
                baseColor = eclipseBaseColor;
                emission = eclipseEmission;
                break;
            case StaffSummonKind.Spiral:
                baseColor = spiralBaseColor;
                emission = spiralEmission;
                break;
            case StaffSummonKind.SpiralAstral:
                baseColor = astralBaseColor;
                emission = astralEmission;
                break;
            default:
                baseColor = circleBaseColor;
                emission = circleEmission;
                break;
        }
    }

    bool TryGetPresetColors(StaffSummonKind kind, out Color baseColor, out Color emission)
    {
        var preset = kind switch
        {
            StaffSummonKind.InfinityEclipse => eclipseCrystalPreset,
            StaffSummonKind.SpiralAstral => astralCrystalPreset,
            StaffSummonKind.Spiral => spiralCrystalPreset,
            _ => infinityCrystalPreset
        };

        if (preset == null)
        {
            baseColor = default;
            emission = default;
            return false;
        }

        baseColor = ReadMaterialColor(preset, BaseColorId, Color.white);
        emission = ReadMaterialColor(preset, EmissionColorId, Color.black);
        return true;
    }

    Color ResolveBaseColor(Color idleBase, Color absoluteColor, Color tint, float strength)
    {
        if (!tintFromIdleMaterial)
            return absoluteColor;

        return BlendTint(idleBase, tint, strength);
    }

    Color ResolveEmissionColor(Color idleEmission, Color absoluteEmission, Color tint, float strength)
    {
        if (!tintFromIdleMaterial)
            return absoluteEmission;

        return BlendTint(idleEmission, tint, strength);
    }

    static Color LightColorFromEmission(Color emission)
    {
        var max = Mathf.Max(emission.r, emission.g, emission.b, 0.001f);
        return new Color(emission.r / max, emission.g / max, emission.b / max, 1f);
    }

    static Color BlendTint(Color idle, Color tint, float strength)
    {
        strength = Mathf.Clamp01(strength);
        if (strength <= 0f)
            return idle;

        // Multiply tints cannot turn a blue crystal red when idle channels are near zero.
        // Reinterpret tint as a target hue while preserving idle brightness (HDR-safe).
        var brightness = Mathf.Max(idle.r, idle.g, idle.b, 0.001f);
        var tintPeak = Mathf.Max(tint.r, tint.g, tint.b, 0.001f);
        var shifted = new Color(
            tint.r / tintPeak * brightness,
            tint.g / tintPeak * brightness,
            tint.b / tintPeak * brightness,
            idle.a);
        return Color.Lerp(idle, shifted, strength);
    }

    IEnumerator BurstRoutine(StaffSummonKind kind)
    {
        if (effectAnchor == null)
            yield break;

        GetSlotTargets(kind, summonTintStrength, 0, out _, out var emission);
        var burstRgb = LightColorFromEmission(emission);

        var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.name = kind switch
        {
            StaffSummonKind.SpiralAstral => "AstralBurst",
            _ => "EclipseBurst"
        };
        var collider = go.GetComponent<Collider>();
        if (collider != null)
            Destroy(collider);

        go.transform.SetPositionAndRotation(effectAnchor.position, effectAnchor.rotation);

        var renderer = go.GetComponent<Renderer>();
        var mat = CreateBurstMaterial();
        renderer.material = mat;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;

        var elapsed = 0f;
        var duration = Mathf.Max(burstDuration, 0.05f);
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            var t = elapsed / duration;
            go.transform.localScale = Vector3.one * Mathf.Lerp(burstStartScale, burstEndScale, t);

            var alpha = burstColor.a * (1f - t);
            var c = new Color(burstRgb.r, burstRgb.g, burstRgb.b, alpha);
            mat.color = c;
            if (mat.HasProperty(BaseColorId))
                mat.SetColor(BaseColorId, c);

            yield return null;
        }

        Destroy(go);
        Destroy(mat);
    }

    static Material CreateBurstMaterial()
    {
        var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
            ?? Shader.Find("Sprites/Default");
        var mat = new Material(shader);
        mat.SetFloat("_Surface", 1f);
        mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        mat.SetInt("_ZWrite", 0);
        mat.renderQueue = 3000;
        return mat;
    }

    IEnumerator FadeToKind(StaffSummonKind kind, float tintStrength, Color lightColor, float lightIntensity, float duration)
    {
        if (_crystalSlots.Count == 0 && crystalLight == null)
            yield break;

        var slotCount = _crystalSlots.Count;
        var startBases = new Color[slotCount];
        var startEmissions = new Color[slotCount];
        var targetBases = new Color[slotCount];
        var targetEmissions = new Color[slotCount];
        var outerStartSnapshots = new MaterialPropertySnapshot[slotCount];
        var outerTargetSnapshots = new MaterialPropertySnapshot[slotCount];
        var outerBlendStrengths = new float[slotCount];
        var useOuterBlend = TryGetOuterPreset(kind, out var outerPreset);

        for (var i = 0; i < slotCount; i++)
        {
            var slot = _crystalSlots[i];
            startBases[i] = slot.RuntimeMaterial != null
                ? ReadMaterialColor(slot.RuntimeMaterial, BaseColorId, slot.IdleBase)
                : slot.IdleBase;
            startEmissions[i] = slot.RuntimeMaterial != null
                ? ReadMaterialColor(slot.RuntimeMaterial, EmissionColorId, slot.IdleEmission)
                : slot.IdleEmission;
            GetSlotTargets(kind, tintStrength, i, out targetBases[i], out targetEmissions[i]);

            if (useOuterBlend && slot.IsOuterShell && outerPreset != null)
            {
                outerStartSnapshots[i] = slot.RuntimeMaterial != null
                    ? CaptureMaterialSnapshot(slot.RuntimeMaterial)
                    : slot.IdleOuterSnapshot;
                outerTargetSnapshots[i] = CaptureMaterialSnapshot(outerPreset);
                outerBlendStrengths[i] = Mathf.Clamp01(tintStrength * slot.TintWeight);
            }
        }

        var startLightColor = crystalLight != null ? crystalLight.color : lightColor;
        var startLightIntensity = crystalLight != null ? crystalLight.intensity : lightIntensity;

        var elapsed = 0f;
        duration = Mathf.Max(duration, 0.01f);
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            var t = Mathf.SmoothStep(0f, 1f, elapsed / duration);

            for (var i = 0; i < slotCount; i++)
            {
                var slot = _crystalSlots[i];
                if (slot.RuntimeMaterial == null)
                    continue;

                if (useOuterBlend && slot.IsOuterShell && outerBlendStrengths[i] > 0f)
                {
                    LerpMaterialSnapshot(
                        slot.RuntimeMaterial,
                        outerStartSnapshots[i],
                        outerTargetSnapshots[i],
                        t,
                        outerBlendStrengths[i]);
                    continue;
                }

                SetMaterialColor(slot.RuntimeMaterial, BaseColorId, Color.Lerp(startBases[i], targetBases[i], t));
                SetMaterialColor(slot.RuntimeMaterial, EmissionColorId, Color.Lerp(startEmissions[i], targetEmissions[i], t));
            }

            if (crystalLight != null)
            {
                crystalLight.color = Color.Lerp(startLightColor, lightColor, t);
                crystalLight.intensity = Mathf.Lerp(startLightIntensity, lightIntensity, t);
            }

            yield return null;
        }

        ApplyKindVisual(kind, tintStrength, lightColor, lightIntensity);
    }

    IEnumerator FadeToIdle(float lightIntensity, float duration)
    {
        if (_crystalSlots.Count == 0 && crystalLight == null)
            yield break;

        var slotCount = _crystalSlots.Count;
        var startBases = new Color[slotCount];
        var startEmissions = new Color[slotCount];
        var outerStartSnapshots = new MaterialPropertySnapshot[slotCount];
        var outerTargetSnapshots = new MaterialPropertySnapshot[slotCount];
        var outerBlendStrengths = new float[slotCount];

        for (var i = 0; i < slotCount; i++)
        {
            var slot = _crystalSlots[i];
            startBases[i] = slot.RuntimeMaterial != null
                ? ReadMaterialColor(slot.RuntimeMaterial, BaseColorId, slot.IdleBase)
                : slot.IdleBase;
            startEmissions[i] = slot.RuntimeMaterial != null
                ? ReadMaterialColor(slot.RuntimeMaterial, EmissionColorId, slot.IdleEmission)
                : slot.IdleEmission;

            if (slot.IsOuterShell && slot.HasIdleOuterSnapshot)
            {
                outerStartSnapshots[i] = slot.RuntimeMaterial != null
                    ? CaptureMaterialSnapshot(slot.RuntimeMaterial)
                    : slot.IdleOuterSnapshot;
                outerTargetSnapshots[i] = slot.IdleOuterSnapshot;
                outerBlendStrengths[i] = 1f;
            }
        }

        var startLightColor = crystalLight != null ? crystalLight.color : _idleLightColor;
        var startLightIntensity = crystalLight != null ? crystalLight.intensity : lightIntensity;

        var elapsed = 0f;
        duration = Mathf.Max(duration, 0.01f);
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            var t = Mathf.SmoothStep(0f, 1f, elapsed / duration);

            for (var i = 0; i < slotCount; i++)
            {
                var slot = _crystalSlots[i];
                if (slot.RuntimeMaterial == null)
                    continue;

                if (slot.IsOuterShell && outerBlendStrengths[i] > 0f)
                {
                    LerpMaterialSnapshot(
                        slot.RuntimeMaterial,
                        outerStartSnapshots[i],
                        outerTargetSnapshots[i],
                        t,
                        outerBlendStrengths[i],
                        idleEmissionScale);
                    continue;
                }

                SetMaterialColor(slot.RuntimeMaterial, BaseColorId, Color.Lerp(startBases[i], slot.IdleBase, t));
                SetMaterialColor(
                    slot.RuntimeMaterial,
                    EmissionColorId,
                    Color.Lerp(startEmissions[i], slot.IdleEmission * idleEmissionScale, t));
            }

            if (crystalLight != null)
            {
                crystalLight.color = Color.Lerp(startLightColor, _idleLightColor, t);
                crystalLight.intensity = Mathf.Lerp(startLightIntensity, lightIntensity, t);
            }

            yield return null;
        }

        ApplyStage1Idle();
    }

    void ApplyKindVisual(StaffSummonKind kind, float tintStrength, Color lightColor, float lightIntensity)
    {
        TryGetOuterPreset(kind, out var outerPreset);

        for (var i = 0; i < _crystalSlots.Count; i++)
        {
            var slot = _crystalSlots[i];
            if (slot.RuntimeMaterial == null)
                continue;

            if (outerPreset != null && slot.IsOuterShell)
            {
                var strength = Mathf.Clamp01(tintStrength * slot.TintWeight);
                LerpMaterialSnapshot(
                    slot.RuntimeMaterial,
                    slot.IdleOuterSnapshot,
                    CaptureMaterialSnapshot(outerPreset),
                    1f,
                    strength);
                continue;
            }

            GetSlotTargets(kind, tintStrength, i, out var baseColor, out var emission);
            SetMaterialColor(slot.RuntimeMaterial, BaseColorId, baseColor);
            SetMaterialColor(slot.RuntimeMaterial, EmissionColorId, emission);
        }

        if (crystalLight != null)
        {
            crystalLight.color = lightColor;
            crystalLight.intensity = lightIntensity;
        }
    }

    bool TryGetOuterPreset(StaffSummonKind kind, out Material preset)
    {
        if (!blendOuterShellMaterials)
        {
            preset = null;
            return false;
        }

        preset = kind switch
        {
            StaffSummonKind.InfinityEclipse => outerBluePreset,
            StaffSummonKind.SpiralAstral => outerRedPreset,
            StaffSummonKind.Infinity => outerBluePreset,
            _ => null
        };
        return preset != null;
    }

    static MaterialPropertySnapshot CaptureMaterialSnapshot(Material material)
    {
        var snapshot = new MaterialPropertySnapshot
        {
            BaseColor = ReadMaterialColor(material, BaseColorId, Color.white),
            EmissionColor = ReadMaterialColor(material, EmissionColorId, Color.black),
            Smoothness = material != null && material.HasProperty(SmoothnessId)
                ? material.GetFloat(SmoothnessId)
                : 0.5f
        };

        if (material == null)
            return snapshot;

        if (material.HasProperty(BaseMapId))
            snapshot.BaseMap = material.GetTexture(BaseMapId);
        else if (material.HasProperty(MainTexId))
            snapshot.BaseMap = material.GetTexture(MainTexId);

        if (material.HasProperty(EmissionMapId))
            snapshot.EmissionMap = material.GetTexture(EmissionMapId);

        return snapshot;
    }

    void LerpMaterialSnapshot(
        Material material,
        MaterialPropertySnapshot from,
        MaterialPropertySnapshot to,
        float t,
        float strength,
        float emissionScale = 1f)
    {
        if (material == null)
            return;

        strength = Mathf.Clamp01(strength);
        var blend = Mathf.Clamp01(t * strength);
        var baseColor = Color.Lerp(from.BaseColor, to.BaseColor, blend);
        var emission = Color.Lerp(from.EmissionColor, to.EmissionColor, blend) * emissionScale;

        SetMaterialColor(material, BaseColorId, baseColor);
        SetMaterialColor(material, EmissionColorId, emission);

        if (material.HasProperty(SmoothnessId))
            material.SetFloat(SmoothnessId, Mathf.Lerp(from.Smoothness, to.Smoothness, blend));

        var swapAt = Mathf.Clamp01(outerTextureSwapAt);
        var useTargetMaps = blend >= swapAt;

        var baseMap = useTargetMaps ? to.BaseMap ?? from.BaseMap : from.BaseMap ?? to.BaseMap;
        if (baseMap != null)
        {
            if (material.HasProperty(BaseMapId))
                material.SetTexture(BaseMapId, baseMap);
            if (material.HasProperty(MainTexId))
                material.SetTexture(MainTexId, baseMap);
        }

        var emissionMap = useTargetMaps ? to.EmissionMap ?? from.EmissionMap : from.EmissionMap ?? to.EmissionMap;
        if (emissionMap != null && material.HasProperty(EmissionMapId))
            material.SetTexture(EmissionMapId, emissionMap);

        EnableEmission(material);
    }

    void ApplyMaterialSnapshot(Material material, MaterialPropertySnapshot snapshot, float emissionScale)
    {
        if (material == null)
            return;

        SetMaterialColor(material, BaseColorId, snapshot.BaseColor);
        SetMaterialColor(material, EmissionColorId, snapshot.EmissionColor * emissionScale);

        if (material.HasProperty(SmoothnessId))
            material.SetFloat(SmoothnessId, snapshot.Smoothness);

        if (snapshot.BaseMap != null)
        {
            if (material.HasProperty(BaseMapId))
                material.SetTexture(BaseMapId, snapshot.BaseMap);
            if (material.HasProperty(MainTexId))
                material.SetTexture(MainTexId, snapshot.BaseMap);
        }

        if (snapshot.EmissionMap != null && material.HasProperty(EmissionMapId))
            material.SetTexture(EmissionMapId, snapshot.EmissionMap);

        EnableEmission(material);
    }

    static void SetMaterialColor(Material material, int propertyId, Color color)
    {
        if (material == null)
            return;

        if (propertyId == BaseColorId)
        {
            if (material.HasProperty(BaseColorId))
                material.SetColor(BaseColorId, color);
            if (material.HasProperty(ColorId))
                material.SetColor(ColorId, color);
            return;
        }

        if (propertyId == EmissionColorId)
        {
            if (material.HasProperty(EmissionColorId))
                material.SetColor(EmissionColorId, color);
            EnableEmission(material);
            return;
        }

        if (material.HasProperty(propertyId))
            material.SetColor(propertyId, color);
    }
}
