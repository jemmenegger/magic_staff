using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Reference + live debug panel for controller and Wit.ai voice inputs.
/// Creates a world-space HUD if the scene no longer has the Meta sample canvas.
/// </summary>
public class StaffInputDebug : MonoBehaviour
{
    [SerializeField] Text guideText;
    [SerializeField] Text staffDiagnosticsText;
    [SerializeField] bool createGuideTextIfMissing = false;
    [SerializeField] float guideRefreshInterval = 0.25f;

    StaffVoiceSummon _voice;
    StaffSpellDrawer _spell;
    StaffPoseDriver _poseDriver;
    string _lastButtonFlash = "";
    float _buttonFlashUntil;
    float _nextGuideRefresh;

    const string GuideHeader =
        "<b>SPELL FLOW</b>\n" +
        "1. Say <b>Unveil</b> → draw window (crystal stays dim)\n" +
        "2. Draw <b>∞</b> (ends must meet) or <b>spiral</b> (open, ~3 turns inward)\n" +
        "3. While drawing:\n" +
        "   • ∞ + <b>eclipse of the seven skies</b> (10s cd, right blue gem)\n" +
        "   • spiral + <b>astro/astral implosion</b> (10s cd, left ruby gem)\n" +
        "4. Finish shape → crystal glow + projectile\n" +
        "   Ding + enhanced marker if phrase was queued\n\n" +
        "<b>CONTROLLERS</b>\n" +
        "Left X → Unveil  |  Left Y → Astral  |  Right Y → Eclipse\n" +
        "Poke forward-back → lightning beam\n\n" +
        "<b>LIVE</b>";

    void Awake()
    {
        _voice = GetComponent<StaffVoiceSummon>();
        _spell = GetComponent<StaffSpellDrawer>();
        _poseDriver = GetComponent<StaffPoseDriver>();

        if (guideText == null)
            guideText = GameObject.Find("InputGuideDisplay")?.GetComponent<Text>();

        if (staffDiagnosticsText == null)
            staffDiagnosticsText = GameObject.Find("ActiveControllerDisplay")?.GetComponent<Text>();

        if (createGuideTextIfMissing && (guideText == null || staffDiagnosticsText == null))
            EnsureDebugPanels();

        if (_poseDriver != null && staffDiagnosticsText != null)
            _poseDriver.BindDiagnosticsText(staffDiagnosticsText);
    }

    void LateUpdate()
    {
        PollControllerButtons();
        WriteGuide();
    }

