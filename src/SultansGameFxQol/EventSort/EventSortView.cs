using System.Globalization;
using Il2CppInterop.Runtime;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace SultansGameFxQol.EventSort;

internal sealed class EventSortSettings
{
    internal sealed record ControlStyle(TMP_FontAsset Font, Material Material, FontStyles Style, FontWeight Weight, float Spacing);

    internal readonly record struct FeatureState(bool Enabled, bool Available);

    private const string SortTitle = "Event Sort";
    private const string CharactersTitle = "Event character labels";
    private const string BookStatsTitle = "Book stats";
    private const string SlotRewardsTitle = "Slot Reward Preview";
    private const string OutlineWidthProperty = "_OutlineWidth";
    private const float PanelHalfHeight = 0.25f;
    private const float MaxCanvasWidthFraction = 0.95f;
    private const float TitleHeight = 0.08f;
    private const float ToggleHeight = 0.072f;
    private const float PlacementHeadingHeight = 0.072f;
    private const float ControlHeight = 0.064f;
    private const float RowGap = 0.015f;
    private const float VerticalInset = 0.03f;
    private const float ControlFontSizeFraction = 0.0464f;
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
    private readonly (Toggle Toggle, TextMeshProUGUI Caption) booksToggle;
    private readonly (Toggle Toggle, TextMeshProUGUI Caption) slotRewardsToggle;
    private (OverlayPlacement, float, FeatureState, FeatureState, FeatureState, FeatureState)? displayedSettings;
    private Vector2 fittedCanvasSize;

    public EventSortSettings(
        Transform canvas,
        TMP_FontAsset font,
        TMP_FontAsset titleFont,
        ControlStyle? nativeControl,
        Action<OverlayPlacement> setPlacement,
        Action<float> adjustScale,
        Action<bool> setSort,
        Action<bool> setCharacters,
        Action<bool> setBooks,
        Action<bool> setSlotRewards)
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

            root = StatOverlay.CreateRect("QoL settings", canvas);
            StatOverlay.Place(root, 0, 0.5f - PanelHalfHeight, 1, 0.5f + PanelHalfHeight);
            root.gameObject.AddComponent<Image>().color = TrimColor;
            var body = StatOverlay.CreateRect("Panel", root);
            StatOverlay.Place(body, 0.006f, 0.01f, 0.994f, 0.99f);
            body.gameObject.AddComponent<Image>().color = PanelColor;

            var titleBottom = TakeRow(TitleHeight, VerticalInset);
            AddHeading(body, "Fx QoL settings", titleBottom, titleBottom + TitleHeight);
            sortToggle = AddToggle(body, SortTitle, TakeRow(ToggleHeight), setSort);
            charactersToggle = AddToggle(body, CharactersTitle, TakeRow(ToggleHeight), setCharacters);
            booksToggle = AddToggle(body, BookStatsTitle, TakeRow(ToggleHeight), setBooks);
            slotRewardsToggle = AddToggle(body, SlotRewardsTitle, TakeRow(ToggleHeight), setSlotRewards);
            var placementBottom = TakeRow(PlacementHeadingHeight);
            AddHeading(body, "Overlay placement", placementBottom, placementBottom + PlacementHeadingHeight);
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
        FeatureState sort,
        FeatureState characters,
        FeatureState books,
        FeatureState slotRewards)
    {
        var current = (placement, scale, sort, characters, books, slotRewards);
        var canvasSize = canvasRect.rect.size;
        if (displayedSettings == current && fittedCanvasSize == canvasSize) return;

        displayedSettings = current;
        var size = $"Size {scale.ToString("P0", CultureInfo.InvariantCulture)}";
        scaleLabel.text = size;
        SetToggle(sortToggle, SortTitle, sort);
        SetToggle(charactersToggle, CharactersTitle, characters);
        SetToggle(booksToggle, BookStatsTitle, books);
        SetToggle(slotRewardsToggle, SlotRewardsTitle, slotRewards);
        var overlaysShown = sort is { Enabled: true, Available: true } || books is { Enabled: true, Available: true }
            || slotRewards is { Enabled: true, Available: true };
        foreach (var button in displayButtons) button.interactable = overlaysShown;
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
        StatOverlay.Place(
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
        var rect = StatOverlay.CreateRect(title, parent);
        StatOverlay.Place(rect, 0.10f, bottom, 0.90f, bottom + ToggleHeight);
        var buttonImage = rect.gameObject.AddComponent<Image>();
        buttonImage.color = ButtonColor;
        var box = StatOverlay.CreateRect("Checkbox", rect);
        StatOverlay.Place(box, 0.05f, 0.16f, 0.11f, 0.84f);
        box.gameObject.AddComponent<Image>().color = TrimColor;
        var mark = StatOverlay.CreateRect("Check mark", box);
        StatOverlay.Place(mark, 0.23f, 0.23f, 0.77f, 0.77f);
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

    private static void SetToggle((Toggle Toggle, TextMeshProUGUI Caption) control, string title, FeatureState state)
    {
        control.Toggle.interactable = state.Available;
        control.Toggle.SetIsOnWithoutNotify(state is { Enabled: true, Available: true });
        control.Caption.text = state.Available ? title : $"{title} (unavailable)";
    }

    private void AddPlacement(Transform parent, string title, float bottom, OverlayPlacement placement, Action<OverlayPlacement> setPlacement)
    {
        var background = AddButton(parent, title, 0.10f, bottom, 0.90f, bottom + ControlHeight, () => setPlacement(placement));
        options.Add((placement, background));
        displayButtons.Add(background.GetComponent<Button>());
    }

    private Image AddButton(Transform parent, string title, float left, float bottom, float right, float top, Action action)
    {
        var rect = StatOverlay.CreateRect(title, parent);
        StatOverlay.Place(rect, left, bottom, right, top);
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
        var rect = StatOverlay.CreateRect(title, parent);
        StatOverlay.Place(rect, left, bottom, right, top);
        var text = StatOverlay.CreateText("Label", rect, heading ? titleFont : font);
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
        StatOverlay.Place(text.rectTransform, 0, 0, 1, 1);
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
