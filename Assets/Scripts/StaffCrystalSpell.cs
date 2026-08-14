using System.Collections;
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

    [Header("Crystal")]
    [SerializeField] Renderer crystalInnerRenderer;
    [SerializeField] Light crystalLight;
    [SerializeField] Transform effectAnchor;

    [Header("Stage 1 — idle (very dim)")]
    [SerializeField] float idleLightIntensity = 0.003f;
    [SerializeField] float idleEmissionScale = 0.2f;

    [Header("Stage 2 — infinity completed (no eclipse phrase)")]
    [SerializeField] Color circleLightColor = new(0.26f, 0.88f, 0.79f, 1f);
    [SerializeField] float circleLightIntensity = 0.035f;
    [SerializeField] Color circleBaseColor = new(0.55f, 0.32f, 0.28f, 1f);
    [SerializeField] Color circleEmission = new(0.45f, 0.22f, 0.18f, 1f);

    [Header("Stage 3 — infinity + eclipse phrase during draw")]
    [SerializeField] Color eclipseLightColor = new(1f, 0.82f, 0.45f, 1f);
    [SerializeField] float eclipseLightIntensity = 0.12f;
    [SerializeField] Color eclipseBaseColor = new(0.95f, 0.45f, 0.18f, 1f);
    [SerializeField] Color eclipseEmission = new(1.2f, 0.65f, 0.2f, 1f);

    [Header("Spiral — completed (no astral phrase)")]
    [SerializeField] Color spiralLightColor = new(0.35f, 0.95f, 0.72f, 1f);
    [SerializeField] float spiralLightIntensity = 0.035f;
    [SerializeField] Color spiralBaseColor = new(0.28f, 0.55f, 0.42f, 1f);
    [SerializeField] Color spiralEmission = new(0.22f, 0.55f, 0.38f, 1f);

    [Header("Spiral + astral implosion during draw")]
    [SerializeField] Color astralLightColor = new(0.85f, 0.45f, 1f, 1f);
    [SerializeField] float astralLightIntensity = 0.12f;
    [SerializeField] Color astralBaseColor = new(0.62f, 0.22f, 0.95f, 1f);
    [SerializeField] Color astralEmission = new(0.95f, 0.35f, 1.35f, 1f);

    [Header("Completion feedback (stage 3 only)")]
    [SerializeField] AudioClip dingClip;
    [SerializeField] float dingVolume = 1f;
    [SerializeField] Color burstColor = new(1f, 0.78f, 0.35f, 0.45f);
    [SerializeField] float burstStartScale = 0.04f;
    [SerializeField] float burstEndScale = 0.2f;
    [SerializeField] float burstDuration = 0.55f;

    [Header("Timing")]
    [SerializeField] float fadeInSeconds = 0.4f;
    [SerializeField] float holdSeconds = 8f;
    [SerializeField] float fadeOutSeconds = 0.85f;

    Color _idleBase;
    Color _idleEmission;
    Color _idleLightColor;
    Material _runtimeMaterial;
    AudioSource _audio;
    Coroutine _activeRoutine;
    Coroutine _burstRoutine;
    string _status = "Stage 1 (dim)";

    public string DiagnosticLines => $"Crystal: {_status}";

    void Awake()
    {
        if (crystalInnerRenderer == null)
            crystalInnerRenderer = FindCrystalInner();

        if (crystalLight == null)
            crystalLight = FindCrystalLight();

        if (effectAnchor == null)
            effectAnchor = crystalLight != null ? crystalLight.transform : crystalInnerRenderer?.transform;

        CacheIdleState();
        EnsureAudio();
        ApplyStage1Idle();
    }

    void CacheIdleState()
    {
        if (crystalInnerRenderer != null)
        {
            _runtimeMaterial = crystalInnerRenderer.material;
            _idleBase = _runtimeMaterial.HasProperty(BaseColorId)
                ? _runtimeMaterial.GetColor(BaseColorId)
                : _runtimeMaterial.color;
            _idleEmission = _runtimeMaterial.HasProperty(EmissionColorId)
                ? _runtimeMaterial.GetColor(EmissionColorId)
                : Color.black;
            _runtimeMaterial.EnableKeyword("_EMISSION");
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
        if (_runtimeMaterial != null)
        {
            if (_runtimeMaterial.HasProperty(BaseColorId))
                _runtimeMaterial.SetColor(BaseColorId, _idleBase);
            if (_runtimeMaterial.HasProperty(EmissionColorId))
                _runtimeMaterial.SetColor(EmissionColorId, _idleEmission * idleEmissionScale);
        }

        if (crystalLight != null)
        {
            crystalLight.color = _idleLightColor;
            crystalLight.intensity = idleLightIntensity;
        }

        _status = "Stage 1 (dim)";
    }

    Renderer FindCrystalInner()
    {
        foreach (var r in GetComponentsInChildren<Renderer>(true))
        {
            if (r.gameObject.name == "CrystalInner")
                return r;
        }

        return null;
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

    /// <summary>Called when eclipse phrase is heard mid-draw — no light or sound yet.</summary>
    public void NotifyEclipseQueued()
    {
        _status = "Eclipse queued";
    }

    public void NotifyAstralQueued()
    {
        _status = "Astral queued";
    }

    public void ActivateSummon(StaffSummonKind kind)
    {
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
        if (_runtimeMaterial == null && crystalInnerRenderer != null)
            _runtimeMaterial = crystalInnerRenderer.material;

        var enhanced = kind is StaffSummonKind.InfinityEclipse or StaffSummonKind.SpiralAstral;
        GetVisualTargets(kind, out var targetBase, out var targetEmission, out var targetLightColor, out var targetLightIntensity);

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
        {
            PlayCompletionDing();
            if (_burstRoutine != null)
                StopCoroutine(_burstRoutine);
            _burstRoutine = StartCoroutine(BurstRoutine());
        }

        yield return FadeTo(targetBase, targetEmission, targetLightColor, targetLightIntensity, fadeInSeconds);

        if (holdSeconds > 0f)
            yield return new WaitForSeconds(holdSeconds);

        _status = "Fading to dim";
        yield return FadeTo(_idleBase, _idleEmission * idleEmissionScale, _idleLightColor, idleLightIntensity, fadeOutSeconds);

        ApplyStage1Idle();
        _activeRoutine = null;
    }

    void GetVisualTargets(
        StaffSummonKind kind,
        out Color targetBase,
        out Color targetEmission,
        out Color targetLightColor,
        out float targetLightIntensity)
    {
        switch (kind)
        {
            case StaffSummonKind.InfinityEclipse:
                targetBase = eclipseBaseColor;
                targetEmission = eclipseEmission;
                targetLightColor = eclipseLightColor;
                targetLightIntensity = eclipseLightIntensity;
                break;
            case StaffSummonKind.Spiral:
                targetBase = spiralBaseColor;
                targetEmission = spiralEmission;
                targetLightColor = spiralLightColor;
                targetLightIntensity = spiralLightIntensity;
                break;
            case StaffSummonKind.SpiralAstral:
                targetBase = astralBaseColor;
                targetEmission = astralEmission;
                targetLightColor = astralLightColor;
                targetLightIntensity = astralLightIntensity;
                break;
            default:
                targetBase = circleBaseColor;
                targetEmission = circleEmission;
                targetLightColor = circleLightColor;
                targetLightIntensity = circleLightIntensity;
                break;
        }
    }

    IEnumerator BurstRoutine()
    {
        if (effectAnchor == null)
            yield break;

        var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.name = "EclipseBurst";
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
            var c = new Color(burstColor.r, burstColor.g, burstColor.b, alpha);
            mat.color = c;
            if (mat.HasProperty(BaseColorId))
                mat.SetColor(BaseColorId, c);

            yield return null;
        }

        Destroy(go);
        Destroy(mat);
        _burstRoutine = null;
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

    IEnumerator FadeTo(Color baseColor, Color emission, Color lightColor, float lightIntensity, float duration)
    {
        if (_runtimeMaterial == null && crystalLight == null)
            yield break;

        var startBase = _runtimeMaterial != null && _runtimeMaterial.HasProperty(BaseColorId)
            ? _runtimeMaterial.GetColor(BaseColorId)
            : baseColor;
        var startEmission = _runtimeMaterial != null && _runtimeMaterial.HasProperty(EmissionColorId)
            ? _runtimeMaterial.GetColor(EmissionColorId)
            : emission;
        var startLightColor = crystalLight != null ? crystalLight.color : lightColor;
        var startLightIntensity = crystalLight != null ? crystalLight.intensity : lightIntensity;

        var elapsed = 0f;
        duration = Mathf.Max(duration, 0.01f);
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            var t = Mathf.SmoothStep(0f, 1f, elapsed / duration);

            if (_runtimeMaterial != null)
            {
                if (_runtimeMaterial.HasProperty(BaseColorId))
                    _runtimeMaterial.SetColor(BaseColorId, Color.Lerp(startBase, baseColor, t));
                if (_runtimeMaterial.HasProperty(EmissionColorId))
                    _runtimeMaterial.SetColor(EmissionColorId, Color.Lerp(startEmission, emission, t));
            }

            if (crystalLight != null)
            {
                crystalLight.color = Color.Lerp(startLightColor, lightColor, t);
                crystalLight.intensity = Mathf.Lerp(startLightIntensity, lightIntensity, t);
            }

            yield return null;
        }

        ApplyVisual(baseColor, emission, lightColor, lightIntensity);
    }

    void ApplyVisual(Color baseColor, Color emission, Color lightColor, float lightIntensity)
    {
        if (_runtimeMaterial != null)
        {
            if (_runtimeMaterial.HasProperty(BaseColorId))
                _runtimeMaterial.SetColor(BaseColorId, baseColor);
            if (_runtimeMaterial.HasProperty(EmissionColorId))
                _runtimeMaterial.SetColor(EmissionColorId, emission);
        }

        if (crystalLight != null)
        {
            crystalLight.color = lightColor;
            crystalLight.intensity = lightIntensity;
        }
    }
}
