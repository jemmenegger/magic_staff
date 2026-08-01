using System.Collections;
using Meta.WitAi;
using Meta.WitAi.Configuration;
using Meta.WitAi.Data.Configuration;
using Meta.WitAi.Json;
using Meta.WitAi.Requests;
using Oculus.Voice;
using Oculus.VoiceSDK.Utilities;
using UnityEngine;

/// <summary>
/// Listens for a voice keyword (default "summon") and arms circle drawing for a short window.
/// Requires a Wit.ai configuration with a matching intent/utterance.
/// </summary>
public class StaffVoiceSummon : MonoBehaviour
{
    [Header("References")]
    [SerializeField] AppVoiceExperience voiceExperience;
    [SerializeField] WitConfiguration witConfiguration;
    [SerializeField] StaffSpellDrawer spellDrawer;

    [Header("Command")]
    [Tooltip("Wit.ai intent name (must match dashboard, e.g. summon_spell).")]
    [SerializeField] string intentName = "summon_spell";
    [Tooltip("Substring match on live transcription (matches utterances like \"summon\").")]
    [SerializeField] string keyword = "summon";
    [SerializeField] float drawWindowSeconds = 5f;
    [SerializeField] bool listenContinuously = true;

    [Header("Voice SDK")]
    [Tooltip("Direct Wit connection works best for custom Wit apps on Quest.")]
    [SerializeField] bool usePlatformServices = false;

    [Header("Testing without voice")]
    [SerializeField] bool allowLeftControllerXTest = true;

    string _status = "Voice not ready";
    string _lastHeard = "";
    string _lastIntent = "";
    float _reactivateAt;
    float _lastTriggerTime = -999f;
    Coroutine _bootCoroutine;

    public string DiagnosticLines
    {
        get
        {
            var lines = $"Voice: {_status}";
            if (!string.IsNullOrEmpty(_lastHeard))
                lines += $"\nHeard: {_lastHeard}";
            if (!string.IsNullOrEmpty(_lastIntent))
                lines += $"\nIntent: {_lastIntent}";
            return lines;
        }
    }

    void Awake()
    {
        if (spellDrawer == null)
            spellDrawer = GetComponent<StaffSpellDrawer>();
    }

    void Start()
    {
        _bootCoroutine = StartCoroutine(BootVoice());
    }

    void OnDestroy()
    {
        if (_bootCoroutine != null)
            StopCoroutine(_bootCoroutine);

        if (voiceExperience == null)
            return;

        voiceExperience.VoiceEvents.OnPartialTranscription.RemoveListener(OnTranscription);
        voiceExperience.VoiceEvents.OnFullTranscription.RemoveListener(OnTranscription);
        voiceExperience.VoiceEvents.OnResponse.RemoveListener(OnResponse);
        voiceExperience.VoiceEvents.OnComplete.RemoveListener(OnVoiceComplete);
        voiceExperience.VoiceEvents.OnError.RemoveListener(OnVoiceError);
        voiceExperience.VoiceEvents.OnStartListening.RemoveListener(OnStartListening);
    }

    IEnumerator BootVoice()
    {
        _status = "Starting…";

        if (!EnsureVoiceSetup())
        {
            _status = "No Wit config";
            yield break;
        }

        voiceExperience.VoiceEvents.OnPartialTranscription.AddListener(OnTranscription);
        voiceExperience.VoiceEvents.OnFullTranscription.AddListener(OnTranscription);
        voiceExperience.VoiceEvents.OnResponse.AddListener(OnResponse);
        voiceExperience.VoiceEvents.OnComplete.AddListener(OnVoiceComplete);
        voiceExperience.VoiceEvents.OnError.AddListener(OnVoiceError);
        voiceExperience.VoiceEvents.OnStartListening.AddListener(OnStartListening);

#if UNITY_ANDROID && !UNITY_EDITOR
        if (!MicPermissionsManager.HasMicPermission())
        {
            _status = "Allow microphone";
            MicPermissionsManager.RequestMicPermission(_ => { });
            while (!MicPermissionsManager.HasMicPermission())
                yield return null;
        }
#endif

        const float timeout = 15f;
        var elapsed = 0f;
        while (elapsed < timeout)
        {
            var sendError = voiceExperience.GetSendError();
            if (!string.IsNullOrEmpty(sendError))
            {
                _status = "Config error";
                Debug.LogWarning($"StaffVoiceSummon: {sendError}", this);
                yield break;
            }

            if (voiceExperience.CanActivateAudio() && voiceExperience.CanSend())
                break;

            _status = "Init voice…";
            elapsed += Time.deltaTime;
            yield return null;
        }

        if (!voiceExperience.CanActivateAudio() || !voiceExperience.CanSend())
        {
            _status = "Voice init failed";
            Debug.LogWarning(
                $"StaffVoiceSummon: mic={voiceExperience.GetActivateAudioError()} send={voiceExperience.GetSendError()}",
                this);
            yield break;
        }

        _status = "Listening…";
        StartListening();
    }

