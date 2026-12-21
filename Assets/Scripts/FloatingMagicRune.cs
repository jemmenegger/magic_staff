using UnityEngine;

/// <summary>
/// Magic rune floater — orbits the player at a fixed peripheral angle, bobs gently, faces the headset.
/// </summary>
[DefaultExecutionOrder(120)]
public class FloatingMagicRune : MonoBehaviour
{
    [Header("Orbit player")]
    [SerializeField] bool orbitPlayer = true;
    [Tooltip("Read radius, side angle, and height from where the rune is placed in the scene.")]
    [SerializeField] bool captureOrbitFromPlacement = true;
    [SerializeField] float orbitRadius;
    [SerializeField] float orbitAngleOffset;
    [SerializeField] float heightOffset;
    [Tooltip("How lazily the rune slides around you when turning your head (XZ only).")]
    [SerializeField] float orbitSmoothTime = 0.82f;

    [Header("Look at player")]
    [SerializeField] Transform lookTarget;
    [SerializeField] float lookSmoothTime = 0.78f;
    [Tooltip("Keep upright; only rotate on Y toward the headset.")]
    [SerializeField] bool yawOnly = false;
    [Tooltip("Which local axis (red=X, green=Y, blue=Z) should point at the player.")]
    [SerializeField] RuneFaceAxis faceAxis = RuneFaceAxis.PositiveX;
    [Tooltip("Extra local rotation after facing the player (e.g. -90 X, 90 Z for this rune mesh).")]
    [SerializeField] Vector3 modelFaceEulerOffset = new(-90f, 0f, 90f);

    public enum RuneFaceAxis
    {
        PositiveX,
        NegativeX,
        PositiveY,
        NegativeY,
        PositiveZ,
        NegativeZ
    }

    [Header("Float")]
    [SerializeField] float bobAmplitude = 0.16f;
    [SerializeField] float bobSpeed = 0.34f;
    [SerializeField] float bobDriftAmount = 0.025f;
    [SerializeField] float bobDriftSpeed = 0.18f;

    [Header("Audio")]
    [SerializeField] AudioClip loopClip;
    [SerializeField] float volume = 0.18f;
    [SerializeField] float minDistance = 0.7f;
    [SerializeField] float maxDistance = 14f;

    [Header("VFX")]
    [SerializeField] bool spawnMotesIfMissing = true;
    [SerializeField] Color moteColor = new(0.55f, 0.95f, 1.15f, 0.55f);
    [SerializeField] int maxMotes = 10;
    [SerializeField] float moteSize = 0.018f;

    float _orbitRadius;
    float _orbitAngleOffset;
    float _heightOffset;
    Vector3 _anchorPosition;
    Vector3 _positionVelocity;
    float _phase;
    float _driftPhase;
    Transform _resolvedLookTarget;
    AudioSource _audio;
    AudioSource _revealAudio;
    ParticleSystem _motes;
    Material _moteMaterial;

    bool _hidden;
    Renderer[] _hiddenRenderers;
    MeshRenderer[] _plateMeshes;

    public void HideUntilReveal()
    {
        _hidden = true;
        _hiddenRenderers = GetComponentsInChildren<Renderer>(true);
        foreach (var renderer in _hiddenRenderers)
            renderer.forceRenderingOff = true;
    }

    public void PrepareForReveal(AudioClip spawnClip)
    {
        _plateMeshes = GetComponentsInChildren<MeshRenderer>();
        EnsureAudio();
        EnsureMotes();
        if (spawnClip == null || _revealAudio != null)
            return;

        if (spawnClip.loadState == AudioDataLoadState.Unloaded)
            spawnClip.LoadAudioData();

        var sound = new GameObject("Rune Reveal Sound");
        sound.transform.SetParent(transform, false);
        _revealAudio = sound.AddComponent<AudioSource>();
        _revealAudio.playOnAwake = false;
        _revealAudio.spatialBlend = 1f;
        _revealAudio.spatialize = true;
        _revealAudio.spread = 0f;
        _revealAudio.dopplerLevel = 0f;
        _revealAudio.minDistance = 1.4f;
        _revealAudio.maxDistance = 14f;
        _revealAudio.clip = spawnClip;
        _revealAudio.volume = 0.60f;
    }

