using System.Globalization;
using Il2CppInterop.Runtime;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace SultansGameFxQol.EventSort;

internal enum OverlayPlacement
{
    BelowName,
    AboveCard,
    InsideBottom,
}

internal readonly record struct EventAttribute(string Tag, TagNode TagNode, Sprite Icon, TMP_FontAsset ValueFont);

internal sealed class CardOverlay
{
    private static readonly Color Backing = new(0.035f, 0.027f, 0.018f, 0.69f);
    private static readonly Color Ink = new(1f, 0.93f, 0.78f, 1f);

    private readonly RectTransform root;
    private readonly List<(Image Icon, TextMeshProUGUI Text)> rows = new();

    public CardOverlay(RectTransform card)
    {
        root = CreateRect("Event attributes", card);
        var background = root.gameObject.AddComponent<Image>();
        background.color = Backing;
        background.raycastTarget = false;
    }

    public void Refresh(
        IReadOnlyList<EventAttribute> attributes,
        ReadOnlySpan<int> values,
        OverlayPlacement placement,
        float scale,
        bool compact,
        RectTransform parent)
    {
        const float PairWidth = 0.44f;
        const float PairHeight = 0.125f;
        const float IconWidth = 0.53f;
        const float ValueStart = 0.67f;
        const float SidePadding = 0.035f;
        const float VerticalPadding = 0.0175f;
        const float RowGap = 0.009f;
        const float BelowName = 0.16f;
        const float AboveCardGap = 0.025f;
        const float BottomInset = 0.09f;
        var columns = compact || attributes.Count < 2 || scale > 1.14f ? 1 : 2;
        var rowCount = (attributes.Count + columns - 1) / columns;
        var pairWidth = PairWidth * scale;
        var pairHeight = Mathf.Min(PairHeight * scale, (0.75f - 2 * VerticalPadding - (rowCount - 1) * RowGap) / rowCount);
        var height = 2 * VerticalPadding + rowCount * pairHeight + (rowCount - 1) * RowGap;
        var width = Mathf.Min(0.9f, columns * pairWidth + 2 * SidePadding);
        var left = compact ? SidePadding : (1 - width) / 2;
        var bottom = placement switch
        {
            OverlayPlacement.AboveCard => 1 + AboveCardGap,
            OverlayPlacement.InsideBottom => BottomInset,
            _ => 1 - BelowName - height,
        };

        if (root.parent != parent) root.SetParent(parent, false);
        Place(root, left, bottom, left + width, bottom + height);

        for (var i = 0; i < attributes.Count; i++)
        {
            if (i == rows.Count)
            {
                var image = CreateRect("Attribute icon", root).gameObject.AddComponent<Image>();
                image.preserveAspect = true;
                image.raycastTarget = false;
                var text = CreateText("Attribute value", root, attributes[i].ValueFont);
                text.alignment = TextAlignmentOptions.MidlineLeft;
                rows.Add((image, text));
            }

            var (icon, label) = rows[i];
            var x = (SidePadding + i % columns * (width - 2 * SidePadding) / columns) / width;
            var span = (width - 2 * SidePadding) / (width * columns);
            var top = 1 - (VerticalPadding + i / columns * (pairHeight + RowGap)) / height;
            var y = top - pairHeight / height;
            Place(icon.rectTransform, x, y, x + span * IconWidth, top);
            Place(label.rectTransform, x + span * ValueStart, y, x + span, top);
            icon.sprite = attributes[i].Icon;
            label.font = attributes[i].ValueFont;
            label.fontSizeMax = Mathf.Max(label.fontSizeMin, label.rectTransform.rect.height * 1.23f);
            label.text = values[i].ToString(CultureInfo.InvariantCulture);
            icon.gameObject.SetActive(true);
            label.gameObject.SetActive(true);
        }

        for (var i = attributes.Count; i < rows.Count; i++)
        {
            rows[i].Icon.gameObject.SetActive(false);
            rows[i].Text.gameObject.SetActive(false);
        }

        root.gameObject.SetActive(true);
        root.SetAsLastSibling();
    }