    void Update()
    {
        if (Time.time >= _reactivateAt && voiceExperience != null && listenContinuously && !voiceExperience.Active)
            StartListening();

        if (allowLeftControllerXTest
            && OVRInput.GetDown(OVRInput.Button.Two, OVRInput.Controller.LTouch))
        {
            TriggerDrawWindow("Left X test");
        }
    }

    bool EnsureVoiceSetup()
    {
        if (witConfiguration == null)
            witConfiguration = Resources.Load<WitConfiguration>("MagicStaffWitConfiguration");

        if (voiceExperience == null)
            voiceExperience = FindAnyObjectByType<AppVoiceExperience>();

        if (voiceExperience == null)
        {
            var go = new GameObject("VoiceExperience");
            voiceExperience = go.AddComponent<AppVoiceExperience>();
        }

        if (witConfiguration == null && voiceExperience.Configuration != null)
            witConfiguration = voiceExperience.Configuration;

        voiceExperience.UsePlatformIntegrations = usePlatformServices;

        if (witConfiguration == null)
        {
            Debug.LogWarning(
                "StaffVoiceSummon: Assign MagicStaffWitConfiguration (Assets/Voice/) or copy " +
                "MagicStaffWitConfiguration.asset.example and paste your Wit server access token. " +
                "Until then, press Left X on Quest to test drawing.",
                this);
            return false;
        }

        if (string.IsNullOrEmpty(witConfiguration.GetClientAccessToken()))
        {
            Debug.LogWarning("StaffVoiceSummon: Wit config has no server access token.", this);
            return false;
        }

        var runtime = voiceExperience.RuntimeConfiguration ?? new WitRuntimeConfiguration();
        if (runtime.witConfiguration != witConfiguration)
        {
            runtime.witConfiguration = witConfiguration;
            runtime.sendAudioToWit = true;
            if (runtime.maxRecordingTime <= 0f)
                runtime.maxRecordingTime = 20f;
            voiceExperience.RuntimeConfiguration = runtime;
        }

        return true;
    }

    void StartListening()
    {
        if (voiceExperience == null || voiceExperience.Active)
            return;

        var sendError = voiceExperience.GetSendError();
        if (!string.IsNullOrEmpty(sendError))
        {
            _status = "Config error";
            Debug.LogWarning($"StaffVoiceSummon: {sendError}", this);
            return;
        }

        var error = voiceExperience.GetActivateAudioError();
        if (!string.IsNullOrEmpty(error))
        {
            _status = "Mic error";
            Debug.LogWarning($"StaffVoiceSummon: {error}", this);
            return;
        }

        if (!voiceExperience.CanActivateAudio() || !voiceExperience.CanSend())
        {
            _status = "Activate failed";
            Debug.LogWarning(
                $"StaffVoiceSummon: Cannot activate. mic={voiceExperience.GetActivateAudioError()} send={voiceExperience.GetSendError()}",
                this);
            _reactivateAt = Time.time + 1f;
            return;
        }

        voiceExperience.Activate();
        _status = "Listening…";
    }

    void OnStartListening()
    {
        _status = "Listening…";
    }

    void OnVoiceComplete(VoiceServiceRequest _)
    {
        if (listenContinuously)
            _reactivateAt = Time.time + 0.35f;
    }

    void OnVoiceError(string _, string message)
    {
        _status = "Voice error";
        Debug.LogWarning($"StaffVoiceSummon voice error: {message}", this);
        if (listenContinuously)
            _reactivateAt = Time.time + 1f;
    }

    void OnResponse(WitResponseNode response)
    {
        if (response == null)
            return;

        var intent = response.GetIntentName();
        _lastIntent = string.IsNullOrEmpty(intent) ? "(none)" : intent;

        if (string.IsNullOrEmpty(intent))
            return;

        if (!intent.Equals(intentName, System.StringComparison.OrdinalIgnoreCase))
            return;

        TriggerDrawWindow($"Intent \"{intent}\"");
    }

    void OnTranscription(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        _lastHeard = text.Trim();

        if (text.IndexOf(keyword, System.StringComparison.OrdinalIgnoreCase) < 0)
            return;

        TriggerDrawWindow($"Heard \"{_lastHeard}\"");
    }

    void TriggerDrawWindow(string reason)
    {
        if (Time.time - _lastTriggerTime < 0.75f)
            return;
        _lastTriggerTime = Time.time;

        if (spellDrawer == null)
            return;

        spellDrawer.ArmDrawing(drawWindowSeconds);
        _status = $"Armed ({drawWindowSeconds:F0}s)";
        Debug.Log($"StaffVoiceSummon: {reason} — draw window open for {drawWindowSeconds}s", this);
    }
}
