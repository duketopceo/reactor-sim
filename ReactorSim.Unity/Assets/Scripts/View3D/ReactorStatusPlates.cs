using System;
using ReactorSim;
using TMPro;
using UnityEngine;

// View-legibility U6: the two reactor status plates. One sits on the control-room wall beside the observation window (outside the
// ReactorHall root, so the hall visibility gate never hides it); the other is on the hall deck wall, facing the deck. Each carries one
// world-space TextMeshPro in the shared Inter Bold SDF material: a large state word and one line of POWER, RODS and COOLANT, from
// ReactorStatusModel. The text and the colour are rewritten only when they change. The builders place the two anchors (+Z of an anchor
// points into the wall, as TextMeshPro reads from its -Z side); Apply is public so render prepare can drive the plates without a tick.
public sealed class ReactorStatusPlates : MonoBehaviour
{
    public PlantBridge bridge;
    public Transform windowAnchor;
    public Transform deckAnchor;

    /// <summary>Text box of the window plate, in metres (the builder sizes the backing to match).</summary>
    public const float WindowTextWidthM = 1.24f, WindowTextHeightM = 0.62f;
    /// <summary>Text box of the deck plate, in metres.</summary>
    public const float DeckTextWidthM = 6.6f, DeckTextHeightM = 1.1f;
    /// <summary>The state word is this much larger than the field line.</summary>
    public const int WordSizePercent = 200;

    private const string FontPath = "Fonts & Materials/Inter Bold SDF";
    private TextMeshPro windowText, deckText;
    private string windowShown, deckShown;
    private string plainShown, richShown;
    private PlantWallMapModel.Status windowStatus = (PlantWallMapModel.Status)(-1), deckStatus = (PlantWallMapModel.Status)(-1);

    public string WindowPlateText { get { return windowText != null ? windowText.text : null; } }
    public string DeckPlateText { get { return deckText != null ? deckText.text : null; } }

    private void Awake()
    {
        if (bridge == null) bridge = FindAnyObjectByType<PlantBridge>();
        Bind();
    }

    /// <summary>Creates the live text on each anchor. Throws when an anchor is missing, so a broken scene fails at start.</summary>
    public void Bind()
    {
        if (windowAnchor == null) throw new InvalidOperationException("ReactorStatusPlates: window anchor is not set (rebuild the scene)");
        if (deckAnchor == null) throw new InvalidOperationException("ReactorStatusPlates: deck anchor is not set (rebuild the scene)");
        if (windowText != null) Destroy(windowText.gameObject);
        if (deckText != null) Destroy(deckText.gameObject);
        windowShown = deckShown = null;
        plainShown = richShown = null;
        windowStatus = deckStatus = (PlantWallMapModel.Status)(-1);
        windowText = MakeText(windowAnchor, WindowTextWidthM, WindowTextHeightM);
        deckText = MakeText(deckAnchor, DeckTextWidthM, DeckTextHeightM);
    }

    private static TextMeshPro MakeText(Transform anchor, float width, float height)
    {
        var go = new GameObject("StatusPlateText");
        go.layer = anchor.gameObject.layer;
        go.transform.SetParent(anchor, false);
        var text = go.AddComponent<TextMeshPro>();
        var font = Resources.Load<TMP_FontAsset>(FontPath);
        if (font != null) text.font = font;
        text.richText = true;
        text.enableAutoSizing = true;
        text.fontSizeMin = 0.05f;
        text.fontSizeMax = 2.0f;
        text.alignment = TextAlignmentOptions.Center;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.color = ThemeColors.TextDim;
        text.rectTransform.sizeDelta = new Vector2(width, height);
        text.text = Rich(ReactorStatusModel.PlateText(null));
        return text;
    }

    private void Update()
    {
        if (bridge == null || bridge.Sim == null) return;
        Apply(bridge.GetSnapshot());
    }

    /// <summary>Refreshes both plates from one snapshot (null reads N/M everywhere).</summary>
    public void Apply(PlantSnapshot s)
    {
        if (windowText == null || deckText == null) throw new InvalidOperationException("ReactorStatusPlates.Apply before Bind");
        string plain = ReactorStatusModel.PlateText(s);
        PlantWallMapModel.Status status = ReactorStatusModel.WordStatus(s);
        if (plain != plainShown)
        {
            plainShown = plain;
            richShown = Rich(plain);
        }
        Write(windowText, richShown, status, ref windowShown, ref windowStatus);
        Write(deckText, richShown, status, ref deckShown, ref deckStatus);
    }

    private static void Write(TextMeshPro text, string line, PlantWallMapModel.Status status, ref string shown, ref PlantWallMapModel.Status shownStatus)
    {
        if (shown != line) { text.text = line; shown = line; }
        if (shownStatus != status) { text.color = StatusColour(status); shownStatus = status; }
    }

    // The model text is plain ASCII: word, newline, fields. Only the word line is enlarged.
    internal static string Rich(string plateText)
    {
        int nl = plateText.IndexOf('\n');
        if (nl < 0) return plateText;
        return "<size=" + WordSizePercent + "%>" + plateText.Substring(0, nl) + "</size>" + plateText.Substring(nl);
    }

    private static Color StatusColour(PlantWallMapModel.Status status)
    {
        switch (status)
        {
            case PlantWallMapModel.Status.Normal: return ThemeColors.StatusOk;
            case PlantWallMapModel.Status.Warning: return ThemeColors.StatusCaution;
            case PlantWallMapModel.Status.Alarm: return ThemeColors.StatusCritical;
            default: return ThemeColors.TextDim;
        }
    }
}