    public CardTagController? FindHoveredTag(Vector2 pointer, Camera? camera, IReadOnlyList<EventAttribute> attributes)
    {
        if (root == null || !root.gameObject.activeInHierarchy) return null;
        if (!RectTransformUtility.RectangleContainsScreenPoint(root, pointer, camera)) return null;

        var count = Math.Min(rows.Count, attributes.Count);
        for (var i = 0; i < count; i++)
        {
            var (icon, label) = rows[i];
            if (!RectTransformUtility.RectangleContainsScreenPoint(icon.rectTransform, pointer, camera)) continue;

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
        text.font = font;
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

internal sealed class EventSortSettings
{
    private const string OutlineWidthProperty = "_OutlineWidth";

    private static readonly Color PanelColor = new(0.07f, 0.05f, 0.035f, 0.98f);
    private static readonly Color TrimColor = new(0.52f, 0.41f, 0.23f, 1f);
    private static readonly Color ButtonColor = new(0.20f, 0.15f, 0.095f, 1f);

    private readonly RectTransform root;
    private readonly TMP_FontAsset font;
    private readonly Material labelMaterial;
    private readonly TextMeshProUGUI scaleLabel;
    private readonly List<(OverlayPlacement Placement, Image Background)> options = new();

    public EventSortSettings(Transform canvas, TMP_FontAsset font, Action<OverlayPlacement> setPlacement, Action<float> adjustScale)
    {
        this.font = font;
        labelMaterial = new Material(font.material);
        if (labelMaterial.HasProperty(OutlineWidthProperty)) labelMaterial.SetFloat(OutlineWidthProperty, 0f);

        labelMaterial.DisableKeyword("UNDERLAY_ON");
        labelMaterial.DisableKeyword("UNDERLAY_INNER");
        labelMaterial.DisableKeyword("GLOW_ON");

        root = CardOverlay.CreateRect("Event card display settings", canvas);
        CardOverlay.Place(root, 0.34f, 0.30f, 0.66f, 0.70f);
        root.gameObject.AddComponent<Image>().color = TrimColor;
        var body = CardOverlay.CreateRect("Panel", root);
        CardOverlay.Place(body, 0.006f, 0.01f, 0.994f, 0.99f);
        body.gameObject.AddComponent<Image>().color = PanelColor;

        AddText(body, "Event card display", 0.05f, 0.81f, 0.95f, 0.96f);
        AddPlacement(body, "Below card name", 0.65f, OverlayPlacement.BelowName, setPlacement);
        AddPlacement(body, "Above card", 0.50f, OverlayPlacement.AboveCard, setPlacement);
        AddPlacement(body, "Inside bottom edge", 0.35f, OverlayPlacement.InsideBottom, setPlacement);

        AddButton(body, "−", 0.11f, 0.18f, 0.26f, 0.30f, () => adjustScale(-1));
        AddButton(body, "+", 0.74f, 0.18f, 0.89f, 0.30f, () => adjustScale(1));
        scaleLabel = AddText(body, "", 0.28f, 0.18f, 0.72f, 0.30f);
        AddButton(body, "Close", 0.31f, 0.025f, 0.69f, 0.14f, Close);
    }

    public bool IsOpen => root != null && root.gameObject.activeSelf;

    public void Open()
    {
        root.gameObject.SetActive(true);
        root.SetAsLastSibling();
    }

    public void Close()
    {
        if (root != null) root.gameObject.SetActive(false);
    }

    public void Destroy()
    {
        if (root != null) Object.Destroy(root.gameObject);
        Object.Destroy(labelMaterial);
    }

    public void Refresh(OverlayPlacement placement, float scale)
    {
        scaleLabel.text = $"Size {scale.ToString("P0", CultureInfo.InvariantCulture)}";
        foreach (var option in options) option.Background.color = option.Placement == placement ? TrimColor : ButtonColor;
    }

    private void AddPlacement(Transform parent, string title, float bottom, OverlayPlacement placement, Action<OverlayPlacement> setPlacement)
    {
        const float Height = 0.12f;
        var background = AddButton(parent, title, 0.10f, bottom, 0.90f, bottom + Height, () => setPlacement(placement));
        options.Add((placement, background));
    }

    private Image AddButton(Transform parent, string title, float left, float bottom, float right, float top, Action action)
    {
        var rect = CardOverlay.CreateRect(title, parent);
        CardOverlay.Place(rect, left, bottom, right, top);
        var image = rect.gameObject.AddComponent<Image>();
        image.color = ButtonColor;
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(DelegateSupport.ConvertDelegate<UnityAction>(action));
        AddText(rect, title, 0.07f, 0.10f, 0.93f, 0.90f);

        return image;
    }

    private TextMeshProUGUI AddText(Transform parent, string title, float left, float bottom, float right, float top)
    {
        var rect = CardOverlay.CreateRect(title, parent);
        CardOverlay.Place(rect, left, bottom, right, top);
        var text = CardOverlay.CreateText("Label", rect, font);
        text.fontSharedMaterial = labelMaterial;
        text.alignment = TextAlignmentOptions.Midline;
        CardOverlay.Place(text.rectTransform, 0, 0, 1, 1);
        text.text = title;

        return text;
    }
}
