using System.Collections;
using System.Text.RegularExpressions;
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
    // Accept sequences made entirely of commands, since the narrator says them in sentences.
    static readonly Regex ReminderCommands = new(
        @"\A\s*(?:(?<command>begin|unveil|eclipse(?:\s+of(?:\s+the(?:\s+(?:seven|7|sun)(?:\s+skies)?)?)?)?|(?:astral|astro)(?:\s+implosion)?)(?=$|[\s,.!?])[\s,.!?]*)+\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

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
    [SerializeField] string armKeywords = "unveil";

    [Header("Eclipse (say \"eclipse\" — draw ∞ before or after)")]
    [SerializeField] string eclipseIntents = "eclipse_of_the_seven_skies,eclipse";
    [SerializeField] string eclipseKeywords = "eclipse of the seven skies,eclipse,seven skies";

    [Header("Astral / Astro (say \"astral\" or \"astro\" — draw spiral before or after)")]
    [SerializeField] string astralIntents = "astroimplosion,astro_implosion,astral_implosion,astral,astro";
    [SerializeField] string astralKeywords = "astro implosion,astroimplosion,astral implosion,astral,astro";

    [SerializeField] float drawWindowSeconds = 5.33f;
    [SerializeField] bool listenContinuously = true;

    [Header("Voice SDK")]
    [SerializeField] bool usePlatformServices = false;

    float _reactivateAt;
    float _lastArmTime = -999f;
    float _lastBeginTime = -999f;
    float _lastEclipseTime = -999f;
    float _lastAstralTime = -999f;
    bool _beginTriggered;
    bool _tutorialNarration;
    bool _voiceReady;
    WaveStoryVoiceLines _narrator;
    public event System.Action<StaffSummonKind?> SpellInputAccepted;
    Coroutine _bootCoroutine;
    string[] _beginIntentList;
    string[] _beginKeywordList;
    string[] _armIntentList;
    string[] _armKeywordList;
    string[] _eclipseIntentList;
    string[] _eclipseKeywordList;
    string[] _astralIntentList;
    string[] _astralKeywordList;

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
        _narrator = FindAnyObjectByType<WaveStoryVoiceLines>();
        _bootCoroutine = StartCoroutine(BootVoice());
    }

    void OnDestroy()
    {
        if (_bootCoroutine != null)
            StopCoroutine(_bootCoroutine);

        if (voiceExperience == null)
            return;

        voiceExperience.VoiceEvents.OnPartialTranscription.RemoveListener(OnPartialTranscription);
        voiceExperience.VoiceEvents.OnMinimumWakeThresholdHit.RemoveListener(OnSpeechDetected);
        voiceExperience.VoiceEvents.OnFullTranscription.RemoveListener(OnFullTranscription);
        voiceExperience.VoiceEvents.OnResponse.RemoveListener(OnResponse);
        voiceExperience.VoiceEvents.OnComplete.RemoveListener(OnVoiceComplete);
        voiceExperience.VoiceEvents.OnError.RemoveListener(OnVoiceError);
    }

    IEnumerator BootVoice()
    {
        if (!EnsureVoiceSetup())
            yield break;

        voiceExperience.VoiceEvents.OnPartialTranscription.AddListener(OnPartialTranscription);
        voiceExperience.VoiceEvents.OnMinimumWakeThresholdHit.AddListener(OnSpeechDetected);
        voiceExperience.VoiceEvents.OnFullTranscription.AddListener(OnFullTranscription);
        voiceExperience.VoiceEvents.OnResponse.AddListener(OnResponse);
        voiceExperience.VoiceEvents.OnComplete.AddListener(OnVoiceComplete);
        voiceExperience.VoiceEvents.OnError.AddListener(OnVoiceError);

#if UNITY_ANDROID && !UNITY_EDITOR
        if (!MicPermissionsManager.HasMicPermission())
        {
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
                Debug.LogWarning($"StaffVoiceSummon: {sendError}", this);
                yield break;
            }

            if (voiceExperience.CanActivateAudio() && voiceExperience.CanSend())
                break;

            elapsed += Time.deltaTime;
            yield return null;
        }

        _voiceReady = true;
        if (!voiceExperience.CanActivateAudio() || !voiceExperience.CanSend())
        {
            Debug.LogWarning(
                $"StaffVoiceSummon: mic={voiceExperience.GetActivateAudioError()} send={voiceExperience.GetSendError()}",
                this);
            _reactivateAt = Time.time + 1f;
            yield break;
        }

        StartListening();
    }

    void Update()
    {
        if (_voiceReady && listenContinuously && Time.time >= _reactivateAt
            && voiceExperience != null && !voiceExperience.Active)
            StartListening();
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
                "MagicStaffWitConfiguration.asset.example and configure its access token.",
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

    public void SetTutorialNarration(bool playing)
    {
        _tutorialNarration = playing;
        if (playing)
            voiceExperience?.DeactivateAndAbortRequest();
        else
            _reactivateAt = Time.time;
    }

    bool FilterReminderEcho => _narrator != null && _narrator.ShouldFilterVoiceEcho;

    void OnSpeechDetected()
    {
        if (!_tutorialNarration)
            spellDrawer?.AllowPendingSpellRecognition();
    }

    void OnPartialTranscription(string text)
    {
        if (!_tutorialNarration && FilterReminderEcho)
            OnReminderTranscription(text, allowBegin: false);
        else
            OnTranscription(text);
    }

    void OnFullTranscription(string text)
    {
        if (!HandleFinalTranscription(text))
            OnTranscription(text);
    }

    bool HandleFinalTranscription(string text)
    {
        if (_tutorialNarration)
            return true;

        if (TryStandaloneAlias(text))
            return true;

        if (!FilterReminderEcho)
            return false;

        OnReminderTranscription(text);
        return true;
    }

    // Match common mishearings only as a complete final utterance. Several of
    // these words can also appear in conversation or in the narrator's lines.
    bool TryStandaloneAlias(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var phrase = Regex.Replace(text.Trim().TrimEnd('.', ',', '!', '?'), @"\s+", " ").ToLowerInvariant();
        switch (phrase)
        {
            case "back in":
            case "beginn":
                TriggerBegin();
                return true;
            case "summon":
            case "summon spell":
            case "whale":
            case "unwhale":
            case "unavailable":
            case "available":
            case "bail":
                TriggerArmDrawing();
                return true;
            case "eclipse after":
            case "seven skies":
                TriggerEclipse();
                return true;
            case "implosion":
            case "asto implosion":
                TriggerAstral();
                return true;
            default:
                return false;
        }
    }

    void OnReminderTranscription(string text, bool allowBegin = true)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        var match = ReminderCommands.Match(text);
        if (!match.Success)
            return;

        foreach (Capture command in match.Groups["command"].Captures)
        {
            switch (command.Value.Split((char[])null, 2)[0].ToLowerInvariant())
            {
                case "begin" when allowBegin: TriggerBegin(); break;
                case "unveil": TriggerArmDrawing(); break;
                case "astro":
                case "astral": TriggerAstral(); break;
                case "eclipse": TriggerEclipse(); break;
            }
        }
    }

    void StartListening()
    {
        if (_tutorialNarration || voiceExperience == null || voiceExperience.Active)
            return;

        var sendError = voiceExperience.GetSendError();
        if (!string.IsNullOrEmpty(sendError))
        {
            _reactivateAt = Time.time + 1f;
            Debug.LogWarning($"StaffVoiceSummon: {sendError}", this);
            return;
        }

        var error = voiceExperience.GetActivateAudioError();
        if (!string.IsNullOrEmpty(error))
        {
            _reactivateAt = Time.time + 1f;
            Debug.LogWarning($"StaffVoiceSummon: {error}", this);
            return;
        }

        if (!voiceExperience.CanActivateAudio() || !voiceExperience.CanSend())
        {
            Debug.LogWarning(
                $"StaffVoiceSummon: Cannot activate. mic={voiceExperience.GetActivateAudioError()} send={voiceExperience.GetSendError()}",
                this);
            _reactivateAt = Time.time + 1f;
            return;
        }

        voiceExperience.Activate();
    }

    void OnVoiceComplete(VoiceServiceRequest _)
    {
        if (listenContinuously)
            _reactivateAt = Time.time + 0.35f;
    }

    void OnVoiceError(string _, string message)
    {
        Debug.LogWarning($"StaffVoiceSummon voice error: {message}", this);
        if (listenContinuously)
            _reactivateAt = Time.time + 1f;
    }

    void OnResponse(WitResponseNode response)
    {
        if (response == null)
            return;

        var transcription = response.GetTranscription();
        if (HandleFinalTranscription(transcription))
            return;

        var intent = response.GetIntentName();
        if (!string.IsNullOrWhiteSpace(transcription) &&
            (ContainsAnyKeyword(transcription, _eclipseKeywordList) || ContainsAnyKeyword(transcription, _astralKeywordList)))
        {
            OnTranscription(transcription);
            return;
        }

        if (MatchesAnyIntent(intent, _beginIntentList))
        {
            TriggerBegin();
            return;
        }

        if (MatchesAnyIntent(intent, _armIntentList))
        {
            if (!string.IsNullOrWhiteSpace(transcription) && ContainsAnyKeyword(transcription, _armKeywordList))
                TriggerArmDrawing();
            return;
        }

        if (MatchesAnyIntent(intent, _eclipseIntentList))
        {
            TriggerEclipse();
            return;
        }

        if (MatchesAnyIntent(intent, _astralIntentList))
            TriggerAstral();
    }

    void OnTranscription(string text)
    {
        if (_tutorialNarration || FilterReminderEcho || string.IsNullOrWhiteSpace(text))
            return;

        if (ContainsAnyKeyword(text, _beginKeywordList))
        {
            TriggerBegin();
            return;
        }

        if (ContainsAnyKeyword(text, _armKeywordList))
            TriggerArmDrawing();

        if (ContainsAnyKeyword(text, _eclipseKeywordList))
        {
            TriggerEclipse();
            return;
        }

        if (ContainsAnyKeyword(text, _astralKeywordList))
            TriggerAstral();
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

    void TriggerBegin()
    {
        if (_tutorialNarration || WaveDirector.Instance?.IsTutorialInputLocked == true)
            return;

        if (_beginTriggered && WaveDirector.Instance?.IsTutorialActive != true)
            return;

        if (Time.time - _lastBeginTime < 0.75f)
            return;

        var director = WaveDirector.Instance ?? FindAnyObjectByType<WaveDirector>();
        if (director == null || !director.TryBeginExperience())
            return;

        _lastBeginTime = Time.time;
        _beginTriggered = true;
        _narrator?.FadeOpeningPrompt();
    }

    void TriggerArmDrawing()
    {
        if (WaveDirector.Instance?.IsTutorialInputLocked == true)
            return;

        if (Time.time - _lastArmTime < 0.75f)
            return;
        _lastArmTime = Time.time;

        if (spellDrawer == null)
            return;

        bool startedDrawing = !spellDrawer.HasActiveDrawingSession;
        spellDrawer.ArmDrawing(drawWindowSeconds);
        if (startedDrawing)
            SpellInputAccepted?.Invoke(null);
    }

    void TriggerEclipse()
    {
        if (WaveDirector.Instance?.IsTutorialInputLocked == true)
            return;

        if (spellDrawer == null || !spellDrawer.HasActiveDrawingSession)
            return;

        if (eclipseCooldown != null && !eclipseCooldown.IsReady)
            return;

        if (Time.time - _lastEclipseTime < 0.75f)
            return;
        _lastEclipseTime = Time.time;

        if (spellDrawer.NotifyEclipseVoice())
            SpellInputAccepted?.Invoke(StaffSummonKind.InfinityEclipse);
    }

    void TriggerAstral()
    {
        if (WaveDirector.Instance?.IsTutorialInputLocked == true)
            return;

        if (spellDrawer == null || !spellDrawer.HasActiveDrawingSession)
            return;

        if (astralCooldown != null && !astralCooldown.IsReady)
            return;

        if (Time.time - _lastAstralTime < 0.75f)
            return;
        _lastAstralTime = Time.time;

        if (spellDrawer.NotifyAstralVoice())
            SpellInputAccepted?.Invoke(StaffSummonKind.SpiralAstral);
    }
}
