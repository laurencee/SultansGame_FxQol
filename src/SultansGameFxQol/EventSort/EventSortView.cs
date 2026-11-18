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
    internal sealed record ControlStyle(TMP_FontAsset Font, Material Material, FontStyles Style, FontWeight Weight, float Spacing);

    private const string OutlineWidthProperty = "_OutlineWidth";
    private const float PanelHalfHeight = 0.20f;
    private const float MaxCanvasWidthFraction = 0.95f;
    private const float TitleHeight = 0.10f;
    private const float ToggleHeight = 0.09f;
    private const float PlacementHeadingHeight = 0.09f;
    private const float ControlHeight = 0.08f;
    private const float RowGap = 0.019f;
    private const float VerticalInset = 0.032f;
    private const float ControlFontSizeFraction = 0.058f;
    private const float HeadingInkHeightFraction = 0.82f;
    private const float FontFitMargin = 0.98f;

    private static readonly Color PanelColor = new(0.07f, 0.05f, 0.035f, 0.98f);
    private static readonly Color TrimColor = new(0.52f, 0.41f, 0.23f, 1f);
    private static readonly Color ButtonColor = new(0.20f, 0.15f, 0.095f, 1f);

    private readonly RectTransform root = null!;
    private readonly RectTransform canvasRect;
    private readonly TMP_FontAsset font;
    private readonly TMP_FontAsset titleFont;
    private readonly Material labelMaterial = null!;
    private readonly Material headingMaterial = null!;
    private readonly FontStyles controlStyle;
    private readonly FontWeight controlWeight;
    private readonly float controlSpacing;
    private readonly TextMeshProUGUI scaleLabel;
    private readonly List<(OverlayPlacement Placement, Image Background)> options = new();
    private readonly List<Button> displayButtons = new();
    private readonly List<TextMeshProUGUI> controlLabels = new();
    private readonly List<TextMeshProUGUI> headings = new();
    private readonly (Toggle Toggle, TextMeshProUGUI Caption) sortToggle;
    private readonly (Toggle Toggle, TextMeshProUGUI Caption) charactersToggle;
    private (OverlayPlacement, float, bool, bool, bool, bool)? displayedSettings;
    private Vector2 fittedCanvasSize;

    public EventSortSettings(
        Transform canvas,
        TMP_FontAsset font,
        TMP_FontAsset titleFont,
        ControlStyle? nativeControl,
        Action<OverlayPlacement> setPlacement,
        Action<float> adjustScale,
        Action<bool> setSort,
        Action<bool> setCharacters)
    {
        this.font = font;
        this.titleFont = titleFont;
        controlStyle = nativeControl?.Style ?? FontStyles.Normal;
        controlWeight = nativeControl?.Weight ?? FontWeight.Regular;
        controlSpacing = nativeControl?.Spacing ?? 0f;
        var rowTop = 1 - VerticalInset;

        try
        {
            labelMaterial = nativeControl?.Material ?? CreateLabelMaterial(font);
            headingMaterial = CreateLabelMaterial(titleFont);
            canvasRect = canvas.Cast<RectTransform>();

            root = CardOverlay.CreateRect("QoL settings", canvas);
            CardOverlay.Place(root, 0, 0.5f - PanelHalfHeight, 1, 0.5f + PanelHalfHeight);
            root.gameObject.AddComponent<Image>().color = TrimColor;
            var body = CardOverlay.CreateRect("Panel", root);
            CardOverlay.Place(body, 0.006f, 0.01f, 0.994f, 0.99f);
            body.gameObject.AddComponent<Image>().color = PanelColor;

            var titleBottom = TakeRow(TitleHeight, VerticalInset);
            AddHeading(body, "Fx QoL settings", titleBottom, titleBottom + TitleHeight);
            sortToggle = AddToggle(body, "Event Sort", TakeRow(ToggleHeight), setSort);
            charactersToggle = AddToggle(body, "Event character labels", TakeRow(ToggleHeight), setCharacters);
            var placementBottom = TakeRow(PlacementHeadingHeight);
            AddHeading(body, "Card attribute placement", placementBottom, placementBottom + PlacementHeadingHeight);
            AddPlacement(body, "Below card name", TakeRow(ControlHeight), OverlayPlacement.BelowName, setPlacement);
            AddPlacement(body, "Above card", TakeRow(ControlHeight), OverlayPlacement.AboveCard, setPlacement);
            AddPlacement(body, "Inside bottom edge", TakeRow(ControlHeight), OverlayPlacement.InsideBottom, setPlacement);

            var scaleBottom = TakeRow(ControlHeight);
            var scaleTop = scaleBottom + ControlHeight;
            var smaller = AddButton(body, "−", 0.10f, scaleBottom, 0.25f, scaleTop, () => adjustScale(-1));
            var bigger = AddButton(body, "+", 0.75f, scaleBottom, 0.90f, scaleTop, () => adjustScale(1));
            displayButtons.Add(smaller.GetComponent<Button>());
            displayButtons.Add(bigger.GetComponent<Button>());
            scaleLabel = AddText(body, "", 0.28f, scaleBottom, 0.72f, scaleTop);
            var closeBottom = TakeRow(ControlHeight);
            AddButton(body, "Close", 0.31f, closeBottom, 0.69f, closeBottom + ControlHeight, Close);

            // Hide only once built: Unity defers Awake on inactive objects, and TMP's Awake would then reset the labels' wrapping and size
            // limits, so each fit would measure wrapped text and narrow the panel further.
            root.gameObject.SetActive(false);
        }
        catch
        {
            Destroy();
            throw;
        }

        float TakeRow(float height, float gap = RowGap)
        {
            var bottom = rowTop - height;
            rowTop = bottom - gap;

            return bottom;
        }
    }

    public bool Exists => root != null;
    public bool IsOpen => Exists && root.gameObject.activeSelf;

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
        Object.Destroy(headingMaterial);
        Object.Destroy(labelMaterial);
    }

    public void Refresh(
        OverlayPlacement placement,
        float scale,
        bool sortEnabled,
        bool sortAvailable,
        bool charactersEnabled,
        bool charactersAvailable)
    {
        var current = (placement, scale, sortEnabled, sortAvailable, charactersEnabled, charactersAvailable);
        var canvasSize = canvasRect.rect.size;
        if (displayedSettings == current && fittedCanvasSize == canvasSize) return;

        displayedSettings = current;
        var size = $"Size {scale.ToString("P0", CultureInfo.InvariantCulture)}";
        scaleLabel.text = size;
        SetToggle(sortToggle, "Event Sort", sortEnabled, sortAvailable);
        SetToggle(charactersToggle, "Event character labels", charactersEnabled, charactersAvailable);
        foreach (var button in displayButtons) button.interactable = sortEnabled && sortAvailable;
        foreach (var option in options) option.Background.color = option.Placement == placement ? TrimColor : ButtonColor;

        FitPanel(canvasSize);
    }

    private void FitPanel(Vector2 canvasSize)
    {
        if (canvasSize.x <= 0 || canvasSize.y <= 0) return;

        var panelHeight = canvasSize.y * (2 * PanelHalfHeight);
        var targetSize = panelHeight * ControlFontSizeFraction;
        var controlScale = 1f;
        var controlWidth = 0f;

        foreach (var label in controlLabels)
        {
            var (width, heightScale) = MeasureLabel(label, targetSize, panelHeight * FontFitMargin);
            controlWidth = Mathf.Max(controlWidth, width);
            controlScale = Mathf.Min(controlScale, heightScale);
        }

        var panelWidth = controlWidth * controlScale;
        foreach (var heading in headings)
        {
            var (width, heightScale) = MeasureLabel(heading, heading.fontSizeMax, panelHeight * HeadingInkHeightFraction);
            heading.fontSize *= heightScale;
            panelWidth = Mathf.Max(panelWidth, width * heightScale);
        }

        var widthLimit = canvasSize.x * MaxCanvasWidthFraction;
        var widthScale = panelWidth > widthLimit ? widthLimit / panelWidth : 1f;

        foreach (var label in controlLabels) label.fontSize = targetSize * controlScale * widthScale;
        foreach (var heading in headings) heading.fontSize *= widthScale;

        var halfWidth = Mathf.Min(panelWidth, widthLimit) / (2 * canvasSize.x);
        CardOverlay.Place(
            root,
            0.5f - halfWidth,
            0.5f - PanelHalfHeight,
            0.5f + halfWidth,
            0.5f + PanelHalfHeight);
        fittedCanvasSize = canvasSize;
    }

    private (float Width, float HeightScale) MeasureLabel(TextMeshProUGUI label, float size, float inkHeight)
    {
        // Every label is stretched between anchors with zero offsets. Measure without depending on the current panel width.
        var fraction = Vector2.one;
        for (var rect = label.rectTransform; rect != root; rect = rect.parent.Cast<RectTransform>())
            fraction = Vector2.Scale(fraction, rect.anchorMax - rect.anchorMin);

        label.fontSize = size;
        label.ForceMeshUpdate();
        var ink = label.textBounds.size;
        var heightScale = ink.y > 0 ? Mathf.Min(1, inkHeight * fraction.y / ink.y) : 1f;

        return (ink.x / (fraction.x * FontFitMargin), heightScale);
    }

    private (Toggle, TextMeshProUGUI) AddToggle(Transform parent, string title, float bottom, Action<bool> setEnabled)
    {
        var rect = CardOverlay.CreateRect(title, parent);
        CardOverlay.Place(rect, 0.10f, bottom, 0.90f, bottom + ToggleHeight);
        var buttonImage = rect.gameObject.AddComponent<Image>();
        buttonImage.color = ButtonColor;
        var box = CardOverlay.CreateRect("Checkbox", rect);
        CardOverlay.Place(box, 0.05f, 0.16f, 0.11f, 0.84f);
        box.gameObject.AddComponent<Image>().color = TrimColor;
        var mark = CardOverlay.CreateRect("Check mark", box);
        CardOverlay.Place(mark, 0.23f, 0.23f, 0.77f, 0.77f);
        var check = mark.gameObject.AddComponent<Image>();
        check.color = new Color(1f, 0.93f, 0.78f, 1f);
        check.raycastTarget = false;
        var caption = AddText(rect, title, 0.17f, 0.08f, 0.94f, 0.92f);
        caption.alignment = TextAlignmentOptions.MidlineLeft;

        var toggle = rect.gameObject.AddComponent<Toggle>();
        toggle.targetGraphic = buttonImage;
        toggle.graphic = check;
        toggle.onValueChanged.AddListener(DelegateSupport.ConvertDelegate<UnityAction<bool>>(setEnabled));

        return (toggle, caption);
    }

    private static void SetToggle((Toggle Toggle, TextMeshProUGUI Caption) control, string title, bool enabled, bool available)
    {
        control.Toggle.interactable = available;
        control.Toggle.SetIsOnWithoutNotify(enabled && available);
        control.Caption.text = available ? title : $"{title} (unavailable)";
    }

    private void AddPlacement(Transform parent, string title, float bottom, OverlayPlacement placement, Action<OverlayPlacement> setPlacement)
    {
        var background = AddButton(parent, title, 0.10f, bottom, 0.90f, bottom + ControlHeight, () => setPlacement(placement));
        options.Add((placement, background));
        displayButtons.Add(background.GetComponent<Button>());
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

    private TextMeshProUGUI AddText(Transform parent, string title, float left, float bottom, float right, float top, bool heading = false)
    {
        var rect = CardOverlay.CreateRect(title, parent);
        CardOverlay.Place(rect, left, bottom, right, top);
        var text = CardOverlay.CreateText("Label", rect, heading ? titleFont : font);
        text.fontSharedMaterial = heading ? headingMaterial : labelMaterial;
        text.enableAutoSizing = false;
        text.overflowMode = TextOverflowModes.Overflow;
        if (heading)
        {
            headings.Add(text);
        }
        else
        {
            text.fontStyle = controlStyle;
            text.fontWeight = controlWeight;
            text.characterSpacing = controlSpacing;
            controlLabels.Add(text);
        }

        text.alignment = TextAlignmentOptions.Midline;
        CardOverlay.Place(text.rectTransform, 0, 0, 1, 1);
        text.text = title;

        return text;
    }

    private void AddHeading(Transform parent, string title, float bottom, float top)
    {
        AddText(parent, title, 0.05f, bottom, 0.95f, top, heading: true);
    }

    private static Material CreateLabelMaterial(TMP_FontAsset font)
    {
        var material = new Material(font.material);
        try
        {
            if (material.HasProperty(OutlineWidthProperty)) material.SetFloat(OutlineWidthProperty, 0f);

            material.DisableKeyword("UNDERLAY_ON");
            material.DisableKeyword("UNDERLAY_INNER");
            material.DisableKeyword("GLOW_ON");

            return material;
        }
        catch
        {
            Object.Destroy(material);
            throw;
        }
    }
}
