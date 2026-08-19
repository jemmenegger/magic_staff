using UnityEngine;

/// <summary>
/// Loops ambient bed audio and applies draw-window FX (echo + light distortion).
/// </summary>
public class StaffAmbientAudio : MonoBehaviour
{
    [SerializeField] AudioClip ambientClip;
    [SerializeField] [Range(0f, 1f)] float volume = 0.1f;

    [Header("Draw window FX")]
    [SerializeField] float effectBlendSeconds = 0.45f;
    [Tooltip("Ambient bed volume multiplier while the draw window is open.")]
    [SerializeField] float drawVolumeBoost = 2.2f;
    [SerializeField] [Range(0f, 1f)] float drawDistortion = 0.32f;
    [SerializeField] float drawEchoDelayMs = 340f;
    [SerializeField] [Range(0f, 1f)] float drawEchoDecay = 0.38f;
    [SerializeField] [Range(0f, 1f)] float drawEchoWetMix = 0.48f;
    [SerializeField] float drawLowPassHz = 2400f;
    [SerializeField] [Range(0.5f, 1f)] float drawPitch = 0.88f;

    const float NormalLowPassHz = 22000f;

    AudioSource _source;
    AudioDistortionFilter _distortion;
    AudioEchoFilter _echo;
    AudioLowPassFilter _lowPass;
    float _effectBlend;

    void Awake()
    {
        if (ambientClip == null)
            return;

        _source = gameObject.AddComponent<AudioSource>();
        _source.clip = ambientClip;
        _source.loop = true;
        _source.volume = volume;
        _source.spatialBlend = 0f;
        _source.playOnAwake = true;
        _source.priority = 128;
        _source.Play();

        _distortion = gameObject.AddComponent<AudioDistortionFilter>();
        _echo = gameObject.AddComponent<AudioEchoFilter>();
        _lowPass = gameObject.AddComponent<AudioLowPassFilter>();

        _distortion.distortionLevel = 0f;
        _echo.delay = drawEchoDelayMs;
        _echo.decayRatio = drawEchoDecay;
        _echo.dryMix = 1f;
        _echo.wetMix = 0f;
        _lowPass.cutoffFrequency = NormalLowPassHz;
        _lowPass.lowpassResonanceQ = 1f;
    }

    void Update()
    {
        if (_source == null)
            return;

        var target = SpellDrawSlowMotion.IsActive ? 1f : 0f;
        var step = effectBlendSeconds <= 1e-4f
            ? 1f
            : Time.unscaledDeltaTime / effectBlendSeconds;
        _effectBlend = Mathf.MoveTowards(_effectBlend, target, step);
        ApplyDrawEffects(_effectBlend);
    }

    void ApplyDrawEffects(float blend)
    {
        if (_distortion != null)
            _distortion.distortionLevel = drawDistortion * blend;

        if (_echo != null)
        {
            _echo.dryMix = Mathf.Lerp(1f, 0.72f, blend);
            _echo.wetMix = drawEchoWetMix * blend;
        }

        if (_lowPass != null)
            _lowPass.cutoffFrequency = Mathf.Lerp(NormalLowPassHz, drawLowPassHz, blend);

        if (_source != null)
        {
            _source.pitch = Mathf.Lerp(1f, drawPitch, blend);
            _source.volume = Mathf.Lerp(volume, volume * drawVolumeBoost, blend);
        }
    }

    public float DrawWindowDistortion => drawDistortion;
    public float DrawWindowEchoDelayMs => drawEchoDelayMs;
    public float DrawWindowEchoDecay => drawEchoDecay;
    public float DrawWindowEchoWetMix => drawEchoWetMix;
    public float DrawWindowLowPassHz => drawLowPassHz;
    public float DrawWindowPitch => drawPitch;
}
