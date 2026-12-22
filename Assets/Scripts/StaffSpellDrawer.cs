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

    [Header("Trail colors")]
    [SerializeField] int shapeHintMinPoints = 12;

    [Header("Sparkles")]
    [SerializeField] float sparkleChance = 0.22f;
    [SerializeField] int sparkleMaxParticles = 20;
    [SerializeField] float sparkleSize = 0.006f;

    [Header("Infinity detection (ends must connect)")]
    [SerializeField] int minInfinityPoints = 20;
    [SerializeField] float minInfinityLobeRadius = 0.03f;
    [SerializeField] float maxInfinityLobeRadius = 0.62f;
    [SerializeField] float closeDistance = 0.2f;
    [SerializeField] float maxCenterCrossRatio = 0.58f;
    [SerializeField] float minInfinitySweepDegrees = 500f;
    [SerializeField] float maxInfinitySweepDegrees = 1050f;
    [SerializeField] int minInfinityLobePeaks = 2;
    [SerializeField] float maxCircleLikeUniformity = 0.12f;
    [Tooltip("Reject closed single-loop shapes (circles/ovals) below this angular sweep.")]
    [SerializeField] float maxSingleLoopSweepDegrees = 470f;

    [Header("Spiral detection")]
    [SerializeField] int minSpiralPoints = 24;
    [SerializeField] float minSpiralTurns = 2.4f;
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

    enum QueuedEnhancement
    {
        None,
        Eclipse,
        Astral
    }

    enum TrailDrawState
    {
        Default,
        Infinity,
        InfinityEclipse,
        Spiral,
        SpiralAstral
    }

    enum PendingShape
    {
        None,
        Infinity,
        Spiral
    }

    [Header("Spell pairing")]
    [Tooltip("After shape OR spell name, time allowed to complete the other criterion.")]
    [SerializeField] float comboWindowSeconds = 10f;

    [Header("Audio")]
    [SerializeField] AudioClip drawingLoopClip;
    [SerializeField] AudioClip cancelClip;
    [SerializeField] float drawingVolume = 0.15f;
    [SerializeField] float cancelVolume = 1f;
    [SerializeField] float drawingFadeSeconds = 0.35f;

    readonly List<TrailPoint> _points = new();
    readonly List<Vector3> _detectScratch = new();
    readonly Dictionary<TrailDrawState, Gradient> _lineGradients = new();
    TrailRenderer _trail;
    ParticleSystem _sparkles;
    Material _lineMaterial;
    Material _sparkleMaterial;
    AudioSource _drawingAudio;
    Coroutine _drawingFadeRoutine;
    float _lastRecognizeTime = -999f;
    float _armedUntil;
    float _eclipseVoiceUntil;
    float _astralVoiceUntil;
    float _pendingShapeUntil;
    PendingShape _pendingShape;
    QueuedEnhancement _queuedEnhancement;
    TrailDrawState _trailDrawState = TrailDrawState.Default;
    bool _drawingLoopActive;
    bool _emitting;
    bool _trailBaseConfigured;
    bool _trailSessionActive;
    bool _trailWarmedUp;
    TrailDrawState _appliedGradientState = (TrailDrawState)(-1);
    Coroutine _armRoutine;
    float _nextShapeCheckTime;
    string _status = "Say \"Unveil\"";

    public bool IsDrawingArmed => !requireVoiceArm || Time.time < _armedUntil;
    public bool IsEclipseQueued => _queuedEnhancement == QueuedEnhancement.Eclipse || IsEclipseVoiceActive();
    public bool IsAstralQueued => _queuedEnhancement == QueuedEnhancement.Astral || IsAstralVoiceActive();
    public bool IsEnhanced => IsEclipseQueued || IsAstralQueued;
    public bool AcceptsSpellVoice =>
        IsDrawingArmed || IsEclipseVoiceActive() || IsAstralVoiceActive() || IsPendingShapeActive();

    public string DiagnosticLines
    {
        get
        {
            if (requireVoiceArm && !IsComboActive())
                return $"Spell: {_status}";

            var remaining = requireVoiceArm ? Mathf.Max(0f, GetComboDeadline() - Time.time) : 0f;
            var timer = requireVoiceArm ? $" ({remaining:F1}s)" : "";
            var pending = _pendingShape switch
            {
                PendingShape.Infinity => " + ∞ waiting for voice",
                PendingShape.Spiral => " + spiral waiting for voice",
                _ => ""
            };
            var enhance = _queuedEnhancement switch
            {
                QueuedEnhancement.Eclipse => " + eclipse queued",
                QueuedEnhancement.Astral => " + astral queued",
                _ => ""
            };
            var eclipse = eclipseCooldown != null ? $"\n{eclipseCooldown.DiagnosticLines}" : "";
            var astral = astralCooldown != null ? $"\n{astralCooldown.DiagnosticLines}" : "";
            var crystal = crystalSpell != null ? $"\n{crystalSpell.DiagnosticLines}" : "";
            return $"Spell: {_status}{timer}{pending}{enhance}\nTrail pts: {_points.Count}{eclipse}{astral}{crystal}";
        }
    }

    bool IsEclipseVoiceActive() => Time.time < _eclipseVoiceUntil;
    bool IsAstralVoiceActive() => Time.time < _astralVoiceUntil;
    bool IsPendingShapeActive() => _pendingShape != PendingShape.None && Time.time < _pendingShapeUntil;
    bool IsComboActive() =>
        IsDrawingArmed || IsPendingShapeActive() || IsEclipseVoiceActive() || IsAstralVoiceActive();

    float GetComboDeadline() =>
        Mathf.Max(_armedUntil, _pendingShapeUntil, _eclipseVoiceUntil, _astralVoiceUntil);

    void SyncArmedToCombo()
    {
        if (!requireVoiceArm)
            return;

        if (IsEclipseVoiceActive())
            _armedUntil = Mathf.Max(_armedUntil, _eclipseVoiceUntil);

        if (IsAstralVoiceActive())
            _armedUntil = Mathf.Max(_armedUntil, _astralVoiceUntil);

        if (IsPendingShapeActive())
            _armedUntil = Mathf.Max(_armedUntil, _pendingShapeUntil);
    }

    void Awake()
    {
        if (penTip == null)
            penTip = FindPenTip();

        crystalSpell ??= GetComponent<StaffCrystalSpell>();
        markerProjectile ??= GetComponent<StaffMarkerProjectile>();
        ResolveCooldownReferences();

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
        StaffTrialTelemetry.EndRitual("interrupted", "rearmed");
        StaffTrialTelemetry.BeginRitual();
        ClearComboState();
        _armedUntil = Time.time + seconds;
        _status = "Draw ∞ or spiral!";
        _points.Clear();

        if (_armRoutine != null)
            StopCoroutine(_armRoutine);

        _armRoutine = StartCoroutine(ArmDrawingRoutine());
    }

    public void ExtendComboWindow(float seconds)
    {
        var until = Time.time + seconds;
        _armedUntil = Mathf.Max(_armedUntil, until);
    }

    public void NotifyEclipseVoice()
    {
        if (eclipseCooldown != null && !eclipseCooldown.IsReady)
            return;

        ExtendComboWindow(comboWindowSeconds);
        StaffTrialTelemetry.BeginRitual();
        StaffTrialTelemetry.RitualInput(StaffSummonKind.InfinityEclipse, voice: true);
        _eclipseVoiceUntil = Time.time + comboWindowSeconds;
        _astralVoiceUntil = 0f;
        _queuedEnhancement = QueuedEnhancement.Eclipse;
        _trailDrawState = TrailDrawState.InfinityEclipse;
        _status = IsPendingShapeActive() && _pendingShape == PendingShape.Infinity
            ? "Eclipse heard!"
            : "Eclipse heard — draw ∞!";
        crystalSpell?.NotifyEclipseQueued();
        eclipseCooldown?.NotifySpellQueued();
        ApplyTrailHintTint();
        TryCompleteCombo();
    }

    public void NotifyAstralVoice()
    {
        if (astralCooldown != null && !astralCooldown.IsReady)
            return;

        ExtendComboWindow(comboWindowSeconds);
        StaffTrialTelemetry.BeginRitual();
        StaffTrialTelemetry.RitualInput(StaffSummonKind.SpiralAstral, voice: true);
        _astralVoiceUntil = Time.time + comboWindowSeconds;
        _eclipseVoiceUntil = 0f;
        _queuedEnhancement = QueuedEnhancement.Astral;
        _trailDrawState = TrailDrawState.SpiralAstral;
        _status = IsPendingShapeActive() && _pendingShape == PendingShape.Spiral
            ? "Astral heard!"
            : "Astral heard — draw spiral!";
        crystalSpell?.NotifyAstralQueued();
        astralCooldown?.NotifySpellQueued();
        ApplyTrailHintTint();
        TryCompleteCombo();
    }

    public void SetEclipseQueued() => NotifyEclipseVoice();

    public void SetAstralQueued() => NotifyAstralVoice();

    IEnumerator ArmDrawingRoutine()
    {
        SetEmitting(false);
        ClearVisuals();
        _appliedGradientState = (TrailDrawState)(-1);
        ApplyTrailSessionLook(_trailDrawState);
        SetEmitting(true);
        _trailSessionActive = true;

        StartDrawingLoop();
        SpellDrawSlowMotion.SetActive(true, enemySlowScale);
        _armRoutine = null;
        yield break;
    }

    void LateUpdate()
    {
        if (penTip == null)
            return;

        UpdateComboTimeouts();
        SyncArmedToCombo();
        if (!IsComboActive())
            StaffTrialTelemetry.EndRitual("failed", "combo_window_expired");

        if (requireVoiceArm && !IsDrawingArmed)
        {
            if (_armRoutine != null)
            {
                StopCoroutine(_armRoutine);
                _armRoutine = null;
            }

            if (IsComboActive())
            {
                if (_trailSessionActive || _emitting)
                    EndTrailSession();

                SetEmitting(false);
                StopDrawingLoop();
                return;
            }

            StopDrawingLoop();
            _status = "Say \"Unveil\"";
            if (_trailSessionActive || _emitting)
                EndTrailSession();
            else
                SetEmitting(false);
            crystalSpell?.NotifyDrawingDisarmed();
            SpellDrawSlowMotion.SetActive(false);
            return;
        }

        if (!IsDrawingArmed)
            return;

        RecordPoint(penTip.position);
        CullOldPoints();

        if ((Time.frameCount & 1) == 0)
            UpdateTrailDrawState();

        if (Time.time >= _nextShapeCheckTime)
        {
            _nextShapeCheckTime = Time.time + shapeCheckInterval;
            TryRecognizeShape();
        }
    }

    void FillDetectScratch()
    {
        _detectScratch.Clear();
        foreach (var p in _points)
            _detectScratch.Add(p.Position);
    }

    void UpdateTrailDrawState()
    {
        var next = ResolveTrailDrawState();
        if (next == _trailDrawState)
            return;

        // Hint colors only — never replace colorGradient mid-stroke (that clears the trail).
        _trailDrawState = next;
        ApplyTrailHintTint();
    }

    TrailDrawState ResolveTrailDrawState()
    {
        if (_queuedEnhancement == QueuedEnhancement.Eclipse)
            return TrailDrawState.InfinityEclipse;
        if (_queuedEnhancement == QueuedEnhancement.Astral)
            return TrailDrawState.SpiralAstral;

        if (_points.Count < shapeHintMinPoints)
            return TrailDrawState.Default;

        FillDetectScratch();

        if (HintSpiralShape(_detectScratch))
            return TrailDrawState.Spiral;
        if (HintInfinityShape(_detectScratch))
            return TrailDrawState.Infinity;

        return TrailDrawState.Default;
    }

    bool HintInfinityShape(List<Vector3> points)
    {
        return AnalyzeInfinity(points, strict: false, out _, out _);
    }

    bool HintSpiralShape(List<Vector3> points)
    {
        return AnalyzeSpiral(points, strict: false, out _, out _, out _);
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
                new Color(0.82f, 0.14f, 0.12f, alpha),
                new Color(0.55f, 0.05f, 0.05f, alpha),
                new Color(3.6f, 0.55f, 0.45f, 1f)),
            TrailDrawState.Infinity => (
                new Color(0.12f, 0.28f, 0.95f, alpha),
                new Color(0.05f, 0.12f, 0.72f, alpha),
                new Color(0.7f, 1.5f, 4.8f, 1f)),
            TrailDrawState.Spiral => (
                new Color(0.62f, 0.82f, 1f, alpha),
                new Color(0.38f, 0.58f, 0.95f, alpha),
                new Color(1.5f, 2.2f, 3.4f, 1f)),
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

        if (_emitting && _sparkles != null && Random.value < sparkleChance)
            _sparkles.Emit(1);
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

        _detectScratch.Clear();
        foreach (var p in _points)
            _detectScratch.Add(p.Position);

        var infinityOk = _points.Count >= minInfinityPoints && TryDetectInfinity(_detectScratch, out _, out _);
        var spiralOk = _points.Count >= minSpiralPoints && TryDetectSpiral(_detectScratch, out _, out _);

        if (!infinityOk && !spiralOk)
            return;

        if (infinityOk && spiralOk)
        {
            CancelFailedSummon("Ambiguous shape");
            return;
        }

        if (infinityOk)
        {
            StaffTrialTelemetry.RitualInput(StaffSummonKind.InfinityEclipse, voice: false);
            if (IsAstralVoiceActive())
            {
                CancelFailedSummon("Wrong phrase for ∞");
                return;
            }

            if (IsEclipseVoiceActive())
            {
                FinishCombo(StaffSummonKind.InfinityEclipse);
                return;
            }

            RegisterPendingShape(PendingShape.Infinity);
            return;
        }

        if (spiralOk)
        {
            StaffTrialTelemetry.RitualInput(StaffSummonKind.SpiralAstral, voice: false);
            if (IsEclipseVoiceActive())
            {
                CancelFailedSummon("Wrong phrase for spiral");
                return;
            }

            if (IsAstralVoiceActive())
            {
                FinishCombo(StaffSummonKind.SpiralAstral);
                return;
            }

            RegisterPendingShape(PendingShape.Spiral);
        }
    }

    void RegisterPendingShape(PendingShape shape)
    {
        _pendingShape = shape;
        _pendingShapeUntil = Time.time + comboWindowSeconds;
        ExtendComboWindow(comboWindowSeconds);
        StopDrawingLoop();
        _points.Clear();
        EndTrailSession();
        _lastRecognizeTime = Time.time;
        _status = shape switch
        {
            PendingShape.Infinity => "∞ ready — say \"eclipse\"!",
            PendingShape.Spiral => "Spiral ready — say \"astral\" or \"astro\"!",
            _ => "Say spell name!"
        };
    }

    void TryCompleteCombo()
    {
        if (_pendingShape == PendingShape.Infinity && IsEclipseVoiceActive())
            FinishCombo(StaffSummonKind.InfinityEclipse);
        else if (_pendingShape == PendingShape.Spiral && IsAstralVoiceActive())
            FinishCombo(StaffSummonKind.SpiralAstral);
    }

    void FinishCombo(StaffSummonKind kind)
    {
        StopDrawingLoop();
        CompleteSummon(kind);
        StaffTrialTelemetry.EndRitual(crystalSpell != null ? "succeeded" : "interrupted",
            crystalSpell != null ? "ritual_released" : "crystal_unavailable", kind);
        _lastRecognizeTime = Time.time;
        _status = kind switch
        {
            StaffSummonKind.InfinityEclipse => "Eclipse cast!",
            StaffSummonKind.SpiralAstral => "Astral cast!",
            _ => "Spell cast!"
        };
        ClearComboState();
        SpellDrawSlowMotion.SetActive(false);
    }

    void UpdateComboTimeouts()
    {
        if (_pendingShape != PendingShape.None && Time.time >= _pendingShapeUntil)
        {
            CancelFailedSummon("Timed out — say the spell name");
            return;
        }

        if (!IsComboActive())
            return;

        if (_queuedEnhancement == QueuedEnhancement.Eclipse && !IsEclipseVoiceActive() && _pendingShape != PendingShape.Infinity)
            _queuedEnhancement = QueuedEnhancement.None;

        if (_queuedEnhancement == QueuedEnhancement.Astral && !IsAstralVoiceActive() && _pendingShape != PendingShape.Spiral)
            _queuedEnhancement = QueuedEnhancement.None;

        if (_queuedEnhancement == QueuedEnhancement.None
            && !IsPendingShapeActive()
            && !IsDrawingArmed
            && (_eclipseVoiceUntil > 0f || _astralVoiceUntil > 0f)
            && !IsEclipseVoiceActive()
            && !IsAstralVoiceActive())
        {
            _trailDrawState = TrailDrawState.Default;
            crystalSpell?.NotifyDrawingDisarmed();
        }
    }

    void ClearComboState()
    {
        _queuedEnhancement = QueuedEnhancement.None;
        _pendingShape = PendingShape.None;
        _pendingShapeUntil = 0f;
        _eclipseVoiceUntil = 0f;
        _astralVoiceUntil = 0f;
        _armedUntil = 0f;
        _trailDrawState = TrailDrawState.Default;
        _points.Clear();
        if (_trailSessionActive || _emitting)
            EndTrailSession();
        else
            SetEmitting(false);
        ApplyTrailSessionLook(_trailDrawState);
    }

    void CancelFailedSummon(string reason)
    {
        StaffTrialTelemetry.EndRitual("failed", reason);
        PlayCancelSound();
        if (_drawingLoopActive)
            StopDrawingLoop();
        crystalSpell?.NotifySpellCancelled();
        ClearComboState();
        _lastRecognizeTime = Time.time;
        _status = "Spell fizzled";
        SpellDrawSlowMotion.SetActive(false);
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

        _trail = CreateTrail(root.transform);
        _sparkles = CreateSparkles(root.transform);
        ApplyTrailSessionLook(_trailDrawState);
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
    }

    TrailRenderer CreateTrail(Transform parent)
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
        trail.material = _lineMaterial;
        trail.widthCurve = AnimationCurve.Constant(0f, 1f, 1f);
        trail.time = trailLifetime;
        trail.minVertexDistance = minVertexDistance;
        return trail;
    }

    ParticleSystem CreateSparkles(Transform parent)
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
        StaffQuestVfxUtil.ConfigureParticleRenderer(ps, _sparkleMaterial);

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

    void ApplyTrailHintTint()
    {
        ApplyTrailHintTint(_trailDrawState);
    }

    void ApplyTrailHintTint(TrailDrawState state)
    {
        SetMaterialTint(state);
        ApplySparkleLook(state);
    }

    void ApplySparkleLook(TrailDrawState state)
    {
        if (_sparkles == null)
            return;

        var main = _sparkles.main;
        main.startLifetime = Mathf.Min(0.55f, trailLifetime * 0.12f);
        main.startSize = sparkleSize;
        main.maxParticles = sparkleMaxParticles;

        var sparkleColors = ColorsForState(state, 1f);
        var colorOverLifetime = _sparkles.colorOverLifetime;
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

    bool TryDetectInfinity(List<Vector3> points, out Vector3 center, out Vector3 normal)
    {
        return AnalyzeInfinity(points, strict: true, out center, out normal);
    }

    bool AnalyzeInfinity(List<Vector3> points, bool strict, out Vector3 center, out Vector3 normal)
    {
        center = default;
        normal = Vector3.up;

        var minPoints = strict ? minInfinityPoints : shapeHintMinPoints + 4;
        if (points.Count < minPoints)
            return false;

        if (!IsLoopClosed(points, closeDistance))
            return false;

        center = Vector3.zero;
        foreach (var p in points)
            center += p;
        center /= points.Count;

        normal = ComputePlaneNormal(points, center);
        if (normal.sqrMagnitude < 1e-6f)
            return false;
        normal.Normalize();

        BuildPlaneBasis(normal, out var axisU, out var axisV);
        var projected = new Vector2[points.Count];
        var radii = new float[points.Count];
        var maxRadius = 0f;
        var minRadius = float.MaxValue;
        for (var i = 0; i < points.Count; i++)
        {
            var local = points[i] - center;
            projected[i] = new Vector2(Vector3.Dot(local, axisU), Vector3.Dot(local, axisV));
            radii[i] = projected[i].magnitude;
            maxRadius = Mathf.Max(maxRadius, radii[i]);
            minRadius = Mathf.Min(minRadius, radii[i]);
        }

        if (maxRadius < minInfinityLobeRadius * (strict ? 0.85f : 0.65f)
            || maxRadius > maxInfinityLobeRadius * (strict ? 1.1f : 1.15f))
            return false;

        var centerCrossRatio = minRadius / Mathf.Max(maxRadius, 1e-4f);
        var crossThreshold = strict ? maxCenterCrossRatio : maxCenterCrossRatio * 1.25f;
        if (centerCrossRatio > crossThreshold)
            return false;

        var meanRadius = 0f;
        foreach (var r in radii)
            meanRadius += r;
        meanRadius /= points.Count;

        var variance = 0f;
        foreach (var r in radii)
        {
            var d = r - meanRadius;
            variance += d * d;
        }

        var uniformity = Mathf.Sqrt(variance / points.Count) / Mathf.Max(meanRadius, 1e-4f);
        var minVariation = strict ? maxCircleLikeUniformity : maxCircleLikeUniformity * 0.7f;
        if (uniformity < minVariation)
            return false;

        var sweep = Mathf.Abs(ComputeTotalPlanarSweep(projected));
        var minSweep = strict ? minInfinitySweepDegrees * 0.88f : minInfinitySweepDegrees * 0.68f;
        var maxSweep = strict ? maxInfinitySweepDegrees * 1.05f : maxInfinitySweepDegrees * 1.08f;
        if (sweep < minSweep || sweep > maxSweep)
            return false;

        var peaks = CountRadiusPeaks(radii);
        if (RejectSingleLoopClosedShape(centerCrossRatio, sweep, peaks, uniformity, strict))
            return false;

        var minPeaks = strict ? Mathf.Max(minInfinityLobePeaks, 2) : Mathf.Max(1, minInfinityLobePeaks - 1);
        if (peaks < minPeaks)
            return false;

        return true;
    }

    bool RejectSingleLoopClosedShape(
        float centerCrossRatio,
        float sweep,
        int peaks,
        float radiusVariation,
        bool strict)
    {
        var sweepLimit = strict
            ? maxSingleLoopSweepDegrees
            : maxSingleLoopSweepDegrees * 0.88f;

        // Figure-8/infinity winds past one full loop; circles and ovals stay near 360°.
        if (Mathf.Abs(sweep) >= sweepLimit)
            return false;

        if (centerCrossRatio > (strict ? 0.68f : 0.74f))
            return true;

        if (radiusVariation < (strict ? maxCircleLikeUniformity : maxCircleLikeUniformity * 0.85f))
            return true;

        // Ellipse: two radius peaks but still only one lap around the center.
        if (peaks <= 2 && centerCrossRatio > (strict ? 0.52f : 0.58f))
            return true;

        return false;
    }

    static bool IsLoopClosed(List<Vector3> points, float maxGap)
    {
        if (points.Count < 2)
            return false;

        if (Vector3.Distance(points[0], points[^1]) <= maxGap)
            return true;

        var headCount = Mathf.Min(4, points.Count);
        var tailStart = Mathf.Max(0, points.Count - 4);
        var head = AveragePoints(points, 0, headCount);
        var tail = AveragePoints(points, tailStart, points.Count);
        if (Vector3.Distance(head, tail) <= maxGap)
            return true;

        var tailSamples = Mathf.Min(8, points.Count);
        var bestGap = float.MaxValue;
        for (var i = points.Count - tailSamples; i < points.Count; i++)
            bestGap = Mathf.Min(bestGap, Vector3.Distance(points[0], points[i]));

        return bestGap <= maxGap * 1.15f;
    }

    static Vector3 AveragePoints(List<Vector3> points, int start, int end)
    {
        start = Mathf.Clamp(start, 0, points.Count);
        end = Mathf.Clamp(end, start + 1, points.Count);

        var sum = Vector3.zero;
        for (var i = start; i < end; i++)
            sum += points[i];
        return sum / (end - start);
    }

    static float ComputeTotalPlanarSweep(Vector2[] points)
    {
        if (points.Length < 2)
            return 0f;

        var total = 0f;
        var prev = Mathf.Atan2(points[0].y, points[0].x);
        for (var i = 1; i < points.Length; i++)
        {
            var curr = Mathf.Atan2(points[i].y, points[i].x);
            total += Mathf.DeltaAngle(prev * Mathf.Rad2Deg, curr * Mathf.Rad2Deg);
            prev = curr;
        }

        return total;
    }

    static int CountRadiusPeaks(float[] radii)
    {
        if (radii.Length < 5)
            return 0;

        var maxRadius = 0f;
        foreach (var r in radii)
            maxRadius = Mathf.Max(maxRadius, r);

        var threshold = maxRadius * 0.42f;
        var peaks = 0;
        var lastPeakIndex = -999;
        for (var i = 1; i < radii.Length - 1; i++)
        {
            if (radii[i] < threshold)
                continue;

            if (radii[i] < radii[i - 1] || radii[i] < radii[i + 1])
                continue;

            if (i - lastPeakIndex < 3)
                continue;

            peaks++;
            lastPeakIndex = i;
        }

        return peaks;
    }

    bool TryDetectSpiral(List<Vector3> points, out Vector3 center, out Vector3 normal)
    {
        return AnalyzeSpiral(points, strict: true, out center, out normal, out _);
    }

    bool AnalyzeSpiral(List<Vector3> points, bool strict, out Vector3 center, out Vector3 normal, out float turns)
    {
        center = default;
        normal = Vector3.up;
        turns = 0f;

        var minPoints = strict ? minSpiralPoints : shapeHintMinPoints;
        if (points.Count < minPoints)
            return false;

        var openDistance = Vector3.Distance(points[0], points[^1]);
        if (openDistance <= closeDistance)
            return false;

        center = Vector3.zero;
        foreach (var p in points)
            center += p;
        center /= points.Count;

        normal = ComputePlaneNormal(points, center);
        if (normal.sqrMagnitude < 1e-6f)
            return false;
        normal.Normalize();

        BuildPlaneBasis(normal, out var axisU, out var axisV);
        var projected = new Vector2[points.Count];
        for (var i = 0; i < points.Count; i++)
        {
            var local = points[i] - center;
            projected[i] = new Vector2(Vector3.Dot(local, axisU), Vector3.Dot(local, axisV));
        }

        turns = ComputeSpiralTurns(projected);
        var minTurns = strict ? minSpiralTurns : minSpiralTurns * 0.72f;
        var maxTurns = strict ? maxSpiralTurns : maxSpiralTurns * 1.05f;
        if (turns < minTurns || turns > maxTurns)
            return false;

        var sampleCount = Mathf.Max(2, points.Count / 7);
        var startRadius = AveragePlanarRadius(projected, 0, sampleCount);
        var endRadius = AveragePlanarRadius(projected, points.Count - sampleCount, sampleCount);
        if (startRadius < minSpiralOuterRadius * 0.65f || startRadius > maxSpiralOuterRadius * 1.1f)
            return false;

        var shrink = (startRadius - endRadius) / Mathf.Max(startRadius, 1e-4f);
        var minShrink = strict ? minSpiralShrink : minSpiralShrink * 0.55f;
        if (startRadius <= endRadius * 1.08f || shrink < minShrink)
            return false;

        if (!RadiusTrendsInward(projected, sampleCount))
            return false;

        return true;
    }

    static float ComputeSpiralTurns(Vector2[] points)
    {
        if (points.Length < 3)
            return 0f;

        var total = 0f;
        var prev = Mathf.Atan2(points[0].y, points[0].x);
        for (var i = 1; i < points.Length; i++)
        {
            var curr = Mathf.Atan2(points[i].y, points[i].x);
            total += Mathf.DeltaAngle(prev * Mathf.Rad2Deg, curr * Mathf.Rad2Deg) * Mathf.Deg2Rad;
            prev = curr;
        }

        return Mathf.Abs(total) / (Mathf.PI * 2f);
    }

    static float AveragePlanarRadius(Vector2[] points, int start, int count)
    {
        var end = Mathf.Min(start + count, points.Length);
        var sum = 0f;
        for (var i = start; i < end; i++)
            sum += points[i].magnitude;
        return sum / Mathf.Max(end - start, 1);
    }

    static bool RadiusTrendsInward(Vector2[] points, int sampleCount)
    {
        var bucketCount = 4;
        var bucketSize = points.Length / bucketCount;
        if (bucketSize < 2)
            return true;

        var previous = AveragePlanarRadius(points, 0, bucketSize);
        var decreases = 0;
        for (var bucket = 1; bucket < bucketCount; bucket++)
        {
            var start = bucket * bucketSize;
            if (start >= points.Length)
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
