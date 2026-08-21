using UnityEngine;

/// <summary>
/// Brightens the scene fog volume mesh when the narrator speaks.
/// Does not touch RenderSettings distance fog.
/// </summary>
[RequireComponent(typeof(Renderer))]
public class NarratorLevelFogReactive : MonoBehaviour
{
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");
    static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    [SerializeField] NarratorAudioLevel audioLevel;
    [SerializeField] Renderer fogRenderer;

    [Header("Fog volume")]
    [Tooltip("When alpha is zero, idle color is captured from the renderer material.")]
    [SerializeField] Color idleColor;
    [SerializeField] Color speakColor = new(1.55f, 1.42f, 2.05f, 1f);
    [SerializeField] Color speakEmission = new(0.85f, 0.78f, 1.35f, 1f);
    [SerializeField] float speakBrightnessMul = 1.85f;
    [SerializeField] float speakBoostFloor = 0.35f;

    Material _fogMaterial;
    Color _capturedIdleColor;
    Color _capturedIdleEmission;
    bool _initialized;

    void Awake()
    {
        audioLevel ??= FindAnyObjectByType<NarratorAudioLevel>();
        fogRenderer ??= GetComponent<Renderer>();
    }

    void Start()
    {
        CaptureIdleState();
    }

    void OnDestroy()
    {
        if (_fogMaterial != null)
            Destroy(_fogMaterial);
    }

    void LateUpdate()
    {
        if (!_initialized)
            CaptureIdleState();

        var level = audioLevel != null ? audioLevel.Level : 0f;
        if (audioLevel != null && audioLevel.IsSpeaking)
            level = Mathf.Max(level, speakBoostFloor);

        ApplyFogVolume(level);
    }

    void CaptureIdleState()
    {
        if (fogRenderer == null)
            return;

        _fogMaterial = fogRenderer.material;
        _capturedIdleColor = _fogMaterial.HasProperty(BaseColorId)
            ? _fogMaterial.GetColor(BaseColorId)
            : _fogMaterial.color;
        _capturedIdleEmission = _fogMaterial.HasProperty(EmissionColorId)
            ? _fogMaterial.GetColor(EmissionColorId)
            : Color.black;

        _initialized = _fogMaterial != null;
    }

    void ApplyFogVolume(float level)
    {
        if (_fogMaterial == null)
            return;

        var baseIdle = idleColor.a > 0.001f ? idleColor : _capturedIdleColor;
        var brightIdle = baseIdle * speakBrightnessMul;
        brightIdle.a = Mathf.Max(baseIdle.a, speakColor.a);

        var color = Color.Lerp(baseIdle, brightIdle, level);
        if (level > 0.001f)
            color = Color.Lerp(color, speakColor, level);

        color.r = Mathf.Max(color.r, baseIdle.r);
        color.g = Mathf.Max(color.g, baseIdle.g);
        color.b = Mathf.Max(color.b, baseIdle.b);
        color.a = Mathf.Lerp(baseIdle.a, Mathf.Max(speakColor.a, baseIdle.a), level);

        if (_fogMaterial.HasProperty(BaseColorId))
            _fogMaterial.SetColor(BaseColorId, color);
        else
            _fogMaterial.color = color;

        if (_fogMaterial.HasProperty(ColorId))
            _fogMaterial.SetColor(ColorId, color);

        if (!_fogMaterial.HasProperty(EmissionColorId))
            return;

        var emission = Color.Lerp(_capturedIdleEmission, speakEmission, level);
        _fogMaterial.SetColor(EmissionColorId, emission);
        if (level > 0.02f)
            _fogMaterial.EnableKeyword("_EMISSION");
        else if (_capturedIdleEmission.maxColorComponent <= 0.001f)
            _fogMaterial.DisableKeyword("_EMISSION");
    }
}
