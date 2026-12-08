using Il2CppInterop.Runtime;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace SultansGameFxQol;

internal readonly record struct OverlayAttribute(string Tag, TagNode TagNode, Sprite Icon, TMP_FontAsset ValueFont)
{
    public OverlayStat WithValue(string value) => new(Icon, ValueFont, value);
}

internal readonly record struct OverlayStat(Sprite Icon, TMP_FontAsset Font, string Value);

internal sealed class StatOverlay
{
    private const string RequirementHeading = "Req";

    // Every value gets the size at which digits fill the row height and room for this width, so 0, 5 and 10 match on cards of one row height.
    private const string SizingValue = "88";

    // Font size per unit of row height, matching the height-bound size TMP auto-sizing gave single digits.
    private const float MaxFontScale = 1.23f;

    private static readonly Color Backing = new(0.035f, 0.027f, 0.018f, 0.69f);
    private static readonly Color Ink = new(1f, 0.93f, 0.78f, 1f);
    private static readonly Color RequirementInk = new(r: 0.93f, g: 0.33f, b: 0.27f, a: 1f);

    private readonly RectTransform root;
    private readonly List<(Image Icon, TextMeshProUGUI Text)> rows = new();
    private TextMeshProUGUI? requirementHeading;
    private TextMeshProUGUI? measure;
    private float preferredBottom;
    private OverlayPlacement appliedPlacement;

    public StatOverlay(RectTransform card, string name = "Event attributes")
    {
        root = CreateRect(name, card);
        var background = root.gameObject.AddComponent<Image>();
        background.color = Backing;
        background.raycastTarget = false;
    }

    /// <summary>Whether the overlay still exists; it is destroyed with the card visual it is attached to.</summary>
    public bool IsAlive => root != null;
    public RectTransform? VisibleBounds => root != null && root.gameObject.activeInHierarchy ? root : null;

    public void AvoidCardBadge(RectTransform? badge)
    {
        if (VisibleBounds is null) return;

        var bottom = preferredBottom;
        var min = root.anchorMin;
        var max = root.anchorMax;
        var height = max.y - min.y;
        if (badge != null)
        {
            var parent = root.parent.Cast<RectTransform>();
            var rect = parent.rect;
            var lower = parent.InverseTransformPoint(badge.TransformPoint(badge.rect.min));
            var upper = parent.InverseTransformPoint(badge.TransformPoint(badge.rect.max));
            if ((upper.x - rect.xMin) / rect.width > min.x && (lower.x - rect.xMin) / rect.width < max.x)
            {
                var cardBottom = (lower.y - rect.yMin) / rect.height;
                var cardTop = (upper.y - rect.yMin) / rect.height;
                var moveUp = appliedPlacement != OverlayPlacement.BelowName;
                bottom = OverlayLayout.AvoidCardBadge(preferredBottom, height, cardBottom, cardTop, moveUp);
            }
        }

        if (!Mathf.Approximately(bottom, min.y)) Place(root, min.x, bottom, max.x, bottom + height);
    }

    /// <summary>Whether the hand overlaps its cards at this count, which narrows overlays to one column.</summary>
    public static bool IsCompactHand(Component hand, int cardCount)
    {
        var layout = hand.GetComponent<HandCardsController>();

        return layout != null && cardCount > layout.minFullCount;
    }

    /// <summary>Whether an overlay can be laid out on the parent: text needs an active parent, and layout needs its size.</summary>
    public static bool IsReady(RectTransform parent) => parent.gameObject.activeInHierarchy && parent.rect.size is { x: > 0, y: > 0 };

    public static bool AnyReady(List<RectTransform> parents)
    {
        foreach (var parent in parents)
        {
            if (parent != null && IsReady(parent)) return true;
        }

        return false;
    }