    void PollControllerButtons()
    {
        if (OVRInput.GetDown(OVRInput.Button.Two, OVRInput.Controller.LTouch))
            FlashButton("Left X → Unveil");
        if (OVRInput.GetDown(OVRInput.Button.Three, OVRInput.Controller.LTouch))
            FlashButton("Left Y → Astral");
        if (OVRInput.GetDown(OVRInput.Button.Three, OVRInput.Controller.RTouch))
            FlashButton("Right Y → Eclipse");
        if (OVRInput.GetDown(OVRInput.Button.One, OVRInput.Controller.RTouch))
            FlashButton("RTouch A");
        if (OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger, OVRInput.Controller.RTouch))
            FlashButton("RTouch trigger");
    }

    void FlashButton(string label)
    {
        _lastButtonFlash = label;
        _buttonFlashUntil = Time.time + 1.2f;
    }

    void WriteGuide()
    {
        if (guideText == null)
            return;

        if (Time.unscaledTime < _nextGuideRefresh)
            return;

        _nextGuideRefresh = Time.unscaledTime + guideRefreshInterval;

        var connected = OVRInput.GetConnectedControllers();
        var rTouch = (connected & OVRInput.Controller.RTouch) != 0;
        var lTouch = (connected & OVRInput.Controller.LTouch) != 0;
        var rTracked = OVRInput.GetControllerPositionTracked(OVRInput.Controller.RTouch);
        var lTracked = OVRInput.GetControllerPositionTracked(OVRInput.Controller.LTouch);

        var mic = _voice != null ? _voice.MicStatusLine : "Voice: (none)";
        var heard = _voice != null ? _voice.LastHeardDisplay : "—";
        var intent = _voice != null ? _voice.LastIntentDisplay : "—";
        var action = _voice != null ? _voice.LastVoiceAction : "—";
        var draw = _spell != null
            ? (_spell.IsDrawingArmed ? "armed" : "off")
            : "—";
        var enhanced = _spell != null
            ? (_spell.IsEclipseQueued ? "eclipse" : _spell.IsAstralQueued ? "astral" : "no")
            : "—";

        var buttonLine = Time.time < _buttonFlashUntil ? _lastButtonFlash : "—";

        guideText.text =
            GuideHeader + "\n" +
            $"{mic}\n" +
            $"Heard: {heard}\n" +
            $"Intent: {intent}\n" +
            $"Voice action: {action}\n" +
            $"Draw window: {draw}  Enhanced: {enhanced}\n" +
            $"Controllers: RTouch={(rTouch ? "on" : "off")} tracked={rTracked} | " +
            $"LTouch={(lTouch ? "on" : "off")} tracked={lTracked}\n" +
            $"Last button: {buttonLine}";
    }

    void EnsureDebugPanels()
    {
        var panelRoot = FindOrCreateDebugCanvas();
        if (panelRoot == null)
            return;

        if (staffDiagnosticsText == null)
        {
            staffDiagnosticsText = CreateTextPanel(
                panelRoot,
                "ActiveControllerDisplay",
                new Vector2(0.5f, 1f),
                new Vector2(0.5f, 1f),
                new Vector2(0.5f, 1f),
                new Vector2(0f, -20f),
                new Vector2(680f, 260f),
                24,
                TextAnchor.UpperLeft);
        }

        if (guideText == null)
        {
            guideText = CreateTextPanel(
                panelRoot,
                "InputGuideDisplay",
                new Vector2(0.5f, 1f),
                new Vector2(0.5f, 1f),
                new Vector2(0.5f, 1f),
                new Vector2(0f, -300f),
                new Vector2(680f, 420f),
                22,
                TextAnchor.UpperLeft);
            guideText.supportRichText = true;
        }
    }

    static Transform FindOrCreateDebugCanvas()
    {
        var existing = GameObject.Find("StaffDebugCanvas");
        if (existing != null)
            return existing.transform;

        var anchor = GameObject.Find("ActiveControllerDisplay")?.transform.parent;
        if (anchor != null)
            return anchor;

        var rig = Object.FindAnyObjectByType<OVRCameraRig>();
        var parent = rig != null ? rig.centerEyeAnchor : null;

        var canvasGo = new GameObject("StaffDebugCanvas");
        if (parent != null)
        {
            canvasGo.transform.SetParent(parent, false);
            canvasGo.transform.localPosition = new Vector3(0.42f, -0.12f, 0.65f);
            canvasGo.transform.localRotation = Quaternion.identity;
            canvasGo.transform.localScale = Vector3.one * 0.001f;
        }

        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;

        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.dynamicPixelsPerUnit = 10f;

        canvasGo.AddComponent<GraphicRaycaster>();

        var rect = canvasGo.GetComponent<RectTransform>();
        rect.sizeDelta = new Vector2(1400f, 900f);

        return canvasGo.transform;
    }

    static Text CreateTextPanel(
        Transform parent,
        string name,
        Vector2 anchorMin,
        Vector2 anchorMax,
        Vector2 pivot,
        Vector2 anchoredPosition,
        Vector2 sizeDelta,
        int fontSize,
        TextAnchor alignment)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);

        var rect = go.AddComponent<RectTransform>();
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.pivot = pivot;
        rect.anchoredPosition = anchoredPosition;
        rect.sizeDelta = sizeDelta;

        var text = go.AddComponent<Text>();
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.fontSize = fontSize;
        text.color = Color.white;
        text.alignment = alignment;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.supportRichText = true;

        go.AddComponent<CanvasRenderer>();
        return text;
    }
}
