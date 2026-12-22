using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Voice-armed magic stroke from the crystal tip. One slim trail + light sparkles.
/// </summary>
[DefaultExecutionOrder(250)]
public class StaffSpellDrawer : MonoBehaviour
{
    struct TrailPoint
    {
        public Vector3 Position;
        public float Time;
    }

    [Header("Pen")]
    [SerializeField] Transform penTip;
    [SerializeField] float minPointSpacing = 0.004f;

    [Header("Magic line")]
    [SerializeField] float trailLifetime = 4.5f;
    [SerializeField] float minVertexDistance = 0.002f;
    [SerializeField] float lineWidth = 0.025f;
    [SerializeField] Material trailMaterial;
    [SerializeField] float trailAlpha = 0.38f;
    [SerializeField] bool requireVoiceArm = true;

    [Header("Sparkles")]
    [SerializeField] float sparkleChance = 0.22f;
    [SerializeField] int sparkleMaxParticles = 20;
    [SerializeField] float sparkleSize = 0.006f;

    [Header("Infinity detection")]
    [SerializeField] int minInfinityPoints = 20;
    [SerializeField] float minInfinityLobeRadius = 0.03f;
    [SerializeField] float maxInfinityLobeRadius = 0.62f;
    [SerializeField] float minInfinityLobeSweep = 275f;

    [Header("Spiral detection")]
    [SerializeField] int minSpiralPoints = 24;
    [SerializeField] float minSpiralTurns = 1.95f;
    [SerializeField] float maxSpiralTurns = 3.6f;
    [SerializeField] float minSpiralShrink = 0.22f;
    [SerializeField] float minSpiralOuterRadius = 0.05f;
    [SerializeField] float maxSpiralOuterRadius = 0.5f;

    [SerializeField] float recognizeCooldown = 1.5f;
    [SerializeField] float shapeCheckInterval = 0.12f;

    [Header("Draw slow motion")]
    [Tooltip("Enemy walk + leg animation scale while the draw window is open.")]
    [SerializeField] float enemySlowScale = 0.28f;

    [Header("Crystal summon")]
    [SerializeField] StaffCrystalSpell crystalSpell;
    [SerializeField] StaffMarkerProjectile markerProjectile;
    [SerializeField] StaffGloveGemCooldown eclipseCooldown;
    [SerializeField] StaffGloveGemCooldown astralCooldown;

    [System.Flags]
    enum SpellCheck
    {
        None = 0,
        EclipseVoice = 1,
        EclipseShape = 2,
        AstralVoice = 4,
        AstralShape = 8,
        Eclipse = EclipseVoice | EclipseShape,
        Astral = AstralVoice | AstralShape
    }

    enum TrailDrawState
    {
        Default,
        InfinityEclipse,
        SpiralAstral
    }

    [Header("Spell pairing")]
    [Tooltip("After shape OR spell name, time allowed to complete the other criterion.")]
    [SerializeField] float comboWindowSeconds = 6.67f;

    [Header("Audio")]
    [SerializeField] AudioClip drawingLoopClip;
    [SerializeField] AudioClip cancelClip;
    [SerializeField] float drawingVolume = 0.15f;
    [SerializeField] float cancelVolume = 1f;
    [SerializeField] float drawingFadeSeconds = 0.35f;

    readonly List<TrailPoint> _points = new();
    readonly List<Vector3> _detectScratch = new();
    readonly List<Vector2> _projectedScratch = new();
    readonly Dictionary<TrailDrawState, Gradient> _lineGradients = new();
    TrailRenderer _trail;
    ParticleSystem _sparkles;
    Material _lineMaterial;
    Material _sparkleMaterial;
    AudioSource _drawingAudio;
    Coroutine _drawingFadeRoutine;
    float _lastRecognizeTime = -999f;
    float _armedUntil;
    float _voiceDeadline;
    bool _allowedRecognitionGrace;
    SpellCheck _checks;
    TrailDrawState _trailDrawState = TrailDrawState.Default;
    bool _drawingLoopActive;
    bool _emitting;
    bool _trailBaseConfigured;
    bool _trailSessionActive;
    bool _trailWarmedUp;
    TrailDrawState _appliedGradientState = (TrailDrawState)(-1);
    float _nextShapeCheckTime;
    int _castingTraceLayer;