    /// <summary>
    /// Lays out stats in rows; stats from <paramref name="requirementStart"/> on follow a requirement heading in <paramref name="headingFont"/>.
    /// </summary>
    /// <returns>False, with the overlay hidden, when there are no stats or the parent is inactive or has no size yet.</returns>
    public bool Refresh(
        IReadOnlyList<OverlayStat> stats,
        int requirementStart,
        OverlayPreset preset,
        TMP_FontAsset? headingFont = null)
    {
        if (requirementStart < stats.Count && headingFont == null)
            throw new ArgumentNullException(nameof(headingFont), "Requirements need a heading font.");

        var (parent, placement, scale, cardName, compact, fitSingleValue) = preset;
        if (stats.Count == 0 || !IsReady(parent))
        {
            root.gameObject.SetActive(false);
            return false;
        }

        if (root.parent != parent) root.SetParent(parent, false);

        // Text created under an inactive object wakes later, and TMP's Awake would then reset the settings made here.
        root.gameObject.SetActive(true);

        for (var i = rows.Count; i < stats.Count; i++)
        {
            var image = CreateRect("Attribute icon", root).gameObject.AddComponent<Image>();
            image.preserveAspect = true;
            image.raycastTarget = false;
            var text = CreateText("Attribute value", root, stats[i].Font);
            text.alignment = TextAlignmentOptions.MidlineLeft;
            text.enableAutoSizing = false;
            rows.Add((image, text));
        }

        // Text is measured on a label that is never shown, so measured strings cannot reach the screen.
        if (measure == null)
        {
            measure = CreateText("Measurement", root, stats[0].Font);
            measure.enableAutoSizing = false;
            measure.color = Color.clear;
        }

        var size = parent.rect.size;
        var gains = requirementStart;
        var requirements = stats.Count - gains;
        var (valueFontScale, valueWidthScale) = MeasureValues(measure, stats, fitSingleValue);
        const float belowName = 0.16f;
        const float nameGap = 0.01f;
        float? nameBottom = null;
        if (cardName != null && placement != OverlayPlacement.AboveCard)
            nameBottom = Mathf.Min(1 - belowName, FindNameBottom(cardName, parent, measure) - nameGap);

        var layout = OverlayLayout.Measure(size.x, size.y, placement, scale, nameBottom, compact, gains, requirements, valueWidthScale);
        var left = layout.Left;
        var bottom = layout.Bottom;
        var width = layout.Width;
        var height = layout.Height;
        var rowHeight = layout.RowHeight;
        var valueSize = valueFontScale * rowHeight;
        preferredBottom = bottom;
        appliedPlacement = placement;
        Place(root, left, bottom, left + width / size.x, bottom + height / size.y);

        for (var i = 0; i < stats.Count; i++)
        {
            var (icon, label) = rows[i];
            var requirement = i >= gains;
            var index = requirement ? i - gains : i;
            var (row, iconX, valueX) = layout.Position(index, requirement);
            PlaceInRow(icon.rectTransform, row, iconX, rowHeight);
            PlaceInRow(label.rectTransform, row, valueX, layout.ValueWidth);
            icon.sprite = stats[i].Icon;
            GameAssets.SetFont(label, stats[i].Font);
            label.fontSize = valueSize;
            label.text = stats[i].Value;
            icon.gameObject.SetActive(true);
            label.gameObject.SetActive(true);
        }

        for (var i = stats.Count; i < rows.Count; i++)
        {
            rows[i].Icon.gameObject.SetActive(false);
            rows[i].Text.gameObject.SetActive(false);
        }

        if (requirements > 0)
        {
            if (requirementHeading == null)
            {
                requirementHeading = CreateText("Requirement heading", root, headingFont!);
                requirementHeading.alignment = TextAlignmentOptions.MidlineLeft;
                requirementHeading.color = RequirementInk;
                requirementHeading.text = RequirementHeading;
            }

            var headingWidth = width - 2 * layout.PadX;
            PlaceInRow(requirementHeading.rectTransform, layout.GainRows, layout.PadX, headingWidth);
            GameAssets.SetFont(requirementHeading, headingFont!);
            requirementHeading.fontSizeMax = Mathf.Max(requirementHeading.fontSizeMin, rowHeight * MaxFontScale);
            requirementHeading.gameObject.SetActive(true);
        }
        else if (requirementHeading != null)
        {
            requirementHeading.gameObject.SetActive(false);
        }

        root.SetAsLastSibling();

        return true;

        void PlaceInRow(
            RectTransform rect,
            int row,
            float x,
            float rowWidth)
        {
            var rowTop = height - layout.PadY - row * (rowHeight + layout.GapY);
            var anchorLeft = x / width;
            var anchorBottom = (rowTop - rowHeight) / height;
            var anchorRight = (x + rowWidth) / width;
            var anchorTop = rowTop / height;
            Place(rect, anchorLeft, anchorBottom, anchorRight, anchorTop);
        }
    }

