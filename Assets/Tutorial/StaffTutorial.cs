using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(WaveDirector), typeof(WaveStoryVoiceLines))]
public sealed class StaffTutorial : MonoBehaviour
{
    static readonly string[] ClipPrefixes = { "QuickAttack", "Eclipse", "Astral" };
    const float SuccessBeat = 1f;
    const float RevealBeat = 0.5f;
    const float SpecterSummonDelay = 1f;
    const float SpecterAudioMinDistance = 3f;
    const float SpecterAudioMaxDistance = 22f;
    static readonly Vector3 SpecterAudioOffset = Vector3.up * 1.1f;

    [SerializeField] TextAsset[] takes;
    [SerializeField] Shader ghostShader;
    [SerializeField, Min(1f)] float specterScale = 4f;
    [SerializeField] float specterYawOffset;
    [SerializeField] GameObject wizardModel;
    [SerializeField] TextAsset wizardGrip;
    [SerializeField] GameObject dummyModel;
    [SerializeField] Shader dummyShader;
    [SerializeField] Texture2D dummyTexture;
    [SerializeField] Texture2D hayTexture;
    [SerializeField] Transform wizardSpawn;
    [SerializeField] Transform dummySpawn;
    [SerializeField] FloatingMagicRune eclipsePlate;
    [SerializeField] FloatingMagicRune astralPlate;
    [SerializeField] AudioClip runeSpawnClip;
    [SerializeField] AudioClip[] dummySpawnClips;
    [SerializeField] AudioClip specterLoopClip;
    [SerializeField, Range(0f, 1f)] float specterLoopVolume = 0.16f;
    [SerializeField] AudioClip specterSummonClip;
    [SerializeField] AudioClip specterDismissClip;
    [SerializeField, Range(0f, 1f)] float specterCueVolume = 0.45f;
    [SerializeField, Min(5f)] float reminderDelay = 10f;

    WaveDirector _director;
    WaveStoryVoiceLines _narrator;
    StaffVoiceSummon _voice;
    StaffPokeBeam _beam;
    StaffSpellDrawer _drawer;
    StaffMarkerProjectile _projectile;
    StaffTutorialPlayback _playback;
    StaffTutorialPlayback.Take[] _motion;
    GameObject _demo;
    GameObject _dummy;
    AudioSource _specterAudio;
    Coroutine _lessonRoutine;
    Collider _practiceTarget;
    Material _ghostMaterial;
    Material _targetMaterial;
    Material _hayMaterial;
    AudioClip _reminderClip;
    readonly Dictionary<string, AudioClip> _voiceClips = new();
    int _lesson;
    int _hits;
    float _lastInteraction;
    bool _practice;
    bool _canCompleteLesson;
    float _lessonPassedAt = -1f;
    bool _mutedVoice;

    public bool HasStarted { get; private set; }
    public bool InputLocked { get; private set; }
    bool LessonPassed => _lessonPassedAt >= 0f;

    void Awake()
    {
        eclipsePlate?.HideUntilReveal();
        astralPlate?.HideUntilReveal();
    }

    void Start() => StartCoroutine(PreloadTutorialVoice());

    IEnumerator PreloadTutorialVoice()
    {
        yield return PreloadLine("Welcome");
        foreach (var prefix in ClipPrefixes)
        {
            yield return PreloadLine($"{prefix}_Intro");
            yield return PreloadLine($"{prefix}_Success");
            for (int i = 1; i <= 3; i++)
                yield return PreloadLine($"{prefix}_Reminder{i:00}");
        }
        yield return PreloadLine("Practice_Reminder01");
        yield return PreloadLine("Practice_Reminder02");
    }

    IEnumerator PreloadLine(string suffix)
    {
        var request = Resources.LoadAsync<AudioClip>($"TutorialVoice/Tutorial_{suffix}");
        yield return request;
        if (request.asset is AudioClip clip)
        {
            _voiceClips[suffix] = clip;
            if (clip.loadState == AudioDataLoadState.Unloaded)
                clip.LoadAudioData();
        }
    }

    public bool TryStartTrial()
    {
        if (!_practice || !_director.TryBeginWaves())
            return false;

        _practice = false;
        if (_lessonRoutine != null)
            StopCoroutine(_lessonRoutine);
        if (_reminderClip != null)
            _narrator.FadeLine(_reminderClip);
        SetDummyVisible(false);
        CleanupDemo();
        return true;
    }