    public bool IsDrawingArmed => !requireVoiceArm || Time.time < _armedUntil;
    public bool HasActiveDrawingSession => _trailSessionActive && IsDrawingArmed;
    void Awake()
    {
        if (penTip == null)
            penTip = FindPenTip();

        crystalSpell ??= GetComponent<StaffCrystalSpell>();
        markerProjectile ??= GetComponent<StaffMarkerProjectile>();
        ResolveCooldownReferences();
        _castingTraceLayer = LayerMask.NameToLayer(StaffCastingTraceRenderer.TraceLayerName);

        BuildVisuals();
        CacheLineGradients();
        WarmupDrawingSystems();
        SetEmitting(false);
    }

    void ResolveCooldownReferences()
    {
        if (eclipseCooldown != null && astralCooldown != null)
            return;

        foreach (var cooldown in GetComponents<StaffGloveGemCooldown>())
        {
            if (eclipseCooldown == null && SpellLabelMatches(cooldown.SpellLabel, "eclipse"))
                eclipseCooldown = cooldown;
            else if (astralCooldown == null && SpellLabelMatches(cooldown.SpellLabel, "astral"))
                astralCooldown = cooldown;
        }

        if (eclipseCooldown != null && astralCooldown != null)
            return;

        foreach (var cooldown in GetComponents<StaffGloveGemCooldown>())
        {
            if (eclipseCooldown == null && cooldown.Hand == OVRPlugin.Hand.HandRight)
                eclipseCooldown = cooldown;
            else if (astralCooldown == null && cooldown.Hand == OVRPlugin.Hand.HandLeft)
                astralCooldown = cooldown;
        }
    }

    static bool SpellLabelMatches(string label, string token)
    {
        return !string.IsNullOrWhiteSpace(label)
            && label.IndexOf(token, System.StringComparison.OrdinalIgnoreCase) >= 0;
    }

    public void ArmDrawing(float seconds)
    {
        if (WaveDirector.Instance?.IsTutorialInputLocked == true)
            return;

        if (IsDrawingArmed)
        {
            ExtendComboWindow(seconds);
            return;
        }

        ClearComboState();
        _armedUntil = Time.time + seconds;
        _voiceDeadline = Time.time + seconds * 0.5f;
        StaffTrialTelemetry.BeginRitual();
        BeginTrailSession();
    }

    void ExtendComboWindow(float seconds)
    {
        var until = Time.time + seconds;
        _armedUntil = Mathf.Max(_armedUntil, until);
    }

    public void AllowPendingSpellRecognition()
    {
        if (!HasActiveDrawingSession || _allowedRecognitionGrace || Time.time >= _voiceDeadline)
            return;

        // Give the recognizer time to finish speech that began before the deadline.
        _allowedRecognitionGrace = true;
        _voiceDeadline = Mathf.Min(_armedUntil, _voiceDeadline + 1.5f);
    }

    public void NotifyEclipseVoice()
    {
        if (!HasActiveDrawingSession || WaveDirector.Instance?.IsTutorialInputLocked == true)
            return;

        if (eclipseCooldown != null && !eclipseCooldown.IsReady)
            return;
        if (CancelIfVoiceDeadlineExpired())
            return;

        _trailDrawState = TrailDrawState.InfinityEclipse;
        crystalSpell?.NotifyEclipseQueued();
        eclipseCooldown?.NotifySpellQueued();
        ApplyTrailSessionLook(_trailDrawState);
        RecordCheck(SpellCheck.EclipseVoice);
    }

    public void NotifyAstralVoice()
    {
        if (!HasActiveDrawingSession || WaveDirector.Instance?.IsTutorialInputLocked == true)
            return;

        if (astralCooldown != null && !astralCooldown.IsReady)
            return;
        if (CancelIfVoiceDeadlineExpired())
            return;

        _trailDrawState = TrailDrawState.SpiralAstral;
        crystalSpell?.NotifyAstralQueued();
        astralCooldown?.NotifySpellQueued();
        ApplyTrailSessionLook(_trailDrawState);
        RecordCheck(SpellCheck.AstralVoice);
    }

    void BeginTrailSession()
    {
        SetEmitting(false);
        ClearVisuals();
        _appliedGradientState = (TrailDrawState)(-1);
        ApplyTrailSessionLook(_trailDrawState);
        SetEmitting(true);
        _trailSessionActive = true;

        StartDrawingLoop();
        SpellDrawSlowMotion.SetActive(true, enemySlowScale);
        SetDrawingFocus(true);
    }

