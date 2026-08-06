using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Reference + live debug panel for controller and Wit.ai voice inputs.
/// </summary>
public class StaffInputDebug : MonoBehaviour
{
    [SerializeField] Text guideText;
    [SerializeField] bool createGuideTextIfMissing = true;

    StaffVoiceSummon _voice;
    StaffSpellDrawer _spell;
    StaffPokeBeam _poke;
    string _lastButtonFlash = "";
    float _buttonFlashUntil;

    const string GuideHeader =
        "<b>SPELL FLOW</b>\n" +
        "1. Say <b>Unveil</b> → draw window (crystal stays dim)\n" +
        "2. Draw a circle\n" +
        "3. While drawing: say <b>eclipse of the seven skies</b> (optional)\n" +
        "4. Finish circle → crystal glows stage 2 or 3\n" +
        "   Ding only if you said eclipse during the draw\n\n" +
        "<b>CONTROLLERS</b>\n" +
        "Left X → test Unveil  |  Left Y → test Eclipse\n" +
        "Poke forward-back → lightning beam\n\n" +
        "<b>LIVE</b>";

    void Awake()
    {
        _voice = GetComponent<StaffVoiceSummon>();
        _spell = GetComponent<StaffSpellDrawer>();
        _poke = GetComponent<StaffPokeBeam>();

        if (guideText == null)
            guideText = GameObject.Find("InputGuideDisplay")?.GetComponent<Text>();

        if (guideText == null && createGuideTextIfMissing)
            guideText = CreateGuideTextPanel();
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
            FlashButton("Left Y → Eclipse");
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
        var enhanced = _spell != null && _spell.IsEnhanced ? "yes" : "no";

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

    static Text CreateGuideTextPanel()
    {
        var anchor = GameObject.Find("ActiveControllerDisplay");
        if (anchor == null)
            return null;

        var parent = anchor.transform.parent;
        if (parent == null)
            return null;

        var go = new GameObject("InputGuideDisplay");
        go.transform.SetParent(parent, false);

        var rect = go.AddComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0f);
        rect.anchorMax = new Vector2(0.5f, 0f);
        rect.pivot = new Vector2(0.5f, 0f);
        rect.anchoredPosition = new Vector2(150f, -220f);
        rect.sizeDelta = new Vector2(620f, 420f);

        var text = go.AddComponent<Text>();
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.fontSize = 22;
        text.color = Color.white;
        text.alignment = TextAnchor.UpperLeft;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.supportRichText = true;

        go.AddComponent<CanvasRenderer>();
        return text;
    }
}
