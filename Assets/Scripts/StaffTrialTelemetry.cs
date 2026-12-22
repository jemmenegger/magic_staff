using System;
using System.IO;
using UnityEngine;

/// <summary>Local, per-launch measurements for the Staff V1/V2 Quest trials.</summary>
internal sealed class StaffTrialTelemetry : MonoBehaviour
{
    const string Variant = "v2-current";
    const string GameplayRevision = "a02b052";
    const float MinimumDropoutSeconds = 0.2f;
    const double MaxSampleGapSeconds = 0.5;
    const double CheckpointIntervalSeconds = 5;

    internal enum PoseSource { Controller, Hand, Frozen, Unavailable }
    internal enum CastKind { QuickLightning, Eclipse, Astral, UnidentifiedRitual }

    [Serializable]
    sealed class CastStats
    {
        public string spell;
        public int succeeded, failed, interrupted;
        public double successSeconds, failureSeconds;
        public int released, targetHits, targetMisses, deliveryInterrupted, targetsAffected;
        public double resolvedDeliverySeconds;
        public float targetAccuracyPercent = -1;
    }

    [Serializable]
    sealed class PhaseStats
    {
        public double trackingSampleSeconds, controllerUntrackedSeconds, handFallbackSeconds, frozenSeconds;
        public int controllerDropouts, recoveredDropouts, controllerDisconnectTransitions, quickSpiderHits;
        public double controllerDisconnectedSeconds;
        public double recoverySeconds, longestRecoveredDropoutSeconds;
        public float dropoutsPerMinute, controllerUntrackedPercent;
        public int successfulCasts, failedCasts, interruptedCasts;
        public float castSuccessPercent = -1;
        public CastStats[] spells =
        {
            new() { spell = "quick_lightning" },
            new() { spell = "eclipse" },
            new() { spell = "astral" },
            new() { spell = "unidentified_ritual" }
        };
    }

    [Serializable]
    sealed class Entry
    {
        public string type, phase, detail, spell, outcome;
        public double seconds, duration;
        public int wave, targets;
    }

    [Serializable]
    sealed class Checkpoint
    {
        public string type = "summary";
        public int schema = 2;
        public string variant = Variant, gameplayRevision = GameplayRevision;
        public string runId, startedUtc, appVersion, reason;
        public float minimumDropoutSeconds = MinimumDropoutSeconds;
        public double elapsedSeconds, trialStartedSeconds = -1, firstControllerTrackedSeconds = -1;
        public int wavesCleared;
        public bool trialCompleted, finalVoicePlayed, quickUnresolved, ritualUnresolved;
        public PhaseStats all = new(), preTrial = new(), trial = new();
    }

    sealed class Attempt
    {
        public double started;
        public bool inTrial;
        public CastKind kind;
        public bool voiceObserved;
    }

    static StaffTrialTelemetry _instance;
    readonly Checkpoint _summary = new();
    StreamWriter _writer;
    Attempt _quick, _ritual;
    double _started, _nextCheckpoint, _lastSample = -1, _dropoutStarted = -1;
    bool _controllerSeen, _dropoutCounted, _dropoutInTrial, _paused, _finished;
    PoseSource _previousSource;
    bool _previouslyConnected;
    int _wave;

    double Now => Time.realtimeSinceStartupAsDouble - _started;
    bool InTrial => _summary.trialStartedSeconds >= 0;
    string Phase => InTrial ? "trial" : "pre_trial";
    bool IsRecording => !_finished && !_paused && _writer != null;
    PhaseStats CurrentPhase => InTrial ? _summary.trial : _summary.preTrial;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void StartRecording()
    {
#if UNITY_ANDROID || UNITY_EDITOR
        var recorder = new GameObject(nameof(StaffTrialTelemetry));
        DontDestroyOnLoad(recorder);
        _instance = recorder.AddComponent<StaffTrialTelemetry>();
        _instance.Open();
#endif
    }