    void LateUpdate()
    {
        if (penTip == null)
            return;

        if (CancelIfVoiceDeadlineExpired())
            return;

        if (!IsDrawingArmed)
        {
            if (_trailSessionActive)
                CancelFailedSummon("Drawing window expired");
            return;
        }

        RecordPoint(penTip.position);
        CullOldPoints();

        if (Time.time >= _nextShapeCheckTime)
        {
            _nextShapeCheckTime = Time.time + shapeCheckInterval;
            TryRecognizeShape();
        }
    }

    static (Color primary, Color accent, Color hdr) ColorsForState(TrailDrawState state, float alpha)
    {
        return state switch
        {
            TrailDrawState.InfinityEclipse => (
                new Color(0.12f, 0.28f, 0.95f, alpha),
                new Color(0.05f, 0.12f, 0.72f, alpha),
                new Color(0.7f, 1.5f, 4.8f, 1f)),
            TrailDrawState.SpiralAstral => (
                new Color(1f, 0.26f, 0.16f, alpha),
                new Color(0.86f, 0.11f, 0.08f, alpha),
                new Color(2.2f, 0.43f, 0.28f, 1f)),
            _ => (
                new Color(1f, 1f, 1f, alpha),
                new Color(0.88f, 0.9f, 0.95f, alpha),
                new Color(2.2f, 2.2f, 2.4f, 1f))
        };
    }

    void RecordPoint(Vector3 world)
    {
        if (_points.Count > 0 && Vector3.Distance(_points[^1].Position, world) < minPointSpacing)
            return;

        _points.Add(new TrailPoint { Position = world, Time = Time.time });

        if (_emitting)
            EmitDrawingSparkle(_sparkles);
    }

    public float DrawingPointSpacing => minPointSpacing;

    public void EmitDrawingSparkle(ParticleSystem particles)
    {
        if (particles != null && Random.value < sparkleChance)
            particles.Emit(1);
    }

    void CullOldPoints()
    {
        var cutoff = Time.time - trailLifetime;
        var removeCount = 0;
        while (removeCount < _points.Count && _points[removeCount].Time < cutoff)
            removeCount++;

        if (removeCount > 0)
            _points.RemoveRange(0, removeCount);
    }

    void TryRecognizeShape()
    {
        if (Time.time - _lastRecognizeTime < recognizeCooldown)
            return;

        // Match a recent suffix so an earlier stroke or a wrong symbol cannot block the next gesture.
        int minimumPoints = Mathf.Min(minInfinityPoints, minSpiralPoints);
        if (_points.Count < minimumPoints)
            return;

        SpellCheck first = _trailDrawState == TrailDrawState.SpiralAstral ? SpellCheck.AstralShape : SpellCheck.EclipseShape;
        SpellCheck second = first == SpellCheck.EclipseShape ? SpellCheck.AstralShape : SpellCheck.EclipseShape;
        float nextStartTime = float.PositiveInfinity;
        for (int start = _points.Count - minimumPoints; start >= 0; start--)
        {
            if (HasCheck(first | second))
                return;
            if (start != 0 && _points[start].Time > nextStartTime)
                continue;

            nextStartTime = _points[start].Time - 0.16f;
            _detectScratch.Clear();
            for (int i = start; i < _points.Count; i++)
                _detectScratch.Add(_points[i].Position);

            if (CheckGesture(first) || CheckGesture(second))
                return;
        }
    }

    bool CheckGesture(SpellCheck check)
    {
        if (HasCheck(check))
            return false;

        bool recognized = check == SpellCheck.EclipseShape ? DetectInfinity() : DetectSpiral();
        return recognized && RecordCheck(check);
    }

    bool HasCheck(SpellCheck check) => (_checks & check) == check;

    bool CancelIfVoiceDeadlineExpired()
    {
        if (!_trailSessionActive || !requireVoiceArm || Time.time < _voiceDeadline ||
            (_checks & (SpellCheck.EclipseVoice | SpellCheck.AstralVoice)) != SpellCheck.None)
            return false;

        CancelFailedSummon("No spell name recognized in the first half of the drawing window");
        return true;
    }