    /// <summary>Returns the bottom of the card name's area as a fraction of the parent's height, or 1 when it is unknown.</summary>
    /// <remarks>
    /// The area holds two lines at the size a two-line name would take, whatever the name, so stats line up across cards whether names wrap or
    /// shrink to fit.
    /// </remarks>
    private static float FindNameBottom(TMP_Text? name, RectTransform parent, TMP_Text measure)
    {
        if (name == null || !name.isActiveAndEnabled || name.font == null) return 1;

        GameAssets.SetFont(measure, name.font);
        measure.lineSpacing = name.lineSpacing;
        var height = MeasureTwoLines(name.enableAutoSizing ? name.fontSizeMax : name.fontSize);
        var rect = name.rectTransform.rect;
        var margin = name.margin;
        var top = rect.yMax - margin.y;
        var bottom = rect.yMin + margin.w;

        // An auto-sized name shrinks to fit its text area, but not below its smallest size, and overflows the area at that size.
        if (name.enableAutoSizing) height = Mathf.Clamp(top - bottom, MeasureTwoLines(name.fontSizeMin), height);

        // A top-aligned name grows down from the top of its text area, a middle-aligned one both ways and a bottom-aligned one up.
        var areaBottom = name.verticalAlignment switch
        {
            VerticalAlignmentOptions.Top => top - height,
            VerticalAlignmentOptions.Bottom => bottom,
            _ => (top + bottom - height) / 2,
        };

        var local = parent.InverseTransformPoint(name.rectTransform.TransformPoint(new Vector3(0, areaBottom)));
        var area = parent.rect;

        return (local.y - area.yMin) / area.height;

        float MeasureTwoLines(float size)
        {
            measure.fontSize = size;

            return measure.GetPreferredValues("A\nA").y;
        }
    }

    /// <summary>Returns the value font size and the value width, both per unit of row height.</summary>
    /// <remarks>Card columns reserve two digits across cards. A single slot reward can center at its measured width.</remarks>
    private static (float FontScale, float ValueWidthScale) MeasureValues(TMP_Text label, IReadOnlyList<OverlayStat> stats, bool fitSingleValue)
    {
        // Preferred sizes scale linearly with the font size, so measurements at one size cover every row height.
        const float ReferenceSize = 100f;
        label.fontSize = ReferenceSize;
        GameAssets.SetFont(label, stats[0].Font);
        var reference = label.GetPreferredValues(SizingValue);
        var fontScale = reference.y > 0 ? Mathf.Min(MaxFontScale, ReferenceSize / reference.y) : MaxFontScale;

        var widest = 0f;

        // Indexing avoids boxing the list's enumerator through the interface.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var i = 0; i < stats.Count; i++)
        {
            if (stats[i].Value.Length == 0) continue;

            GameAssets.SetFont(label, stats[i].Font);
            widest = Mathf.Max(widest, label.GetPreferredValues(stats[i].Value).x);
        }

        if (widest > 0 && (!fitSingleValue || stats.Count > 1)) widest = Mathf.Max(widest, reference.x);

        return (fontScale, widest / ReferenceSize * fontScale);
    }

    public CardTagController? FindHoveredTag(Vector2 pointer, Camera? camera, IReadOnlyList<OverlayAttribute> attributes)
    {
        if (root == null || !root.gameObject.activeInHierarchy) return null;
        if (!RectTransformUtility.RectangleContainsScreenPoint(root, pointer, camera)) return null;

        var count = Math.Min(rows.Count, attributes.Count);
        for (var i = 0; i < count; i++)
        {
            var (icon, label) = rows[i];
            if (!icon.gameObject.activeSelf || !RectTransformUtility.RectangleContainsScreenPoint(icon.rectTransform, pointer, camera)) continue;

            // Give the event panel a native tag attached to the actual icon so it can position its own tooltip.
            var tag = icon.GetComponent<CardTagController>();
            if (tag == null)
            {
                tag = icon.gameObject.AddComponent<CardTagController>();
                tag.image = icon;
                tag.textValue = label;
            }

            tag._tag = attributes[i].Tag;
            tag._tagNode = attributes[i].TagNode;

            return tag;
        }

        return null;
    }

    public void SetVisible(bool visible)
    {
        if (root != null && root.gameObject.activeSelf != visible) root.gameObject.SetActive(visible);
    }

    public void Destroy()
    {
        if (root != null) Object.Destroy(root.gameObject);
    }

    internal static RectTransform CreateRect(string name, Transform parent)
    {
        var element = new GameObject(name, Il2CppType.Of<RectTransform>());
        try
        {
            var rect = element.GetComponent<RectTransform>();
            rect.SetParent(parent, false);

            return rect;
        }
        catch
        {
            Object.Destroy(element);
            throw;
        }
    }

    internal static void Place(RectTransform rect, float left, float bottom, float right, float top)
    {
        rect.anchorMin = new Vector2(left, bottom);
        rect.anchorMax = new Vector2(right, top);
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    internal static TextMeshProUGUI CreateText(string name, RectTransform parent, TMP_FontAsset font)
    {
        var text = CreateRect(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
        GameAssets.SetFont(text, font);
        text.color = Ink;
        text.raycastTarget = false;
        text.alignment = TextAlignmentOptions.Center;
        text.enableAutoSizing = true;
        text.fontSizeMin = 4;
        text.fontSizeMax = 220;
        text.enableWordWrapping = false;

        return text;
    }
}