    void Open()
    {
        _started = Time.realtimeSinceStartupAsDouble;
        var utc = DateTime.UtcNow;
        _summary.startedUtc = utc.ToString("O");
        _summary.runId = Guid.NewGuid().ToString("N");
        _summary.appVersion = Application.version;
        try
        {
            var folder = Path.Combine(Application.persistentDataPath, "StaffTrialTelemetry");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, $"{utc:yyyyMMddTHHmmssZ}-{Variant}-{_summary.runId}.jsonl");
            _writer = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
            Save("startup");
            Debug.Log($"Staff trial telemetry: {path}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            StopOnWriteError(e);
        }
    }

    internal static void ObservePose(PoseSource source)
    {
        if (_instance != null && _instance.IsRecording)
            _instance.SamplePose(source, OVRInput.IsControllerConnected(OVRInput.Controller.RTouch));
    }

    void SamplePose(PoseSource source, bool connected)
    {
        var now = Now;
        if (!_controllerSeen)
        {
            if (source != PoseSource.Controller)
                return;

            _controllerSeen = true;
            _summary.firstControllerTrackedSeconds = now;
        }

        if (_lastSample >= 0 && now - _lastSample <= MaxSampleGapSeconds)
        {
            AddPoseTime(_summary.all, _previousSource, now - _lastSample);
            AddPoseTime(CurrentPhase, _previousSource, now - _lastSample);
            if (!_previouslyConnected)
            {
                _summary.all.controllerDisconnectedSeconds += now - _lastSample;
                CurrentPhase.controllerDisconnectedSeconds += now - _lastSample;
            }
            if (_previouslyConnected && !connected)
            {
                _summary.all.controllerDisconnectTransitions++;
                CurrentPhase.controllerDisconnectTransitions++;
                Log("controller_disconnected");
            }
            if (_previousSource == PoseSource.Controller && source != PoseSource.Controller)
            {
                _dropoutStarted = now;
                _dropoutInTrial = InTrial;
            }

            if (_dropoutStarted >= 0)
                UpdateDropout(now, source == PoseSource.Controller);
        }
        else if (_lastSample >= 0)
        {
            BreakPoseSampling();
        }

        _lastSample = now;
        _previousSource = source;
        _previouslyConnected = connected;
    }

    void UpdateDropout(double now, bool recovered)
    {
        var duration = now - _dropoutStarted;
        var phase = _dropoutInTrial ? _summary.trial : _summary.preTrial;
        if (!_dropoutCounted && duration >= MinimumDropoutSeconds)
        {
            _dropoutCounted = true;
            _summary.all.controllerDropouts++;
            phase.controllerDropouts++;
            Log("tracking_loss", duration: duration, eventPhase: _dropoutInTrial ? "trial" : "pre_trial");
        }

        if (!recovered)
            return;

        if (_dropoutCounted)
        {
            AddRecovery(_summary.all, duration);
            AddRecovery(phase, duration);
            Log("tracking_recovered", duration: duration, eventPhase: _dropoutInTrial ? "trial" : "pre_trial");
        }
        _dropoutStarted = -1;
        _dropoutCounted = false;
    }

    void BreakPoseSampling()
    {
        if (_dropoutCounted)
            Log("tracking_observation_interrupted", duration: _lastSample - _dropoutStarted);
        _lastSample = -1;
        _dropoutStarted = -1;
        _dropoutCounted = false;
    }

    static void AddPoseTime(PhaseStats stats, PoseSource source, double seconds)
    {
        stats.trackingSampleSeconds += seconds;
        if (source != PoseSource.Controller)
            stats.controllerUntrackedSeconds += seconds;
        if (source == PoseSource.Hand)
            stats.handFallbackSeconds += seconds;
        if (source == PoseSource.Frozen || source == PoseSource.Unavailable)
            stats.frozenSeconds += seconds;
    }

    static void AddRecovery(PhaseStats stats, double duration)
    {
        stats.recoveredDropouts++;
        stats.recoverySeconds += duration;
        stats.longestRecoveredDropoutSeconds = Math.Max(stats.longestRecoveredDropoutSeconds, duration);
    }

    internal static void BeginQuick()
    {
        if (_instance != null && _instance.IsRecording)
            _instance._quick = _instance.BeginAttempt(CastKind.QuickLightning);
    }

    internal static void EndQuick(string outcome, string reason)
    {
        if (_instance != null && _instance.IsRecording)
            _instance.EndAttempt(ref _instance._quick, outcome, reason);
    }