    bool RecordCheck(SpellCheck check)
    {
        if (HasCheck(check))
            return false;

        _checks |= check;
        var kind = check is SpellCheck.EclipseVoice or SpellCheck.EclipseShape
            ? StaffSummonKind.InfinityEclipse : StaffSummonKind.SpiralAstral;
        StaffTrialTelemetry.RitualInput(kind, check is SpellCheck.EclipseVoice or SpellCheck.AstralVoice);
        if (HasCheck(SpellCheck.Eclipse))
        {
            FinishCombo(StaffSummonKind.InfinityEclipse);
            return true;
        }
        if (HasCheck(SpellCheck.Astral))
        {
            FinishCombo(StaffSummonKind.SpiralAstral);
            return true;
        }

        ExtendComboWindow(comboWindowSeconds);
        return false;
    }

    public event System.Action<StaffSummonKind> ComboCompleted;

    void FinishCombo(StaffSummonKind kind)
    {
        StopDrawingLoop();
        CompleteSummon(kind);
        StaffTrialTelemetry.EndRitual(crystalSpell != null ? "succeeded" : "interrupted",
            crystalSpell != null ? "ritual_released" : "crystal_unavailable", kind);
        _lastRecognizeTime = Time.time;
        ClearComboState();
        ComboCompleted?.Invoke(kind);
    }

    void ClearComboState()
    {
        _checks = SpellCheck.None;
        _armedUntil = 0f;
        _voiceDeadline = 0f;
        _allowedRecognitionGrace = false;
        _trailDrawState = TrailDrawState.Default;
        _points.Clear();
        if (_trailSessionActive || _emitting)
            EndTrailSession();
        else
            SetEmitting(false);
        ApplyTrailSessionLook(_trailDrawState);
    }

    public void CancelForTutorialNarration()
    {
        if (_trailSessionActive)
            CancelFailedSummon("Listening to the Head Wizard", interrupted: true);
    }

    void CancelFailedSummon(string reason, bool interrupted = false)
    {
        StaffTrialTelemetry.EndRitual(interrupted ? "interrupted" : "failed", reason);
        PlayCancelSound();
        if (_drawingLoopActive)
            StopDrawingLoop();
        crystalSpell?.NotifySpellCancelled();
        ClearComboState();
        _lastRecognizeTime = Time.time;
#if UNITY_EDITOR
        Debug.Log($"StaffSpellDrawer: summon cancelled — {reason}", this);
#endif
    }

    void CompleteSummon(StaffSummonKind kind)
    {
        if (crystalSpell == null)
        {
            Debug.LogWarning("StaffSpellDrawer: no StaffCrystalSpell assigned.", this);
            return;
        }

        crystalSpell.ActivateSummon(kind);
        markerProjectile?.Fire(kind);

        switch (kind)
        {
            case StaffSummonKind.InfinityEclipse:
                eclipseCooldown?.NotifySpellUsed();
                break;
            case StaffSummonKind.SpiralAstral:
                astralCooldown?.NotifySpellUsed();
                break;
        }
    }

    void BuildVisuals()
    {
        if (penTip == null)
            return;

        _lineMaterial = trailMaterial != null
            ? new Material(trailMaterial)
            : CreateFallbackMaterial();
        StaffQuestVfxUtil.EnsureTransparentParticleMaterial(_lineMaterial);

        _sparkleMaterial = new Material(_lineMaterial);
        StaffQuestVfxUtil.EnsureTransparentParticleMaterial(_sparkleMaterial);
        StaffQuestVfxUtil.BindSoftDotTexture(_sparkleMaterial);

        var root = new GameObject("SpellMagicLine");
        root.transform.SetParent(penTip, false);

        _trail = CreateTrail(root.transform, _lineMaterial);
        _sparkles = CreateSparkles(root.transform, _sparkleMaterial);
        ApplyTrailSessionLook(_trailDrawState);
    }

    public (TrailRenderer trail, ParticleSystem sparkles) CreateSpectralDrawing(Transform tip, float scale)
    {
        if (_lineMaterial == null || _sparkleMaterial == null)
            return default;

        var trail = CreateTrail(tip, _lineMaterial);
        var sparkles = CreateSparkles(tip, _sparkleMaterial);
        trail.widthMultiplier = lineWidth * scale;
        trail.minVertexDistance = minVertexDistance * scale;
        trail.colorGradient = BuildLineGradient(TrailDrawState.Default, trailAlpha);
        ApplySparkleLook(sparkles, TrailDrawState.Default);
        var main = sparkles.main;
        main.startSize = sparkleSize * scale;
        StaffQuestVfxUtil.TintSpectral(tip.gameObject);
        return (trail, sparkles);
    }

