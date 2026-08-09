using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Records a fading trail from the crystal tip when voice-armed, then recognizes circles.
/// Completing a circle charges the crystal (material + point light) instead of spawning geometry.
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
    [SerializeField] float minPointSpacing = 0.006f;

    [Header("Trail")]
    [SerializeField] float trailLifetime = 2.8f;
    [SerializeField] float trailRibbonLifetime = 1.6f;
    [SerializeField] float sparkleSizeMin = 0.004f;
    [SerializeField] float sparkleSizeMax = 0.014f;
    [SerializeField] float sparkleEmissionRate = 28f;
    [SerializeField] Material trailMaterial;
    [SerializeField] Color trailColor = new(0.7f, 0.95f, 1f, 1f);
    [SerializeField] Color trailAccentColor = new(0.85f, 0.45f, 1f, 1f);
    [SerializeField] bool requireVoiceArm = true;

    [Header("Circle detection")]
    [SerializeField] int minPoints = 18;
    [SerializeField] float minRadius = 0.05f;
    [SerializeField] float maxRadius = 0.5f;
    [SerializeField] float closeDistance = 0.12f;
    [SerializeField] float maxRadiusError = 0.28f;
    [SerializeField] float minCoverageDegrees = 270f;
    [SerializeField] float recognizeCooldown = 1.5f;

    [Header("Crystal summon")]
    [SerializeField] StaffCrystalSpell crystalSpell;

    [Header("Audio")]
    [SerializeField] AudioClip drawingLoopClip;
    [SerializeField] AudioClip successClip;
    [SerializeField] float drawingVolume = 0.3f;
    [SerializeField] float successVolume = 0.3f;
    [SerializeField] float drawingFadeSeconds = 0.35f;

    readonly List<TrailPoint> _points = new();
    ParticleSystem _sparkleParticles;
    ParticleSystem _glitterParticles;
    ParticleSystem.EmissionModule _sparkleEmission;
    ParticleSystem.EmissionModule _glitterEmission;
    Material _sparkleMaterial;
    Material _glitterMaterial;
    AudioSource _drawingAudio;
    Coroutine _drawingFadeRoutine;
    float _lastRecognizeTime = -999f;
    float _armedUntil;
    bool _enhanced;
    bool _drawingLoopActive;
    string _status = "Say \"Unveil\"";

    public bool IsDrawingArmed => !requireVoiceArm || Time.time < _armedUntil;
    public bool IsEnhanced => _enhanced;

    public string DiagnosticLines
    {
        get
        {
            if (requireVoiceArm && !IsDrawingArmed)
                return $"Spell: {_status}";

            var remaining = requireVoiceArm ? Mathf.Max(0f, _armedUntil - Time.time) : 0f;
            var timer = requireVoiceArm ? $" ({remaining:F1}s)" : "";
            var enhance = _enhanced ? " + eclipse queued" : "";
            var crystal = crystalSpell != null ? $"\n{crystalSpell.DiagnosticLines}" : "";
            return $"Spell: {_status}{timer}{enhance}\nTrail pts: {_points.Count}/{minPoints}{crystal}";
        }
    }

    void Awake()
    {
        if (penTip == null)
            penTip = FindPenTip();

        if (crystalSpell == null)
            crystalSpell = GetComponent<StaffCrystalSpell>();

        CreateSparkleTrailSystems();
        SetTrailEmitting(false);
    }

    public void ArmDrawing(float seconds)
    {
        _armedUntil = Time.time + seconds;
        _enhanced = false;
        _status = "Draw!";
        _points.Clear();
        SyncTrailLifetimeSettings();
        ClearTrailVisual();
        SetTrailEmitting(true);

        StartDrawingLoop();
    }

    public void SetEnhanced(bool enhanced)
    {
        if (!IsDrawingArmed)
            return;

        _enhanced = enhanced;
        _status = enhanced ? "Eclipse heard — finish circle!" : "Draw circle!";

        if (enhanced && crystalSpell != null)
            crystalSpell.NotifyEclipseQueued();

        UpdateTrailColors();
        Debug.Log($"StaffSpellDrawer: eclipse queued={enhanced}", this);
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

    void CreateSparkleTrailSystems()
    {
        if (penTip == null)
            return;

        _sparkleMaterial = trailMaterial != null ? new Material(trailMaterial) : CreateFallbackTrailMaterial();
        _glitterMaterial = trailMaterial != null ? new Material(trailMaterial) : CreateFallbackTrailMaterial();
        ApplySparkleMaterial(_sparkleMaterial, new Color(1.8f, 2.6f, 3.5f, 1f));
        ApplySparkleMaterial(_glitterMaterial, new Color(2.4f, 1.8f, 3.2f, 0.85f));

        var root = new GameObject("SpellSparkleTrail");
        root.transform.SetParent(penTip, false);
        root.transform.localPosition = Vector3.zero;

        _sparkleParticles = BuildSparkleSystem(
            root.transform,
            "SparkleRibbon",
            _sparkleMaterial,
            sparkleEmissionRate,
            sparkleSizeMin,
            sparkleSizeMax,
            trailLifetime,
            trailRibbonLifetime,
            true);

        _glitterParticles = BuildSparkleSystem(
            root.transform,
            "SparkleGlitter",
            _glitterMaterial,
            sparkleEmissionRate * 0.45f,
            sparkleSizeMin * 0.6f,
            sparkleSizeMax * 1.35f,
            trailLifetime * 0.85f,
            trailRibbonLifetime * 0.75f,
            false);

        _sparkleEmission = _sparkleParticles.emission;
        _glitterEmission = _glitterParticles.emission;
        ApplyTrailColors();
    }

    ParticleSystem BuildSparkleSystem(
        Transform parent,
        string name,
        Material material,
        float emissionRate,
        float sizeMin,
        float sizeMax,
        float particleLifetime,
        float ribbonLifetime,
        bool enableTrails)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = Vector3.zero;

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.duration = 5f;
        main.loop = true;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = particleLifetime;
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(sizeMin, sizeMax);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.gravityModifier = 0f;
        main.maxParticles = enableTrails ? 800 : 400;
        main.playOnAwake = false;
        main.scalingMode = ParticleSystemScalingMode.Local;

        var emission = ps.emission;
        emission.rateOverTime = emissionRate;

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.003f;

        var colorOverLifetime = ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        colorOverLifetime.color = CreateTrailColorGradient(_enhanced);

        var sizeOverLifetime = ps.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 0.2f),
            new Keyframe(0.08f, 1f),
            new Keyframe(0.65f, 0.75f),
            new Keyframe(1f, 0f)));

        var rotationOverLifetime = ps.rotationOverLifetime;
        rotationOverLifetime.enabled = true;
        rotationOverLifetime.z = new ParticleSystem.MinMaxCurve(-180f, 180f);

        if (enableTrails)
        {
            var trails = ps.trails;
            trails.enabled = true;
            trails.mode = ParticleSystemTrailMode.PerParticle;
            trails.ratio = 1f;
            trails.lifetime = new ParticleSystem.MinMaxCurve(ribbonLifetime);
            trails.minVertexDistance = 0.006f;
            trails.worldSpace = true;
            trails.dieWithParticles = true;
            trails.inheritParticleColor = true;
            trails.widthOverTrail = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 1f),
                new Keyframe(0.35f, 0.65f),
                new Keyframe(1f, 0f)));
        }

        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.material = material;
        if (enableTrails)
            renderer.trailMaterial = material;

        return ps;
    }

    static void ApplySparkleMaterial(Material material, Color hdr)
    {
        if (material == null)
            return;

        if (material.HasProperty("_Surface"))
            material.SetFloat("_Surface", 1f);
        if (material.HasProperty("_Blend"))
            material.SetFloat("_Blend", 1f);
        if (material.HasProperty("_BaseColor"))
            material.SetColor("_BaseColor", hdr);
    }

    ParticleSystem.MinMaxGradient CreateTrailColorGradient(bool enhanced)
    {
        var primary = enhanced
            ? Color.Lerp(trailColor, new Color(1f, 0.72f, 0.28f, 1f), 0.55f)
            : trailColor;
        var accent = enhanced
            ? new Color(1f, 0.45f, 0.15f, 1f)
            : trailAccentColor;

        var gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(primary * 2.2f, 0f),
                new GradientColorKey(Color.Lerp(primary, accent, 0.55f) * 1.8f, 0.45f),
                new GradientColorKey(accent * 1.4f, 1f)
            },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(1f, 0.08f),
                new GradientAlphaKey(0.85f, 0.55f),
                new GradientAlphaKey(0f, 1f)
            });
        return new ParticleSystem.MinMaxGradient(gradient);
    }

    void ApplyTrailColors()
    {
        if (_sparkleParticles != null)
        {
            var colorOverLifetime = _sparkleParticles.colorOverLifetime;
            colorOverLifetime.color = CreateTrailColorGradient(_enhanced);
        }

        if (_glitterParticles != null)
        {
            var colorOverLifetime = _glitterParticles.colorOverLifetime;
            colorOverLifetime.color = CreateTrailColorGradient(_enhanced);
        }
    }

    void UpdateTrailColors()
    {
        ApplyTrailColors();
    }

    void SyncTrailLifetimeSettings()
    {
        if (_sparkleParticles == null)
            return;

        var sparkleMain = _sparkleParticles.main;
        sparkleMain.startLifetime = trailLifetime;

        var sparkleTrails = _sparkleParticles.trails;
        sparkleTrails.lifetime = new ParticleSystem.MinMaxCurve(trailRibbonLifetime);

        if (_glitterParticles != null)
        {
            var glitterMain = _glitterParticles.main;
            glitterMain.startLifetime = trailLifetime * 0.85f;

            var glitterTrails = _glitterParticles.trails;
            if (glitterTrails.enabled)
                glitterTrails.lifetime = new ParticleSystem.MinMaxCurve(trailRibbonLifetime * 0.75f);
        }

        _sparkleEmission.rateOverTime = sparkleEmissionRate;
        _glitterEmission.rateOverTime = sparkleEmissionRate * 0.45f;
    }

    void SetTrailEmitting(bool emitting)
    {
        if (_sparkleParticles == null)
            return;

        _sparkleEmission.enabled = emitting;
        _glitterEmission.enabled = emitting;

        if (emitting)
        {
            if (!_sparkleParticles.isPlaying)
                _sparkleParticles.Play();
            if (_glitterParticles != null && !_glitterParticles.isPlaying)
                _glitterParticles.Play();
        }
        else
        {
            _sparkleParticles.Stop(false, ParticleSystemStopBehavior.StopEmitting);
            _glitterParticles?.Stop(false, ParticleSystemStopBehavior.StopEmitting);
        }
    }

    void ClearTrailVisual()
    {
        _sparkleParticles?.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        _glitterParticles?.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
    }

    static Material CreateFallbackTrailMaterial()
    {
        var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
            ?? Shader.Find("Sprites/Default");
        var mat = new Material(shader);
        if (mat.HasProperty("_Surface"))
            mat.SetFloat("_Surface", 1f);
        if (mat.HasProperty("_Blend"))
            mat.SetFloat("_Blend", 1f);
        if (mat.HasProperty("_BaseColor"))
            mat.SetColor("_BaseColor", new Color(1.6f, 2.4f, 3.2f, 1f));
        return mat;
    }

    void LateUpdate()
    {
        if (penTip == null)
            return;

        if (requireVoiceArm && !IsDrawingArmed)
        {
            StopDrawingLoop();
            _status = "Say \"Unveil\"";
            SetTrailEmitting(false);
            return;
        }

        RecordPoint(penTip.position);
        CullOldPoints();
        TryRecognizeCircle();
    }

    void RecordPoint(Vector3 world)
    {
        if (_points.Count > 0 && Vector3.Distance(_points[^1].Position, world) < minPointSpacing)
            return;

        _points.Add(new TrailPoint { Position = world, Time = Time.time });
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

    void TryRecognizeCircle()
    {
        if (_points.Count < minPoints || Time.time - _lastRecognizeTime < recognizeCooldown)
            return;

        var positions = new List<Vector3>(_points.Count);
        foreach (var p in _points)
            positions.Add(p.Position);

        if (!TryDetectCircle(positions, out var center, out var radius, out var normal))
            return;

        PlaySuccessSound();
        StopDrawingLoop();
        CompleteCircleSummon();
        _points.Clear();
        SetTrailEmitting(false);
        _lastRecognizeTime = Time.time;
        _status = _enhanced ? "Eclipse cast!" : "Circle cast!";
        _armedUntil = 0f;
        _enhanced = false;
        SetTrailEmitting(false);
        Debug.Log($"StaffSpellDrawer: circle recognized at {center}, radius {radius:F2}m", this);
    }

    void CompleteCircleSummon()
    {
        if (crystalSpell == null)
        {
            Debug.LogWarning("StaffSpellDrawer: no StaffCrystalSpell assigned.", this);
            return;
        }

        crystalSpell.ActivateSummon(_enhanced);
    }

    bool TryDetectCircle(List<Vector3> points, out Vector3 center, out float radius, out Vector3 normal)
    {
        center = default;
        radius = 0f;
        normal = Vector3.up;

        if (Vector3.Distance(points[0], points[^1]) > closeDistance)
            return false;

        center = Vector3.zero;
        foreach (var p in points)
            center += p;
        center /= points.Count;

        normal = ComputePlaneNormal(points, center);
        if (normal.sqrMagnitude < 1e-6f)
            return false;
        normal.Normalize();

        var sum = 0f;
        var radii = new float[points.Count];
        for (var i = 0; i < points.Count; i++)
        {
            radii[i] = Vector3.Distance(points[i], center);
            sum += radii[i];
        }

        radius = sum / points.Count;
        if (radius < minRadius || radius > maxRadius)
            return false;

        var err = 0f;
        foreach (var r in radii)
        {
            var d = r - radius;
            err += d * d;
        }

        err = Mathf.Sqrt(err / points.Count) / radius;
        if (err > maxRadiusError)
            return false;

        return HasEnoughAngularCoverage(points, center, normal, minCoverageDegrees);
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

    static bool HasEnoughAngularCoverage(List<Vector3> points, Vector3 center, Vector3 normal, float minDegrees)
    {
        var total = 0f;
        var prev = ProjectToPlane(points[0] - center, normal);
        if (prev.sqrMagnitude < 1e-6f)
            return false;
        prev.Normalize();

        for (var i = 1; i < points.Count; i++)
        {
            var curr = ProjectToPlane(points[i] - center, normal);
            if (curr.sqrMagnitude < 1e-6f)
                continue;
            curr.Normalize();

            total += Vector3.SignedAngle(prev, curr, normal);
            prev = curr;
        }

        return Mathf.Abs(total) >= minDegrees;
    }

    static Vector3 ProjectToPlane(Vector3 v, Vector3 normal)
    {
        return v - normal * Vector3.Dot(v, normal);
    }

    void EnsureDrawingAudio()
    {
        if (_drawingAudio != null)
            return;

        _drawingAudio = gameObject.AddComponent<AudioSource>();
        _drawingAudio.playOnAwake = false;
        _drawingAudio.loop = true;
        _drawingAudio.spatialBlend = 0.65f;
        _drawingAudio.minDistance = 0.08f;
        _drawingAudio.maxDistance = 12f;
        _drawingAudio.rolloffMode = AudioRolloffMode.Linear;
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

    void PlaySuccessSound()
    {
        if (successClip == null)
            return;

        EnsureDrawingAudio();
        _drawingAudio.PlayOneShot(successClip, successVolume);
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
}
