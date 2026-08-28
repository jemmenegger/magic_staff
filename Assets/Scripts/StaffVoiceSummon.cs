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
/// Voice workflow:
/// "Begin" starts wave 1 + background music (once).
/// "Unveil" arms drawing (crystal stays dim).
/// Say "eclipse" (or full phrase) and/or draw ∞ — either order within the combo window.
/// Say "astral"/"astro" and/or draw spiral — either order within the combo window.
/// Shape + matching spell name both required, but not at the same time.
/// </summary>
public class StaffVoiceSummon : MonoBehaviour
{
    [Header("References")]
    [SerializeField] AppVoiceExperience voiceExperience;
    [SerializeField] WitConfiguration witConfiguration;
    [SerializeField] StaffSpellDrawer spellDrawer;
    [SerializeField] StaffGloveGemCooldown eclipseCooldown;
    [SerializeField] StaffGloveGemCooldown astralCooldown;

    [Header("Begin combat (once — starts wave 1 + music)")]
    [SerializeField] string beginIntents = "begin";
    [SerializeField] string beginKeywords = "begin";

    [Header("Unveil (arm drawing — no crystal glow yet)")]
    [SerializeField] string armIntents = "unveil,invoke,available,unavailable";
    [SerializeField] string armKeywords = "unveil,invoke,available,unavailable";

    [Header("Eclipse (say \"eclipse\" — draw ∞ before or after)")]
    [SerializeField] string eclipseIntents = "eclipse_of_the_seven_skies,eclipse";
    [SerializeField] string eclipseKeywords = "eclipse of the seven skies,eclipse,seven skies";

    [Header("Astral / Astro (say \"astral\" or \"astro\" — draw spiral before or after)")]
    [SerializeField] string astralIntents = "astroimplosion,astro_implosion,astral_implosion,astral,astro";
    [SerializeField] string astralKeywords = "astro implosion,astroimplosion,astral implosion,astral,astro";

    [SerializeField] float drawWindowSeconds = 8f;
    [SerializeField] bool listenContinuously = true;

    [Header("Voice SDK")]
    [SerializeField] bool usePlatformServices = false;

    [Header("Testing without voice")]
    [SerializeField] bool allowLeftControllerXTest = true;
    [SerializeField] bool allowLeftControllerYTest = true;
    [SerializeField] bool allowRightControllerYTest = true;
    [SerializeField] bool allowRightControllerXTest = true;

    string _status = "Voice not ready";
    string _lastHeard = "";
    string _lastIntent = "";
    string _lastVoiceAction = "—";
    float _reactivateAt;
    float _lastArmTime = -999f;
    float _lastBeginTime = -999f;
    float _lastEclipseTime = -999f;
    float _lastAstralTime = -999f;
    bool _beginTriggered;
    Coroutine _bootCoroutine;
    string[] _beginIntentList;
    string[] _beginKeywordList;
    string[] _armIntentList;
    string[] _armKeywordList;
    string[] _eclipseIntentList;
    string[] _eclipseKeywordList;
    string[] _astralIntentList;
    string[] _astralKeywordList;

    public string MicStatusLine => $"Voice: {_status}";
    public string LastHeardDisplay => string.IsNullOrEmpty(_lastHeard) ? "—" : _lastHeard;
    public string LastIntentDisplay => string.IsNullOrEmpty(_lastIntent) ? "—" : _lastIntent;
    public string LastVoiceAction => _lastVoiceAction;
    public bool IsMicListening => voiceExperience != null && voiceExperience.Active;

    public string DiagnosticLines =>
        MicStatusLine +
        (string.IsNullOrEmpty(_lastHeard) ? "" : $"\nHeard: {_lastHeard}") +
        (string.IsNullOrEmpty(_lastIntent) ? "" : $"\nIntent: {_lastIntent}") +
        $"\nAction: {_lastVoiceAction}";

    void Awake()
    {
        if (spellDrawer == null)
            spellDrawer = GetComponent<StaffSpellDrawer>();

        ResolveCooldownReferences();

        _beginIntentList = SplitTokens(beginIntents);
        _beginKeywordList = SplitTokens(beginKeywords);
        _armIntentList = SplitTokens(armIntents);
        _armKeywordList = SplitTokens(armKeywords);
        _eclipseIntentList = SplitTokens(eclipseIntents);
        _eclipseKeywordList = SplitTokens(eclipseKeywords);
        _astralIntentList = SplitTokens(astralIntents);
        _astralKeywordList = SplitTokens(astralKeywords);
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
        _lastVoiceAction = "Booting voice…";

        if (!EnsureVoiceSetup())
        {
            _status = "No Wit config";
            _lastVoiceAction = "Missing Wit config";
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
            _lastVoiceAction = "Waiting for mic permission";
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
                _lastVoiceAction = sendError;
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
            _lastVoiceAction = "Voice init failed";
            Debug.LogWarning(
                $"StaffVoiceSummon: mic={voiceExperience.GetActivateAudioError()} send={voiceExperience.GetSendError()}",
                this);
            yield break;
        }

        _status = "Listening…";
        _lastVoiceAction = "Listening";
        StartListening();
    }

