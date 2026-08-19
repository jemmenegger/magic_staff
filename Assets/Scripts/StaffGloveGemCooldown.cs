using UnityEngine;

/// <summary>
/// Per-spell cooldown with glove gem ready signaling (pulse + flicker when off cooldown).
/// Also flashes the gem when the voice phrase is heard while drawing.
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
    [SerializeField] float readyIdleEmissionScale = 1.35f;
    [SerializeField] float readyPulseEmissionScale = 4.5f;
    [SerializeField] float pulseUpSeconds = 0.35f;
    [SerializeField] float flickerSeconds = 4f;
    [SerializeField] float flickerSpeed = 9f;

    [Header("Queue feedback (voice heard while drawing)")]
    [SerializeField] bool signalWhenQueued = true;
    [SerializeField] float queuedPulseEmissionScale = 5.2f;
    [SerializeField] float queuedPulseSeconds = 0.75f;

    [Header("Ready audio")]
    [SerializeField] AudioClip readyClip;
    [SerializeField] AudioClip queuedClip;
    [SerializeField] float readyVolume = 0.85f;
    [SerializeField] float queuedVolume = 0.72f;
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
    float _queuePulseStartTime;
    float _queuePulseEndsAt;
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

    void Start()
    {
        if (!_hasBaseEmission)
        {
            ResolveGemRenderer();
            ResolveHandAudioAnchor();
            CacheGemMaterial();
        }
    }

    void Update()
    {
        if (!_hasBaseEmission)
            TryLateResolve();

        UpdateGemVisual();
    }

    public void NotifySpellUsed()
    {
        _queuePulseEndsAt = 0f;
        _cooldownEndsAt = Time.time + cooldownSeconds;
        _visualState = GemVisualState.OnCooldown;
        ApplyEmissionScale(cooldownEmissionScale);
    }

    public void NotifySpellQueued()
    {
        if (!signalWhenQueued)
            return;

        if (!_hasBaseEmission)
            TryLateResolve();

        if (!_hasBaseEmission)
            return;

        _queuePulseStartTime = Time.time;
        _queuePulseEndsAt = Time.time + queuedPulseSeconds;
        PlayQueuedSound();
    }

    void TryLateResolve()
    {
        ResolveGemRenderer();
        ResolveHandAudioAnchor();
        CacheGemMaterial();
    }

    void UpdateGemVisual()
    {
        if (_gemMaterial == null || !_hasBaseEmission)
            return;

        var now = Time.time;

        if (now < _queuePulseEndsAt)
        {
            var elapsed = now - _queuePulseStartTime;
            var t = elapsed / Mathf.Max(queuedPulseSeconds, 0.01f);
            var pulse = Mathf.Sin(t * Mathf.PI);
            var low = now < _cooldownEndsAt ? cooldownEmissionScale : readyIdleEmissionScale;
            ApplyEmissionScale(Mathf.Lerp(low, queuedPulseEmissionScale, pulse));
            return;
        }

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

        var signalElapsed = now - _signalStartTime;
        if (signalElapsed < pulseUpSeconds)
        {
            var t = signalElapsed / Mathf.Max(pulseUpSeconds, 0.01f);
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

    void PlayQueuedSound()
    {
        var clip = queuedClip != null ? queuedClip : readyClip;
        if (clip == null || !EnsureReadyAudio())
            return;

        _readyAudio.PlayOneShot(clip, queuedVolume);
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

        Renderer best = null;
        var bestScore = 0;

        foreach (var ovrHand in FindObjectsByType<OVRHand>(FindObjectsInactive.Include))
        {
            if (ovrHand.GetHand() != hand)
                continue;

            foreach (var renderer in ovrHand.GetComponentsInChildren<Renderer>(true))
            {
                var score = ScoreGemRenderer(renderer, hand);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = renderer;
                }
            }
        }

        if (bestScore > 0)
            gemRenderer = best;
    }

    static int ScoreGemRenderer(Renderer renderer, OVRPlugin.Hand hand)
    {
        if (renderer == null)
            return 0;

        var score = 0;
        var objectName = renderer.gameObject.name;

        if (ContainsIgnoreCase(objectName, "GemstoneOuter") || ContainsIgnoreCase(objectName, "OuterCrystal"))
            score -= 120;
        if (ContainsIgnoreCase(objectName, "InnerCrystal") || ContainsIgnoreCase(objectName, "CrystalInner"))
            score += 90;
        if (ContainsIgnoreCase(objectName, "inner") && ContainsIgnoreCase(objectName, "crystal"))
            score += 70;
        if (ContainsIgnoreCase(objectName, "gem") && !ContainsIgnoreCase(objectName, "outer"))
            score += 35;

        var material = renderer.sharedMaterial;
        if (material != null)
        {
            var materialName = material.name;
            if (ContainsIgnoreCase(materialName, "Saphire"))
                score += hand == OVRPlugin.Hand.HandRight ? 220 : 0;
            if (ContainsIgnoreCase(materialName, "ruby"))
                score += hand == OVRPlugin.Hand.HandLeft ? 220 : 0;
            if (ContainsIgnoreCase(materialName, "gemstoneInner"))
                score += 180;
            if (ContainsIgnoreCase(materialName, "gemstone") && !ContainsIgnoreCase(materialName, "Outer"))
                score += hand == OVRPlugin.Hand.HandLeft ? 140 : 40;
            if (ContainsIgnoreCase(materialName, "leather"))
                score -= 150;
        }

        if (renderer is SkinnedMeshRenderer)
            score += 10;

        return score;
    }

    static bool ContainsIgnoreCase(string value, string fragment)
    {
        return !string.IsNullOrEmpty(value)
            && !string.IsNullOrEmpty(fragment)
            && value.IndexOf(fragment, System.StringComparison.OrdinalIgnoreCase) >= 0;
    }

    void CacheGemMaterial()
    {
        if (gemRenderer == null)
            return;

        _gemMaterial = gemRenderer.material;
        _gemMaterial.EnableKeyword("_EMISSION");
        _gemMaterial.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;

        if (!_gemMaterial.HasProperty(EmissionColorId))
            return;

        _baseEmission = _gemMaterial.GetColor(EmissionColorId);
        if (_baseEmission.maxColorComponent <= 0.001f)
            _baseEmission = Color.white;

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