    public void Reveal()
    {
        if (!_hidden)
            return;

        _hidden = false;
        foreach (var renderer in _hiddenRenderers)
            renderer.forceRenderingOff = false;

        var bounds = new Bounds(transform.position, Vector3.zero);
        var meshes = _plateMeshes ?? GetComponentsInChildren<MeshRenderer>();
        if (meshes.Length > 0)
        {
            bounds = meshes[0].bounds;
            foreach (var mesh in meshes)
                bounds.Encapsulate(mesh.bounds);
        }

        var size = bounds.size;
        float puffSize = Mathf.Clamp(Mathf.Max(size.x, Mathf.Max(size.y, size.z)) * 0.55f, 0.10f, 0.38f);
        SpiderSpawnFx.Instance?.PlaySpectralPuff(bounds.center, puffSize, 0.48f);

        _audio?.Play();
        if (_motes != null)
        {
            _motes.GetComponent<ParticleSystemRenderer>().forceRenderingOff = false;
            if (!_motes.isPlaying)
                _motes.Play(true);
        }

        if (_revealAudio != null)
        {
            _revealAudio.transform.position = bounds.center;
            _revealAudio.Play();
        }
    }

    void Awake()
    {
        _anchorPosition = transform.position;
        _phase = Random.Range(0f, Mathf.PI * 2f);
        _driftPhase = Random.Range(0f, Mathf.PI * 2f);
    }

    void Start()
    {
        var target = ResolveLookTarget();
        if (orbitPlayer && captureOrbitFromPlacement && target != null)
            CaptureOrbitFromPlacement(target);
        else
            ApplyManualOrbitSettings();

        // Hidden plates enter the original orbit on the same frame as visible plates.
        if (!_hidden)
        {
            EnsureAudio();
            EnsureMotes();
        }
    }

    void LateUpdate()
    {
        UpdatePosition();
        UpdateFacing();
    }

    void CaptureOrbitFromPlacement(Transform target)
    {
        var delta = transform.position - target.position;
        _heightOffset = delta.y;

        var flat = new Vector3(delta.x, 0f, delta.z);
        _orbitRadius = flat.magnitude;
        if (orbitRadius > 0.01f)
            _orbitRadius = orbitRadius;
        if (_orbitRadius < 0.25f)
            _orbitRadius = 4f;

        var forward = FlatForward(target.forward);
        _orbitAngleOffset = flat.sqrMagnitude > 1e-6f
            ? Vector3.SignedAngle(forward, flat.normalized, Vector3.up)
            : 90f;

        if (Mathf.Abs(heightOffset) > 1e-4f)
            _heightOffset = heightOffset;
        if (Mathf.Abs(orbitAngleOffset) > 1e-4f)
            _orbitAngleOffset = orbitAngleOffset;
    }

    void ApplyManualOrbitSettings()
    {
        _orbitRadius = orbitRadius > 0.01f ? orbitRadius : 4f;
        _orbitAngleOffset = orbitAngleOffset;
        _heightOffset = heightOffset;
    }

    void UpdatePosition()
    {
        var target = ResolveLookTarget();
        if (target == null)
            return;

        var desired = orbitPlayer
            ? ComputeOrbitPosition(target)
            : _anchorPosition + new Vector3(0f, SampleBobOffset(), 0f);

        if (orbitPlayer)
        {
            // Smooth horizontal orbit only — keep the slow Y bob crisp and visible.
            var current = transform.position;
            var orbitXZ = new Vector3(desired.x, current.y, desired.z);
            var smoothed = orbitSmoothTime <= 1e-4f
                ? orbitXZ
                : Vector3.SmoothDamp(current, orbitXZ, ref _positionVelocity, orbitSmoothTime);
            transform.position = new Vector3(smoothed.x, desired.y, smoothed.z);
            return;
        }

        transform.position = desired;
    }

    Vector3 ComputeOrbitPosition(Transform target)
    {
        var forward = FlatForward(target.forward);
        var orbitDir = Quaternion.Euler(0f, _orbitAngleOffset, 0f) * forward;
        var center = target.position;
        var pos = center + orbitDir * _orbitRadius;
        pos.y = center.y + _heightOffset + SampleBobOffset();
        return pos;
    }

    float SampleBobOffset()
    {
        // Use real time — runes should not follow spell slow-mo (avoids a pop when Unveil arms drawing).
        var mainBob = Mathf.Sin(Time.time * bobSpeed + _phase) * bobAmplitude;
        var driftBob = Mathf.Sin(Time.time * bobDriftSpeed + _driftPhase) * bobDriftAmount;
        return mainBob + driftBob;
    }

    static Vector3 FlatForward(Vector3 forward)
    {
        forward.y = 0f;
        if (forward.sqrMagnitude < 1e-6f)
            return Vector3.forward;

        return forward.normalized;
    }