    void Update()
    {
        if (Time.time >= _reactivateAt && voiceExperience != null && listenContinuously && !voiceExperience.Active)
            StartListening();

        if (allowLeftControllerXTest
            && OVRInput.GetDown(OVRInput.Button.Two, OVRInput.Controller.LTouch))
        {
            TriggerArmDrawing("Left X test");
        }

        if (allowLeftControllerYTest
            && OVRInput.GetDown(OVRInput.Button.Three, OVRInput.Controller.LTouch))
        {
            TriggerAstral("Left Y test");
        }

        if (allowRightControllerYTest
            && OVRInput.GetDown(OVRInput.Button.Three, OVRInput.Controller.RTouch))
        {
            TriggerEclipse("Right Y test");
        }

        if (allowRightControllerXTest
            && OVRInput.GetDown(OVRInput.Button.One, OVRInput.Controller.RTouch))
        {
            TriggerBegin("Right X test");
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
            _lastVoiceAction = sendError;
            Debug.LogWarning($"StaffVoiceSummon: {sendError}", this);
            return;
        }

        var error = voiceExperience.GetActivateAudioError();
        if (!string.IsNullOrEmpty(error))
        {
            _status = "Mic error";
            _lastVoiceAction = error;
            Debug.LogWarning($"StaffVoiceSummon: {error}", this);
            return;
        }

        if (!voiceExperience.CanActivateAudio() || !voiceExperience.CanSend())
        {
            _status = "Activate failed";
            _lastVoiceAction = "Activate failed";
            Debug.LogWarning(
                $"StaffVoiceSummon: Cannot activate. mic={voiceExperience.GetActivateAudioError()} send={voiceExperience.GetSendError()}",
                this);
            _reactivateAt = Time.time + 1f;
            return;
        }

        voiceExperience.Activate();
        _status = "Listening…";
        if (_lastVoiceAction == "Activate failed" || _lastVoiceAction == "Listening")
            _lastVoiceAction = "Mic listening";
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
        _lastVoiceAction = $"Error: {message}";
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

        if (MatchesAnyIntent(intent, _beginIntentList))
        {
            TriggerBegin($"Intent \"{intent}\"");
            return;
        }

        if (MatchesAnyIntent(intent, _armIntentList))
        {
            TriggerArmDrawing($"Intent \"{intent}\"");
            return;
        }

        if (MatchesAnyIntent(intent, _eclipseIntentList))
        {
            TriggerEclipse($"Intent \"{intent}\"");
            return;
        }

        if (MatchesAnyIntent(intent, _astralIntentList))
        {
            TriggerAstral($"Intent \"{intent}\"");
            return;
        }

        if (!string.IsNullOrEmpty(intent))
            _lastVoiceAction = $"Intent ignored: {intent}";
    }

    void OnTranscription(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        _lastHeard = text.Trim();

        if (ContainsAnyKeyword(text, _beginKeywordList))
        {
            TriggerBegin($"Heard \"{_lastHeard}\"");
            return;
        }

        if (ContainsAnyKeyword(text, _armKeywordList))
        {
            TriggerArmDrawing($"Heard \"{_lastHeard}\"");
            return;
        }

        if (ContainsAnyKeyword(text, _eclipseKeywordList))
        {
            TriggerEclipse($"Heard \"{_lastHeard}\"");
            return;
        }

        if (ContainsAnyKeyword(text, _astralKeywordList))
            TriggerAstral($"Heard \"{_lastHeard}\"");
    }

    void ResolveCooldownReferences()
    {
        foreach (var cooldown in GetComponents<StaffGloveGemCooldown>())
        {
            if (MatchesSpellLabel(cooldown.SpellLabel, "eclipse"))
                eclipseCooldown = cooldown;
            else if (MatchesSpellLabel(cooldown.SpellLabel, "astral"))
                astralCooldown = cooldown;
        }

        if (eclipseCooldown == null || astralCooldown == null)
        {
            foreach (var cooldown in GetComponents<StaffGloveGemCooldown>())
            {
                if (eclipseCooldown == null && cooldown.Hand == OVRPlugin.Hand.HandRight)
                    eclipseCooldown = cooldown;
                else if (astralCooldown == null && cooldown.Hand == OVRPlugin.Hand.HandLeft)
                    astralCooldown = cooldown;
            }
        }
    }