    public bool TryBegin()
    {
        if (HasStarted || !isActiveAndEnabled || takes == null || takes.Length != ClipPrefixes.Length
            || wizardModel == null || wizardGrip == null || ghostShader == null
            || wizardSpawn == null || dummySpawn == null)
            return false;

        var staff = FindAnyObjectByType<StaffPoseDriver>();
        if (staff == null
            || !staff.TryGetComponent(out _beam) || !staff.TryGetComponent(out _drawer)
            || !staff.TryGetComponent(out _projectile) || dummyModel == null || dummyShader == null)
            return false;

        _motion = new StaffTutorialPlayback.Take[takes.Length];
        for (int i = 0; i < takes.Length; i++)
        {
            if (takes[i] == null)
                return false;
            try
            {
                _motion[i] = JsonUtility.FromJson<StaffTutorialPlayback.Take>(takes[i].text);
            }
            catch (ArgumentException exception)
            {
                Debug.LogException(exception, this);
                return false;
            }

            var take = _motion[i];
            if (take == null || take.version != 1 || take.samples is not { Length: > 1 }
                || take.cueTime < 0f || take.cueTime > take.samples[^1].time)
                return false;
        }

        _director = GetComponent<WaveDirector>();
        _narrator = GetComponent<WaveStoryVoiceLines>();
        _voice = staff.GetComponent<StaffVoiceSummon>();
        _beam.BeamHit += HandleBeamHit;
        _beam.ThrustStarted += HandleThrustStarted;
        _projectile.SpellImpacted += HandleSpellImpact;
        if (_voice != null)
            _voice.SpellInputAccepted += HandleSpellInput;

        HasStarted = true;
        InputLocked = true;
        _drawer.CancelForTutorialNarration();
        _narrator.DeferAfterInteraction();
        _lessonRoutine = StartCoroutine(RunLessons(staff.transform));
        return true;
    }

    void CreateDemo(Transform liveStaff)
    {
        _demo = SpawnAtAnchor("Staff Tutorial", wizardSpawn);
        _dummy = SpawnAtAnchor("Tutorial Training Dummy", dummySpawn);
        _demo.transform.rotation = FaceTarget(_demo.transform, _dummy.transform)
            * Quaternion.Euler(0f, specterYawOffset, 0f);
        CreateDummyMesh();
        _dummy.SetActive(false);

        _ghostMaterial = new Material(ghostShader) { color = new Color(0.18f, 0.8f, 1f, 0.78f) };
        _playback = _demo.AddComponent<StaffTutorialPlayback>();
        _ghostMaterial.SetVector("_SpecterOrigin", _demo.transform.position);
        _ghostMaterial.SetFloat("_SpecterScale", specterScale);
        var gripPose = JsonUtility.FromJson<StaffTutorialWizard.GripPose>(wizardGrip.text);
        _playback.Configure(liveStaff, wizardModel, _dummy.transform, _ghostMaterial, specterScale, gripPose);
        if (specterLoopClip != null)
        {
            var sound = new GameObject("Specter Ambience");
            sound.transform.SetParent(_demo.transform, false);
            sound.transform.localPosition = SpecterAudioOffset;
            _specterAudio = sound.AddComponent<AudioSource>();
            _specterAudio.playOnAwake = false;
            _specterAudio.clip = specterLoopClip;
            _specterAudio.loop = true;
            _specterAudio.volume = specterLoopVolume;
            _specterAudio.spatialBlend = 1f;
            _specterAudio.spatialize = true;
            _specterAudio.minDistance = SpecterAudioMinDistance;
            _specterAudio.maxDistance = SpecterAudioMaxDistance;
            _specterAudio.rolloffMode = AudioRolloffMode.Linear;
            _specterAudio.dopplerLevel = 0f;
        }
    }

    static Quaternion FaceTarget(Transform wizard, Transform target)
    {
        var direction = Vector3.ProjectOnPlane(target.position - wizard.position, Vector3.up);
        return direction.sqrMagnitude > 0.001f ? Quaternion.LookRotation(direction) : wizard.rotation;
    }

    static GameObject SpawnAtAnchor(string objectName, Transform anchor)
    {
        var spawned = new GameObject(objectName);
        spawned.transform.SetPositionAndRotation(anchor.position, anchor.rotation);
        return spawned;
    }