    internal static Action<int, string> RecordRitualRelease(StaffSummonKind kind) =>
        RecordRelease(RitualKind(kind));

    // Negative targets mark an interrupted or unavailable delivery, zero marks a miss.
    internal static Action<int, string> RecordRelease(CastKind kind)
    {
        var recorder = _instance;
        if (recorder == null || !recorder.IsRecording)
            return null;

        var all = recorder._summary.all;
        var phase = recorder.CurrentPhase;
        var label = recorder.Phase;
        var wave = recorder._wave;
        var released = recorder.Now;
        var index = (int)kind;
        all.spells[index].released++;
        phase.spells[index].released++;
        recorder.Log("spell_released", spell: kind);

        bool resolved = false;
        return (targets, detail) =>
        {
            if (resolved || recorder._finished)
                return;
            resolved = true;
            var duration = recorder.Now - released;
            CountDelivery(all, kind, targets, duration);
            CountDelivery(phase, kind, targets, duration);
            recorder.Log("spell_delivery", detail, kind,
                targets < 0 ? "interrupted" : targets > 0 ? "hit" : "miss",
                duration, label, targets, wave);
        };
    }

    static void CountDelivery(PhaseStats stats, CastKind kind, int targets, double duration)
    {
        var spell = stats.spells[(int)kind];
        if (targets < 0)
        {
            spell.deliveryInterrupted++;
            return;
        }

        spell.resolvedDeliverySeconds += duration;
        if (targets == 0)
        {
            spell.targetMisses++;
            return;
        }

        spell.targetHits++;
        spell.targetsAffected += targets;
        if (kind == CastKind.QuickLightning)
            stats.quickSpiderHits++;
    }

    internal static void BeginRitual()
    {
        if (_instance != null && _instance.IsRecording && _instance._ritual == null)
            _instance._ritual = _instance.BeginAttempt(CastKind.UnidentifiedRitual);
    }

    internal static void RitualInput(StaffSummonKind kind, bool voice)
    {
        if (_instance == null || !_instance.IsRecording || _instance._ritual == null)
            return;
        var attempt = _instance._ritual;
        if (voice || !attempt.voiceObserved)
            attempt.kind = RitualKind(kind);
        attempt.voiceObserved |= voice;
        _instance.Log(voice ? "ritual_voice" : "ritual_shape", spell: RitualKind(kind));
    }

    static CastKind RitualKind(StaffSummonKind kind) =>
        kind == StaffSummonKind.InfinityEclipse ? CastKind.Eclipse : CastKind.Astral;

    internal static void EndRitual(string outcome, string reason, StaffSummonKind? completedKind = null)
    {
        if (_instance == null || !_instance.IsRecording || _instance._ritual == null)
            return;
        if (completedKind.HasValue)
            _instance._ritual.kind = RitualKind(completedKind.Value);
        _instance.EndAttempt(ref _instance._ritual, outcome, reason);
    }

    Attempt BeginAttempt(CastKind kind)
    {
        Log("cast_started", spell: kind);
        return new Attempt { kind = kind, inTrial = InTrial, started = Now };
    }

    void EndAttempt(ref Attempt attempt, string outcome, string reason)
    {
        if (attempt == null)
            return;

        var duration = Now - attempt.started;
        CountCast(_summary.all, attempt.kind, outcome, duration);
        CountCast(attempt.inTrial ? _summary.trial : _summary.preTrial, attempt.kind, outcome, duration);
        Log("cast_resolved", reason, attempt.kind, outcome, duration, attempt.inTrial ? "trial" : "pre_trial");
        attempt = null;
    }

    static void CountCast(PhaseStats stats, CastKind kind, string outcome, double duration)
    {
        var spell = stats.spells[(int)kind];
        switch (outcome)
        {
            case "succeeded":
                stats.successfulCasts++;
                spell.succeeded++;
                spell.successSeconds += duration;
                break;
            case "failed":
                stats.failedCasts++;
                spell.failed++;
                spell.failureSeconds += duration;
                break;
            case "interrupted":
                stats.interruptedCasts++;
                spell.interrupted++;
                break;
        }
    }