    static bool MatchesSpellLabel(string label, string token)
    {
        return !string.IsNullOrWhiteSpace(label)
            && label.IndexOf(token, System.StringComparison.OrdinalIgnoreCase) >= 0;
    }

    static string[] SplitTokens(string csv)
    {
        if (string.IsNullOrWhiteSpace(csv))
            return System.Array.Empty<string>();

        var parts = csv.Split(',');
        for (var i = 0; i < parts.Length; i++)
            parts[i] = parts[i].Trim();

        return parts;
    }

    static bool ContainsAnyKeyword(string text, string[] keywords)
    {
        foreach (var keyword in keywords)
        {
            if (string.IsNullOrEmpty(keyword))
                continue;

            if (text.IndexOf(keyword, System.StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        }

        return false;
    }

    static bool MatchesAnyIntent(string intent, string[] intents)
    {
        if (string.IsNullOrEmpty(intent))
            return false;

        foreach (var name in intents)
        {
            if (string.IsNullOrEmpty(name))
                continue;

            if (intent.Equals(name, System.StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    void TriggerBegin(string reason)
    {
        if (_beginTriggered)
        {
            _lastVoiceAction = "Begin ignored (already started)";
            return;
        }

        if (Time.time - _lastBeginTime < 0.75f)
            return;
        _lastBeginTime = Time.time;

        var director = WaveDirector.Instance ?? FindAnyObjectByType<WaveDirector>();
        if (director == null || !director.TryBeginWaves())
        {
            _lastVoiceAction = "Begin failed (no WaveDirector?)";
            return;
        }

        _beginTriggered = true;
        _status = "Combat begun";
        _lastVoiceAction = $"Begin OK ({reason})";
#if UNITY_EDITOR
        Debug.Log($"StaffVoiceSummon: {reason} — waves started", this);
#endif
    }

    void TriggerArmDrawing(string reason)
    {
        if (Time.time - _lastArmTime < 0.75f)
            return;
        _lastArmTime = Time.time;

        if (spellDrawer == null)
        {
            _lastVoiceAction = "No spell drawer";
            return;
        }

        spellDrawer.ArmDrawing(drawWindowSeconds);
        _status = $"Unveil ({drawWindowSeconds:F0}s)";
        _lastVoiceAction = $"Unveil OK ({reason})";
#if UNITY_EDITOR
        Debug.Log($"StaffVoiceSummon: {reason} — draw window open for {drawWindowSeconds}s", this);
#endif
    }

    void TriggerEclipse(string reason)
    {
        if (spellDrawer == null)
        {
            _lastVoiceAction = "No spell drawer";
            return;
        }

        if (eclipseCooldown != null && !eclipseCooldown.IsReady)
        {
            _status = "Eclipse cooling down";
            _lastVoiceAction = $"Eclipse blocked ({eclipseCooldown.CooldownRemaining:F1}s)";
            return;
        }

        if (Time.time - _lastEclipseTime < 0.75f)
            return;
        _lastEclipseTime = Time.time;

        if (!spellDrawer.IsDrawingArmed)
            spellDrawer.ArmDrawing(drawWindowSeconds);
        else
            spellDrawer.ExtendComboWindow(drawWindowSeconds);

        spellDrawer.NotifyEclipseVoice();
        _status = "Eclipse queued";
        _lastVoiceAction = $"Eclipse OK ({reason})";
    }

    void TriggerAstral(string reason)
    {
        if (spellDrawer == null)
        {
            _lastVoiceAction = "No spell drawer";
            return;
        }

        if (astralCooldown != null && !astralCooldown.IsReady)
        {
            _status = "Astral cooling down";
            _lastVoiceAction = $"Astral blocked ({astralCooldown.CooldownRemaining:F1}s)";
            return;
        }

        if (Time.time - _lastAstralTime < 0.75f)
            return;
        _lastAstralTime = Time.time;

        if (!spellDrawer.IsDrawingArmed)
            spellDrawer.ArmDrawing(drawWindowSeconds);
        else
            spellDrawer.ExtendComboWindow(drawWindowSeconds);

        spellDrawer.NotifyAstralVoice();
        _status = "Astral queued";
        _lastVoiceAction = $"Astral OK ({reason})";
    }
}