    void CreateDummyMesh()
    {
        var model = Instantiate(dummyModel, _dummy.transform, false);
        var renderers = model.GetComponentsInChildren<Renderer>();
        if (renderers.Length > 0)
        {
            var bounds = renderers[0].bounds;
            foreach (var renderer in renderers)
                bounds.Encapsulate(renderer.bounds);
            if (bounds.size.y > 0.01f)
            {
                model.transform.localScale *= 1.5f / bounds.size.y;
                bounds = renderers[0].bounds;
                foreach (var renderer in renderers)
                    bounds.Encapsulate(renderer.bounds);
                model.transform.position += _dummy.transform.position - new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
            }
        }

        _targetMaterial = new Material(dummyShader) { mainTexture = dummyTexture };
        _hayMaterial = new Material(dummyShader) { mainTexture = hayTexture };
        if (hayTexture != null)
        {
            _hayMaterial.SetFloat("_AlphaClip", 1f);
            _hayMaterial.SetFloat("_Cutoff", 0.45f);
            _hayMaterial.SetFloat("_Cull", 0f);
            _hayMaterial.EnableKeyword("_ALPHATEST_ON");
        }
        foreach (var renderer in renderers)
        {
            var materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
            {
                var material = materials[i];
                var name = material != null ? material.name : "";
                var textureName = material != null && material.mainTexture != null ? material.mainTexture.name : "";
                bool isHay = name.IndexOf("hay", StringComparison.OrdinalIgnoreCase) >= 0
                    || textureName.IndexOf("hay", StringComparison.OrdinalIgnoreCase) >= 0;
                materials[i] = isHay ? _hayMaterial : _targetMaterial;
            }
            renderer.sharedMaterials = materials;
        }

        var collider = _dummy.AddComponent<CapsuleCollider>();
        collider.center = new Vector3(0f, 0.85f, 0f);
        collider.height = 1.85f;
        collider.radius = 0.52f;
        _practiceTarget = collider;
    }

    void SetDummyVisible(bool visible)
    {
        if (_dummy == null || _dummy.activeSelf == visible)
            return;

        var position = _dummy.transform.position + Vector3.up * 0.45f;
        _dummy.SetActive(visible);
        SpiderSpawnFx.Instance?.PlaySpectralPuff(position, 1.4f, 0.52f);

        if (!visible || dummySpawnClips == null || dummySpawnClips.Length == 0)
            return;

        var clip = dummySpawnClips[UnityEngine.Random.Range(0, dummySpawnClips.Length)];
        StaffSpatialSfxPool.TryPlay(clip, position, 0.78f, 1.5f, 14f, Vector2.one);
    }

    IEnumerator RunLessons(Transform staff)
    {
        // Prepare the hidden scene objects and audio while the welcome is playing.
        yield return PlayLine("Welcome", onStarted: () => StartCoroutine(PrepareDemo(staff)));
        while (_playback == null)
            yield return null;

        for (_lesson = 0; _lesson < _motion.Length; _lesson++)
        {
            _lessonPassedAt = -1f;
            _hits = 0;
            _canCompleteLesson = false;
            InputLocked = true;
            _drawer.CancelForTutorialNarration();
            if (_lesson == 0)
                yield return new WaitForSecondsRealtime(SpecterSummonDelay);
            _playback.Play(_motion[_lesson], _lesson);
            _specterAudio?.Play();
            PlaySpecterCue(specterSummonClip);
            yield return new WaitForSecondsRealtime(RevealBeat);
            SetDummyVisible(true);
            var prefix = ClipPrefixes[_lesson];

            yield return new WaitForSecondsRealtime(SuccessBeat - RevealBeat);
            yield return PlayLine($"{prefix}_Intro");
            InputLocked = false;
            _canCompleteLesson = true;
            _lastInteraction = Time.unscaledTime;
            if (_lesson > 0)
            {
                yield return new WaitForSecondsRealtime(RevealBeat);
                var rune = _lesson == 1 ? eclipsePlate : astralPlate;
                rune?.Reveal();
            }
            int lastReminder = -1;

            while (!LessonPassed)
            {
                yield return null;
                if (LessonPassed || Time.unscaledTime - _lastInteraction < reminderDelay || _narrator.IsPlaying)
                    continue;

                lastReminder = WaveStoryVoiceLines.ChooseReminder(3, lastReminder);
                yield return PlayLine($"{prefix}_Reminder{lastReminder + 1:00}", reminder: true);
                _lastInteraction = Time.unscaledTime;
            }

            _canCompleteLesson = false;
            if (_lesson == 2)
                yield return new WaitUntil(() => Time.unscaledTime >= _lessonPassedAt + 0.65f);
            SetDummyVisible(false);
            yield return new WaitUntil(() => Time.unscaledTime >= _lessonPassedAt + SuccessBeat);
            _playback.HideDemo();
            _specterAudio?.Stop();
            PlaySpecterCue(specterDismissClip);
            yield return PlayLine($"{prefix}_Success");
        }

        yield return new WaitForSecondsRealtime(SuccessBeat);
        _playback.enabled = false;
        _practice = true;
        SetDummyVisible(true);
        _lastInteraction = Time.unscaledTime;
        int lastPracticeReminder = -1;
        while (_practice)
        {
            yield return null;
            if (Time.unscaledTime - _lastInteraction < 20f || _narrator.IsPlaying)
                continue;
            lastPracticeReminder = WaveStoryVoiceLines.ChooseReminder(2, lastPracticeReminder);
            yield return PlayLine($"Practice_Reminder{lastPracticeReminder + 1:00}", reminder: true);
            _lastInteraction = Time.unscaledTime;
        }
    }