    void UpdateFacing()
    {
        var target = ResolveLookTarget();
        if (target == null)
            return;

        var toViewer = target.position - transform.position;
        if (yawOnly)
            toViewer.y = 0f;

        if (toViewer.sqrMagnitude < 1e-6f)
            return;

        var desired = Quaternion.LookRotation(toViewer.normalized, Vector3.up)
            * AxisFaceOffset(faceAxis)
            * Quaternion.Euler(modelFaceEulerOffset);

        var blend = lookSmoothTime <= 1e-4f
            ? 1f
            : 1f - Mathf.Exp(-Time.deltaTime / lookSmoothTime);
        transform.rotation = Quaternion.Slerp(transform.rotation, desired, blend);
    }

    static Quaternion AxisFaceOffset(RuneFaceAxis axis)
    {
        // LookRotation aligns local +Z to the target; rotate so the chosen axis takes that role.
        return axis switch
        {
            RuneFaceAxis.PositiveX => Quaternion.Euler(0f, -90f, 0f),
            RuneFaceAxis.NegativeX => Quaternion.Euler(0f, 90f, 0f),
            RuneFaceAxis.PositiveY => Quaternion.Euler(-90f, 0f, 0f),
            RuneFaceAxis.NegativeY => Quaternion.Euler(90f, 0f, 0f),
            RuneFaceAxis.NegativeZ => Quaternion.Euler(0f, 180f, 0f),
            _ => Quaternion.identity
        };
    }

    Transform ResolveLookTarget()
    {
        if (lookTarget != null)
            return lookTarget;

        if (_resolvedLookTarget != null)
            return _resolvedLookTarget;

        var rig = FindAnyObjectByType<OVRCameraRig>();
        if (rig != null && rig.centerEyeAnchor != null)
            _resolvedLookTarget = rig.centerEyeAnchor;
        else if (Camera.main != null)
            _resolvedLookTarget = Camera.main.transform;

        return _resolvedLookTarget;
    }

    void EnsureAudio()
    {
        if (loopClip == null)
            return;

        if (loopClip.loadState != AudioDataLoadState.Loaded)
            loopClip.LoadAudioData();

        _audio = GetComponent<AudioSource>();
        if (_audio == null)
            _audio = gameObject.AddComponent<AudioSource>();

        _audio.clip = loopClip;
        _audio.loop = true;
        _audio.volume = volume;
        _audio.spatialBlend = 1f;
        _audio.spatialize = true;
        _audio.spread = 0f;
        _audio.rolloffMode = AudioRolloffMode.Logarithmic;
        _audio.minDistance = minDistance;
        _audio.maxDistance = maxDistance;
        _audio.dopplerLevel = 0f;
        _audio.playOnAwake = false;

        if (!_hidden && !_audio.isPlaying)
            _audio.Play();
    }

    void EnsureMotes()
    {
        if (!spawnMotesIfMissing)
            return;

        _motes = GetComponentInChildren<ParticleSystem>();
        if (_motes != null)
            return;

        var root = new GameObject("RuneMotes");
        root.transform.SetParent(transform, false);

        _motes = root.AddComponent<ParticleSystem>();
        _motes.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = _motes.main;
        main.duration = 5f;
        main.loop = true;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.4f, 2.6f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.004f, 0.02f);
        main.startSize = new ParticleSystem.MinMaxCurve(moteSize * 0.65f, moteSize);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.gravityModifier = -0.015f;
        main.maxParticles = maxMotes;
        main.playOnAwake = false;

        var emission = _motes.emission;
        emission.rateOverTime = maxMotes * 0.35f;

        var shape = _motes.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.22f;

        var colorOverLifetime = _motes.colorOverLifetime;
        colorOverLifetime.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(moteColor, 0f),
                new GradientColorKey(Color.Lerp(moteColor, Color.white, 0.35f), 0.45f),
                new GradientColorKey(moteColor * 0.6f, 1f)
            },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(moteColor.a, 0.12f),
                new GradientAlphaKey(moteColor.a * 0.55f, 0.65f),
                new GradientAlphaKey(0f, 1f)
            });
        colorOverLifetime.color = gradient;

        _moteMaterial = StaffQuestVfxUtil.CreateParticleMaterial(moteColor, additive: true);
        StaffQuestVfxUtil.ConfigureParticleRenderer(_motes, _moteMaterial, additive: true);
        if (_hidden)
            _motes.GetComponent<ParticleSystemRenderer>().forceRenderingOff = true;
        else
            _motes.Play(true);
    }

    void OnDestroy()
    {
        if (_moteMaterial != null)
            Destroy(_moteMaterial);
    }
}
