using UnityEngine;

/// <summary>
/// Per-spell cooldown with glove gem ready signaling (pulse + flicker when off cooldown).
/// </summary>
public class StaffGloveGemCooldown : MonoBehaviour
{
    static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    [Header("Spell")]
    [SerializeField] string spellLabel = "Spell";
    [SerializeField] OVRPlugin.Hand hand = OVRPlugin.Hand.HandRight;

    [Header("Cooldown")]
    [SerializeField] float cooldownSeconds = 10f;

    [Header("Gem")]
    [SerializeField] Renderer gemRenderer;
    [SerializeField] float cooldownEmissionScale = 0.12f;
    [SerializeField] float readyIdleEmissionScale = 1f;
    [SerializeField] float readyPulseEmissionScale = 2.6f;
    [SerializeField] float pulseUpSeconds = 0.35f;
    [SerializeField] float flickerSeconds = 4f;
    [SerializeField] float flickerSpeed = 9f;

    [Header("Ready audio")]
    [SerializeField] AudioClip readyClip;
    [SerializeField] float readyVolume = 0.85f;
    [SerializeField] float readyMinDistance = 0.06f;
    [SerializeField] float readyMaxDistance = 10f;

    enum GemVisualState
    {
        Ready,
        OnCooldown,
        Signaling
    }

    Material _gemMaterial;
    Color _baseEmission;
    float _cooldownEndsAt;
    float _signalEndsAt;
    float _signalStartTime;
    GemVisualState _visualState = GemVisualState.Ready;
    bool _hasBaseEmission;
    Transform _handAudioAnchor;
    AudioSource _readyAudio;

    public bool IsReady => Time.time >= _cooldownEndsAt;
    public float CooldownRemaining => Mathf.Max(0f, _cooldownEndsAt - Time.time);
    public OVRPlugin.Hand Hand => hand;
    public string SpellLabel => spellLabel;

    public string DiagnosticLines
    {
        get
        {
            if (IsReady)
                return _visualState == GemVisualState.Signaling
                    ? $"{spellLabel}: ready (gem signaling)"
                    : $"{spellLabel}: ready";

            return $"{spellLabel}: cooldown {CooldownRemaining:F1}s";
        }
    }

    void Awake()
    {
        ResolveGemRenderer();
        ResolveHandAudioAnchor();
        CacheGemMaterial();
    }

    void Update()
    {
        UpdateGemVisual();
    }

    public void NotifySpellUsed()
    {
        _cooldownEndsAt = Time.time + cooldownSeconds;
        _visualState = GemVisualState.OnCooldown;
        ApplyEmissionScale(cooldownEmissionScale);
    }

    void UpdateGemVisual()
    {
        if (_gemMaterial == null || !_hasBaseEmission)
            return;

        var now = Time.time;

        if (now < _cooldownEndsAt)
        {
            _visualState = GemVisualState.OnCooldown;
            ApplyEmissionScale(cooldownEmissionScale);
            return;
        }

        if (_visualState == GemVisualState.OnCooldown)
            BeginReadySignal(now);

        if (_visualState != GemVisualState.Signaling)
        {
            ApplyEmissionScale(readyIdleEmissionScale);
            return;
        }

        var elapsed = now - _signalStartTime;
        if (elapsed < pulseUpSeconds)
        {
            var t = elapsed / Mathf.Max(pulseUpSeconds, 0.01f);
            ApplyEmissionScale(Mathf.Lerp(cooldownEmissionScale, readyPulseEmissionScale, t));
            return;
        }

        if (now < _signalEndsAt)
        {
            var wave = 0.55f + 0.45f * Mathf.PerlinNoise(now * flickerSpeed, hand == OVRPlugin.Hand.HandLeft ? 0.17f : 0.83f);
            ApplyEmissionScale(readyPulseEmissionScale * wave);
            return;
        }

        _visualState = GemVisualState.Ready;
        ApplyEmissionScale(readyIdleEmissionScale);
    }

    void BeginReadySignal(float now)
    {
        _visualState = GemVisualState.Signaling;
        _signalStartTime = now;
        _signalEndsAt = now + flickerSeconds;
        PlayReadySound();
    }

    void PlayReadySound()
    {
        if (readyClip == null || !EnsureReadyAudio())
            return;

        _readyAudio.PlayOneShot(readyClip, readyVolume);
    }

    bool EnsureReadyAudio()
    {
        if (_readyAudio != null)
            return true;

        ResolveHandAudioAnchor();
        if (_handAudioAnchor == null)
            return false;

        _readyAudio = _handAudioAnchor.GetComponent<AudioSource>();
        if (_readyAudio == null)
            _readyAudio = _handAudioAnchor.gameObject.AddComponent<AudioSource>();

        _readyAudio.playOnAwake = false;
        _readyAudio.spatialBlend = 1f;
        _readyAudio.rolloffMode = AudioRolloffMode.Logarithmic;
        _readyAudio.minDistance = readyMinDistance;
        _readyAudio.maxDistance = readyMaxDistance;
        _readyAudio.dopplerLevel = 0f;
        return true;
    }

    void ResolveHandAudioAnchor()
    {
        if (_handAudioAnchor != null)
            return;

        if (gemRenderer != null)
        {
            _handAudioAnchor = gemRenderer.transform;
            return;
        }

        foreach (var ovrHand in FindObjectsByType<OVRHand>(FindObjectsInactive.Include))
        {
            if (ovrHand.GetHand() != hand)
                continue;

            _handAudioAnchor = ovrHand.transform;
            return;
        }
    }

    void ResolveGemRenderer()
    {
        if (gemRenderer != null)
            return;

        foreach (var ovrHand in FindObjectsByType<OVRHand>(FindObjectsInactive.Include))
        {
            if (ovrHand.GetHand() != hand)
                continue;

            foreach (var renderer in ovrHand.GetComponentsInChildren<Renderer>(true))
            {
                var name = renderer.gameObject.name;
                if (name.Contains("gem", System.StringComparison.OrdinalIgnoreCase))
                {
                    gemRenderer = renderer;
                    return;
                }

                var mat = renderer.sharedMaterial;
                if (mat == null)
                    continue;

                if (hand == OVRPlugin.Hand.HandRight
                    && mat.name.Contains("Saphire", System.StringComparison.OrdinalIgnoreCase))
                {
                    gemRenderer = renderer;
                    return;
                }

                if (hand == OVRPlugin.Hand.HandLeft
                    && mat.name.Contains("gemstone", System.StringComparison.OrdinalIgnoreCase))
                {
                    gemRenderer = renderer;
                    return;
                }
            }
        }
    }

    void CacheGemMaterial()
    {
        if (gemRenderer == null)
            return;

        _gemMaterial = gemRenderer.material;
        _gemMaterial.EnableKeyword("_EMISSION");

        if (!_gemMaterial.HasProperty(EmissionColorId))
            return;

        _baseEmission = _gemMaterial.GetColor(EmissionColorId);
        _hasBaseEmission = true;
        ApplyEmissionScale(readyIdleEmissionScale);
    }

    void ApplyEmissionScale(float scale)
    {
        if (_gemMaterial == null || !_hasBaseEmission)
            return;

        _gemMaterial.SetColor(EmissionColorId, _baseEmission * scale);
    }
}