    void CacheLineGradients()
    {
        _lineGradients.Clear();
        foreach (TrailDrawState state in System.Enum.GetValues(typeof(TrailDrawState)))
            _lineGradients[state] = BuildLineGradient(state, trailAlpha);
    }

    void WarmupDrawingSystems()
    {
        StaffQuestVfxUtil.GetSoftDotTexture();
        EnsureDrawingAudio();
        PreloadDrawingClips();

        if (_trail == null || _trailSessionActive || _emitting || _trailWarmedUp)
            return;

        _trail.emitting = true;
        _trail.emitting = false;
        _trailWarmedUp = true;

        if (_sparkles != null)
        {
            _sparkles.Emit(1);
            _sparkles.Clear(true);
        }
    }

    void PreloadDrawingClips()
    {
        PreloadClip(drawingLoopClip);
        PreloadClip(cancelClip);
    }

    static void PreloadClip(AudioClip clip)
    {
        if (clip != null && clip.loadState != AudioDataLoadState.Loaded)
            clip.LoadAudioData();
    }

    void EndTrailSession()
    {
        _trailSessionActive = false;
        _appliedGradientState = (TrailDrawState)(-1);
        SetEmitting(false);
        ClearVisuals();
        SpellDrawSlowMotion.SetActive(false);
        SetDrawingFocus(false);
    }

    void SetDrawingFocus(bool active)
    {
        if (_castingTraceLayer < 0 || StaffLightningPostFX.Instance == null)
            return;

        bool focused = StaffLightningPostFX.Instance.SetDrawingFocus(active);
        int layer = focused ? _castingTraceLayer : 0;
        if (_trail != null)
            _trail.gameObject.layer = layer;
        if (_sparkles != null)
            _sparkles.gameObject.layer = layer;
    }

    void OnDisable()
    {
        if (_trailSessionActive)
            ClearComboState();
        if (_drawingFadeRoutine != null)
            StopCoroutine(_drawingFadeRoutine);
        _drawingFadeRoutine = null;
        _drawingLoopActive = false;
        _drawingAudio?.Stop();
    }

    TrailRenderer CreateTrail(Transform parent, Material lineMaterial)
    {
        var go = new GameObject("MagicLine");
        go.transform.SetParent(parent, false);

        var trail = go.AddComponent<TrailRenderer>();
        trail.autodestruct = false;
        trail.emitting = false;
        trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        trail.receiveShadows = false;
        trail.numCapVertices = 4;
        trail.numCornerVertices = 4;
        trail.alignment = LineAlignment.View;
        trail.textureMode = LineTextureMode.Stretch;
        trail.sharedMaterial = lineMaterial;
        trail.widthCurve = AnimationCurve.Constant(0f, 1f, 1f);
        trail.time = trailLifetime;
        trail.minVertexDistance = minVertexDistance;
        return trail;
    }