    internal static void StartTrial()
    {
        if (_instance == null || !_instance.IsRecording || _instance.InTrial)
            return;
        _instance._summary.trialStartedSeconds = _instance.Now;
        _instance.Log("trial_started");
        _instance.Save("trial_started");
    }

    internal static void WaveStarted(int index)
    {
        if (_instance == null || !_instance.IsRecording)
            return;
        _instance._wave = index + 1;
        _instance.Log("wave_started");
    }

    internal static void WaveCleared()
    {
        if (_instance == null || !_instance.IsRecording)
            return;
        _instance._summary.wavesCleared++;
        _instance.Log("wave_cleared");
        _instance.Save("wave_cleared");
    }

    internal static void FinishTrial(bool finalVoicePlayed)
    {
        if (_instance == null || _instance._finished || !_instance.InTrial)
            return;

        _instance._summary.trialCompleted = true;
        _instance._summary.finalVoicePlayed = finalVoicePlayed;
        _instance.BreakPoseSampling();
        _instance.Log("trial_completed", finalVoicePlayed ? "final_voice_finished" : "final_voice_unavailable");
        _instance.Close("trial_completed");
    }

    void Update()
    {
        if (IsRecording && Now >= _nextCheckpoint)
            Save("checkpoint");
    }

    void OnApplicationPause(bool paused)
    {
        if (_paused == paused || _finished || _writer == null)
            return;

        _paused = paused;
        if (paused)
            BreakPoseSampling();
        Log(paused ? "app_paused" : "app_resumed");
        Save(paused ? "app_paused" : "app_resumed");
    }

    void OnApplicationQuit() => Close("app_quit");

    void OnDestroy()
    {
        Close("recorder_destroyed");
        if (_instance == this)
            _instance = null;
    }

    void Close(string reason)
    {
        if (_finished)
            return;
        _finished = true;
        Save(reason);
        DisposeWriter();
    }

    void Log(string type, string detail = null, CastKind? spell = null, string outcome = null,
        double duration = 0, string eventPhase = null, int targets = 0, int? eventWave = null)
    {
        if (_writer == null)
            return;
        Write(new Entry
        {
            type = type, detail = detail, phase = eventPhase ?? Phase, spell = spell?.ToString(),
            outcome = outcome, seconds = Now, duration = duration, wave = eventWave ?? _wave, targets = targets
        });
    }

    static void CalculateRates(PhaseStats stats)
    {
        if (stats.trackingSampleSeconds > 0)
        {
            stats.dropoutsPerMinute = (float)(60 * stats.controllerDropouts / stats.trackingSampleSeconds);
            stats.controllerUntrackedPercent = (float)(100 * stats.controllerUntrackedSeconds / stats.trackingSampleSeconds);
        }

        var resolved = stats.successfulCasts + stats.failedCasts;
        if (resolved > 0)
            stats.castSuccessPercent = 100f * stats.successfulCasts / resolved;

        foreach (var spell in stats.spells)
        {
            var delivered = spell.targetHits + spell.targetMisses;
            if (delivered > 0)
                spell.targetAccuracyPercent = 100f * spell.targetHits / delivered;
        }
    }

    void Save(string reason)
    {
        if (_writer == null)
            return;

        _nextCheckpoint = Now + CheckpointIntervalSeconds;
        _summary.elapsedSeconds = Now;
        _summary.reason = reason;
        _summary.quickUnresolved = _quick != null;
        _summary.ritualUnresolved = _ritual != null;
        CalculateRates(_summary.all);
        CalculateRates(_summary.preTrial);
        CalculateRates(_summary.trial);
        Write(_summary, flush: true);
    }

    void Write(object payload, bool flush = false)
    {
        try
        {
            _writer.WriteLine(JsonUtility.ToJson(payload));
            if (flush)
                _writer.Flush();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            StopOnWriteError(e);
        }
    }

    void StopOnWriteError(Exception error)
    {
        Debug.LogWarning($"Staff trial telemetry could not save: {error.Message}");
        DisposeWriter();
    }

    void DisposeWriter()
    {
        var writer = _writer;
        _writer = null;
        try { writer?.Dispose(); }
        catch (IOException e) { Debug.LogWarning($"Staff trial telemetry could not close: {e.Message}"); }
    }
}