    IEnumerator PrepareDemo(Transform staff)
    {
        yield return null;
        CreateDemo(staff);
        yield return null;
        eclipsePlate?.PrepareForReveal(runeSpawnClip);
        yield return null;
        astralPlate?.PrepareForReveal(runeSpawnClip);
        yield return null;
        if (dummySpawnClips != null)
        {
            foreach (var clip in dummySpawnClips)
            {
                if (clip != null && clip.loadState == AudioDataLoadState.Unloaded)
                    clip.LoadAudioData();
                yield return null;
            }
        }

        foreach (var clip in new[] { specterLoopClip, specterSummonClip, specterDismissClip })
            if (clip != null && clip.loadState == AudioDataLoadState.Unloaded)
                clip.LoadAudioData();
        StaffSpatialSfxPool.Warmup();
    }

    void PlaySpecterCue(AudioClip clip)
    {
        var position = _demo.transform.TransformPoint(SpecterAudioOffset);
        StaffSpatialSfxPool.TryPlay(clip, position, specterCueVolume, SpecterAudioMinDistance,
            SpecterAudioMaxDistance, Vector2.one, rolloff: AudioRolloffMode.Linear);
    }

    IEnumerator PlayLine(string suffix, bool reminder = false, Action onStarted = null)
    {
        while (_narrator.IsPlaying)
            yield return null;

        if (!_voiceClips.TryGetValue(suffix, out var clip))
            clip = Resources.Load<AudioClip>($"TutorialVoice/Tutorial_{suffix}");
        if (clip == null)
        {
            onStarted?.Invoke();
            yield break;
        }

        if (reminder)
            _reminderClip = clip;
        else
        {
            _mutedVoice = _voice != null;
            _voice?.SetTutorialNarration(true);
        }
        _narrator.QueueTutorialLine(clip);
        onStarted?.Invoke();
        while (_narrator.IsPlaying)
            yield return null;
        _reminderClip = null;
        ResumeListening();
    }

    void HandleThrustStarted()
    {
        if (_practice || (_canCompleteLesson && _lesson == 0))
            HandleInteraction();
    }

    void HandleSpellInput(StaffSummonKind? spell)
    {
        if (_practice || (_canCompleteLesson && !LessonPassed && _lesson > 0
            && (!spell.HasValue || IsCurrentRitual(spell.Value))))
            HandleInteraction();
    }

    bool IsCurrentRitual(StaffSummonKind spell) =>
        (_lesson == 1 && spell == StaffSummonKind.InfinityEclipse)
        || (_lesson == 2 && spell == StaffSummonKind.SpiralAstral);

    void HandleInteraction()
    {
        _lastInteraction = Time.unscaledTime;
        _narrator.DeferAfterInteraction();
        if (_reminderClip != null && !SpellDrawSlowMotion.IsActive)
            _narrator.FadeLine(_reminderClip);
    }

    void HandleBeamHit(Collider hit)
    {
        if (!_canCompleteLesson || LessonPassed || _lesson != 0 || hit != _practiceTarget)
            return;

        HandleInteraction();
        _hits++;
        if (_hits >= 3)
        {
            _lessonPassedAt = Time.unscaledTime;
            SetDummyVisible(false);
        }
    }

    void HandleSpellImpact(StaffSummonKind spell)
    {
        if (_canCompleteLesson && !LessonPassed && IsCurrentRitual(spell))
        {
            HandleInteraction();
            _lessonPassedAt = Time.unscaledTime;
            if (_lesson == 1)
                SetDummyVisible(false);
        }
    }

    void ResumeListening()
    {
        if (!_mutedVoice)
            return;
        _mutedVoice = false;
        if (_voice != null)
            _voice.SetTutorialNarration(false);
    }

    void CleanupDemo()
    {
        ResumeListening();
        if (_beam != null)
            _beam.BeamHit -= HandleBeamHit;
        if (_beam != null)
            _beam.ThrustStarted -= HandleThrustStarted;
        if (_projectile != null)
            _projectile.SpellImpacted -= HandleSpellImpact;
        if (_voice != null)
            _voice.SpellInputAccepted -= HandleSpellInput;
        if (_demo != null)
            Destroy(_demo);
        if (_ghostMaterial != null)
            Destroy(_ghostMaterial);
        if (_dummy != null)
            Destroy(_dummy);
        if (_hayMaterial != null)
            Destroy(_hayMaterial);
        if (_targetMaterial != null)
            Destroy(_targetMaterial);
    }

    void OnDestroy() => CleanupDemo();
}