    ParticleSystem CreateSparkles(Transform parent, Material sparkleMaterial)
    {
        var go = new GameObject("MagicLineSparkles");
        go.transform.SetParent(parent, false);

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.duration = 5f;
        main.loop = true;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = 0.45f;
        main.startSpeed = 0f;
        main.startSize = sparkleSize;
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.gravityModifier = 0f;
        main.maxParticles = sparkleMaxParticles;
        main.playOnAwake = false;

        var emission = ps.emission;
        emission.rateOverTime = 0f;

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.002f;

        var colorOverLifetime = ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        var fade = new Gradient();
        fade.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.75f, 0.9f, 1f), 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.7f, 0.15f), new GradientAlphaKey(0f, 1f) });
        colorOverLifetime.color = fade;

        var renderer = go.GetComponent<ParticleSystemRenderer>();
        StaffQuestVfxUtil.ConfigureParticleRenderer(ps, sparkleMaterial);

        return ps;
    }

    void ApplyTrailSessionLook(TrailDrawState state)
    {
        if (_trail == null)
            return;

        ApplyTrailBaseSettings();
        _trail.widthMultiplier = lineWidth;
        if (_lineGradients.TryGetValue(state, out var gradient) && _appliedGradientState != state)
        {
            _trail.colorGradient = gradient;
            _appliedGradientState = state;
        }

        ApplyTrailHintTint(state);
    }

    void ApplyTrailHintTint(TrailDrawState state)
    {
        SetMaterialTint(state);
        if (_sparkleMaterial != null)
            SetHdrColor(_sparkleMaterial, ColorsForState(state, trailAlpha).hdr);
        ApplySparkleLook(state);
    }

    void ApplySparkleLook(TrailDrawState state)
    {
        if (_sparkles == null)
            return;

        ApplySparkleLook(_sparkles, state);
    }

    void ApplySparkleLook(ParticleSystem particles, TrailDrawState state)
    {
        var main = particles.main;
        main.startLifetime = Mathf.Min(0.55f, trailLifetime * 0.12f);
        main.startSize = sparkleSize;
        main.maxParticles = sparkleMaxParticles;

        var sparkleColors = ColorsForState(state, 1f);
        var colorOverLifetime = particles.colorOverLifetime;
        colorOverLifetime.enabled = true;
        var fade = new Gradient();
        fade.SetKeys(
            new[]
            {
                new GradientColorKey(sparkleColors.primary, 0f),
                new GradientColorKey(sparkleColors.accent, 1f)
            },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(0.7f, 0.15f),
                new GradientAlphaKey(0f, 1f)
            });
        colorOverLifetime.color = fade;
    }

    void ApplyTrailBaseSettings()
    {
        if (_trail == null || _trailBaseConfigured)
            return;

        _trail.time = trailLifetime;
        _trail.minVertexDistance = minVertexDistance;
        _trailBaseConfigured = true;
    }

    static Gradient BuildLineGradient(TrailDrawState state, float alpha)
    {
        var (primary, accent, _) = ColorsForState(state, alpha);

        var gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(primary, 0f),
                new GradientColorKey(Color.Lerp(primary, accent, 0.5f), 0.45f),
                new GradientColorKey(accent, 1f)
            },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(primary.a * 0.75f, 0.06f),
                new GradientAlphaKey(primary.a, 0.35f),
                new GradientAlphaKey(primary.a, 1f)
            });
        return gradient;
    }

    void SetMaterialTint(TrailDrawState state)
    {
        if (_lineMaterial == null)
            return;

        SetHdrColor(_lineMaterial, ColorsForState(state, trailAlpha).hdr);
    }

    void SetEmitting(bool active)
    {
        _emitting = active;

        if (_trail != null)
            _trail.emitting = active;

        if (_sparkles == null)
            return;

        if (active)
        {
            if (!_sparkles.isPlaying)
                _sparkles.Play();
        }
        else
        {
            _sparkles.Stop(false, ParticleSystemStopBehavior.StopEmitting);
        }
    }

    void ClearVisuals()
    {
        _trail?.Clear();
        _sparkles?.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
    }

    Transform FindPenTip()
    {
        foreach (var t in GetComponentsInChildren<Transform>(true))
        {
            if (t.name is "CrystalTip" or "StaffTop")
                return t;
        }

        return transform;
    }

    static void SetHdrColor(Material material, Color hdr)
    {
        StaffQuestVfxUtil.EnsureTransparentParticleMaterial(material);
        if (material.HasProperty("_BaseColor"))
            material.SetColor("_BaseColor", hdr);
        else if (material.HasProperty("_Color"))
            material.SetColor("_Color", hdr);
    }

    static Material CreateFallbackMaterial()
    {
        var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
            ?? Shader.Find("Sprites/Default");
        var mat = new Material(shader);
        StaffQuestVfxUtil.EnsureTransparentParticleMaterial(mat);
        SetHdrColor(mat, new Color(1.6f, 2.2f, 3f, 1f));
        StaffQuestVfxUtil.BindSoftDotTexture(mat);
        return mat;
    }

    void EnsureDrawingAudio()
    {
        if (penTip == null)
            penTip = FindPenTip();

        var host = penTip != null ? penTip.gameObject : gameObject;
        if (_drawingAudio != null && _drawingAudio.gameObject != host)
        {
            Destroy(_drawingAudio);
            _drawingAudio = null;
        }

        if (_drawingAudio != null)
            return;

        _drawingAudio = host.GetComponent<AudioSource>();
        if (_drawingAudio == null)
            _drawingAudio = host.AddComponent<AudioSource>();

        _drawingAudio.playOnAwake = false;
        _drawingAudio.loop = true;
        _drawingAudio.spatialBlend = 1f;
        _drawingAudio.minDistance = 0.06f;
        _drawingAudio.maxDistance = 10f;
        _drawingAudio.rolloffMode = AudioRolloffMode.Logarithmic;
        _drawingAudio.dopplerLevel = 0f;
    }

    void StartDrawingLoop()
    {
        if (drawingLoopClip == null)
            return;

        EnsureDrawingAudio();
        if (_drawingFadeRoutine != null)
        {
            StopCoroutine(_drawingFadeRoutine);
            _drawingFadeRoutine = null;
        }

        if (!_drawingAudio.isPlaying || _drawingAudio.clip != drawingLoopClip)
        {
            _drawingAudio.clip = drawingLoopClip;
            _drawingAudio.volume = 0f;
            _drawingAudio.Play();
        }

        _drawingLoopActive = true;
        _drawingFadeRoutine = StartCoroutine(FadeDrawingLoop(drawingVolume));
    }

    void StopDrawingLoop()
    {
        if (!_drawingLoopActive || _drawingAudio == null)
            return;

        if (_drawingFadeRoutine != null)
        {
            StopCoroutine(_drawingFadeRoutine);
            _drawingFadeRoutine = null;
        }

        _drawingLoopActive = false;
        _drawingFadeRoutine = StartCoroutine(FadeDrawingLoop(0f, stopSource: true));
    }

    void PlayCancelSound()
    {
        if (cancelClip == null)
            return;

        PreloadClip(cancelClip);
        StopDrawingLoop();

        var position = penTip != null ? penTip.position : transform.position;
        StaffSpatialSfxPool.TryPlay(
            cancelClip,
            position,
            cancelVolume,
            0.4f,
            16f,
            new Vector2(0.98f, 1.02f),
            StaffSpatialSfxPool.Category.General,
            spatialize: true,
            spread: 22f);
    }

    IEnumerator FadeDrawingLoop(float targetVolume, bool stopSource = false)
    {
        var startVolume = _drawingAudio != null ? _drawingAudio.volume : 0f;
        var duration = Mathf.Max(drawingFadeSeconds, 0.01f);
        var elapsed = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            if (_drawingAudio != null)
                _drawingAudio.volume = Mathf.Lerp(startVolume, targetVolume, elapsed / duration);
            yield return null;
        }

        if (_drawingAudio != null)
        {
            _drawingAudio.volume = targetVolume;
            if (stopSource && targetVolume <= 0f)
                _drawingAudio.Stop();
        }

        _drawingFadeRoutine = null;
    }

    bool DetectInfinity()
    {
        if (_detectScratch.Count < minInfinityPoints)
            return false;

        // The long axis of a figure eight separates the two lobes even if the ends don't meet.
        var first = FurthestPoint(_detectScratch[0]);
        var last = FurthestPoint(first);
        var span = last - first;
        if (span.sqrMagnitude < Mathf.Pow(minInfinityLobeRadius * 2f, 2f))
            return false;

        var axis = span.normalized;
        var center = (first + last) * 0.5f;
        var crossAxis = Vector3.zero;
        foreach (var point in _detectScratch)
        {
            var cross = Vector3.ProjectOnPlane(point - center, axis);
            if (cross.sqrMagnitude > crossAxis.sqrMagnitude)
                crossAxis = cross;
        }
        if (crossAxis.sqrMagnitude < 0.0001f)
            return false;

        ProjectStroke(center, axis, crossAxis.normalized);
        int start = 0;
        int previousWinding = 0;
        bool rightLobe = _projectedScratch[0].x >= 0f;
        for (int i = 1; i <= _projectedScratch.Count; i++)
        {
            if (i < _projectedScratch.Count && (_projectedScratch[i].x >= 0f) == rightLobe)
                continue;

            int winding = InfinityLobeWinding(start, i);
            if (winding != 0 && winding == -previousWinding)
                return true;

            previousWinding = winding;
            start = i;
            rightLobe = !rightLobe;
        }
        return false;
    }

    Vector3 FurthestPoint(Vector3 origin)
    {
        var result = origin;
        float distance = 0f;
        foreach (var point in _detectScratch)
        {
            float candidate = (point - origin).sqrMagnitude;
            if (candidate > distance)
            {
                distance = candidate;
                result = point;
            }
        }
        return result;
    }

    int InfinityLobeWinding(int start, int end)
    {
        if (end - start < 6)
            return 0;

        var min = _projectedScratch[start];
        var max = min;
        for (int i = start + 1; i < end; i++)
        {
            min = Vector2.Min(min, _projectedScratch[i]);
            max = Vector2.Max(max, _projectedScratch[i]);
        }

        var extent = max - min;
        float radius = extent.x * 0.5f;
        if (radius < minInfinityLobeRadius || radius > maxInfinityLobeRadius || extent.y < extent.x * 0.18f)
            return 0;

        float sweep = PlanarSweep(_projectedScratch, start, end, (min + max) * 0.5f);
        return Mathf.Abs(sweep) >= minInfinityLobeSweep ? (sweep > 0f ? 1 : -1) : 0;
    }

    bool DetectSpiral()
    {
        int count = _detectScratch.Count;
        if (count < minSpiralPoints)
            return false;

        var center = Vector3.zero;
        foreach (var point in _detectScratch)
            center += point;
        center /= count;

        var normal = ComputePlaneNormal(_detectScratch, center);
        if (normal.sqrMagnitude < 1e-6f)
            return false;

        BuildPlaneBasis(normal.normalized, out var axisU, out var axisV);
        ProjectStroke(center, axisU, axisV);
        float turns = Mathf.Abs(PlanarSweep(_projectedScratch, 0, count, Vector2.zero)) / 360f;
        if (turns < minSpiralTurns || turns > maxSpiralTurns)
            return false;

        int sampleCount = Mathf.Max(2, count / 7);
        float startRadius = AveragePlanarRadius(_projectedScratch, 0, sampleCount);
        float endRadius = AveragePlanarRadius(_projectedScratch, count - sampleCount, sampleCount);
        if (startRadius < minSpiralOuterRadius * 0.65f || startRadius > maxSpiralOuterRadius * 1.1f)
            return false;

        float shrink = (startRadius - endRadius) / Mathf.Max(startRadius, 1e-4f);
        return shrink >= minSpiralShrink && RadiusTrendsInward(_projectedScratch);
    }

    void ProjectStroke(Vector3 center, Vector3 axisU, Vector3 axisV)
    {
        _projectedScratch.Clear();
        foreach (var point in _detectScratch)
        {
            var local = point - center;
            _projectedScratch.Add(new Vector2(Vector3.Dot(local, axisU), Vector3.Dot(local, axisV)));
        }
    }

    static float PlanarSweep(List<Vector2> points, int start, int end, Vector2 center)
    {
        float total = 0f;
        var last = points[start] - center;
        float previous = Mathf.Atan2(last.y, last.x) * Mathf.Rad2Deg;
        for (int i = start + 1; i < end; i++)
        {
            var point = points[i] - center;
            float current = Mathf.Atan2(point.y, point.x) * Mathf.Rad2Deg;
            total += Mathf.DeltaAngle(previous, current);
            previous = current;
        }
        return total;
    }

    static float AveragePlanarRadius(List<Vector2> points, int start, int count)
    {
        var end = Mathf.Min(start + count, points.Count);
        var sum = 0f;
        for (var i = start; i < end; i++)
            sum += points[i].magnitude;
        return sum / Mathf.Max(end - start, 1);
    }

    static bool RadiusTrendsInward(List<Vector2> points)
    {
        var bucketCount = 4;
        var bucketSize = points.Count / bucketCount;
        if (bucketSize < 2)
            return true;

        var previous = AveragePlanarRadius(points, 0, bucketSize);
        var decreases = 0;
        for (var bucket = 1; bucket < bucketCount; bucket++)
        {
            var start = bucket * bucketSize;
            if (start >= points.Count)
                break;

            var radius = AveragePlanarRadius(points, start, bucketSize);
            if (radius < previous * 0.98f)
                decreases++;
            previous = radius;
        }

        return decreases >= bucketCount - 2;
    }

    static void BuildPlaneBasis(Vector3 normal, out Vector3 axisU, out Vector3 axisV)
    {
        axisU = Vector3.Cross(normal, Vector3.up);
        if (axisU.sqrMagnitude < 1e-4f)
            axisU = Vector3.Cross(normal, Vector3.right);
        axisU.Normalize();
        axisV = Vector3.Cross(normal, axisU);
    }

    static Vector3 ComputePlaneNormal(List<Vector3> points, Vector3 center)
    {
        var n = Vector3.zero;
        for (var i = 0; i < points.Count; i++)
        {
            var a = points[i] - center;
            var b = points[(i + 1) % points.Count] - center;
            n += Vector3.Cross(a, b);
        }

        return n;
    }

}
