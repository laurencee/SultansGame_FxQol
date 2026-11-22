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

internal readonly record struct OverlayStat(Sprite Icon, TMP_FontAsset Font, string Value);

internal sealed class CardOverlay
{
    private const string RequirementHeading = "Req";

    // Every value gets the size at which digits fill the row height and room for this width, so 0, 5 and 10 match on cards of one row height.
    private const string SizingValue = "88";

    // Font size per unit of row height, matching the height-bound size TMP auto-sizing gave single digits.
    private const float MaxFontScale = 1.23f;

    // Space between an icon and its value, and between pairs in a row, per unit of row height.
    private const float ValueGapScale = 0.08f;
    private const float PairGapScale = 0.12f;

    private static readonly Color Backing = new(0.035f, 0.027f, 0.018f, 0.69f);
    private static readonly Color Ink = new(1f, 0.93f, 0.78f, 1f);
    private static readonly Color RequirementInk = new(r: 0.93f, g: 0.33f, b: 0.27f, a: 1f);

    private readonly RectTransform root;
    private readonly List<(Image Icon, TextMeshProUGUI Text)> rows = new();
    private TextMeshProUGUI? requirementHeading;
    private TextMeshProUGUI? measure;

    public CardOverlay(RectTransform card, string name = "Event attributes")
    {
        root = CreateRect(name, card);
        var background = root.gameObject.AddComponent<Image>();
        background.color = Backing;
        background.raycastTarget = false;
    }

    /// <summary>Whether the overlay still exists; it is destroyed with the card visual it is attached to.</summary>
    public bool IsAlive => root != null;

    public static RectTransform FindParent(CardController controller, OverlayPlacement placement)
    {
        // The controller's hover bounds extend beyond the rendered card and grow while it is hovered.
        var render = controller.cardRender;
        if (placement == OverlayPlacement.AboveCard)
        {
            var frame = render == null ? null : render.bg;
            return frame != null ? frame.rectTransform : controller.rect;
        }

        // The card visual holds the art and name and keeps its size while hovered, so overlays on it stay in place on the card.
        var visual = render == null ? null : render.GetComponent<RectTransform>();

        return visual != null ? visual : controller.rect;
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

    public static TMP_Text? FindCardName(CardController controller)
    {
        var render = controller.cardRender;

        return render == null ? null : render.text;
    }

    /// <summary>
    /// Lays out stats in rows; stats from <paramref name="requirementStart"/> on follow a requirement heading in <paramref name="headingFont"/>.
    /// </summary>
    /// <returns>False, with the overlay hidden, when there are no stats or the parent is inactive or has no size yet.</returns>
    public bool Refresh(
        IReadOnlyList<OverlayStat> stats,
        int requirementStart,
        OverlayPlacement placement,
        float scale,
        bool compact,
        RectTransform parent,
        TMP_Text? cardName,
        TMP_FontAsset? headingFont = null)
    {
        if (requirementStart < stats.Count && headingFont == null)
            throw new ArgumentNullException(nameof(headingFont), "Requirements need a heading font.");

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

        // Size in the card's units: rows keep their height and each pair holds a square icon and room for two digits or the card's widest value.
        const float RowHeight = 0.125f;
        const float MaxWidth = 0.9f;
        const float SidePadding = 0.035f;
        const float VerticalPadding = 0.0175f;
        const float RowGap = 0.009f;
        var cardSize = parent.rect.size;
        var gains = requirementStart;
        var requirements = stats.Count - requirementStart;
        var (valueFontScale, valueWidthScale) = MeasureValues(measure, stats);
        var pairWidthScale = 1 + ValueGapScale + valueWidthScale;
        var padX = SidePadding * cardSize.x;
        var padY = VerticalPadding * cardSize.y;
        var gapY = RowGap * cardSize.y;
        var maxWidth = MaxWidth * cardSize.x;
        var rowHeight = RowHeight * scale * cardSize.y;

        const float BelowName = 0.16f;
        const float NameGap = 0.01f;
        var nameBottom = placement == OverlayPlacement.AboveCard ? 1 : Mathf.Min(1 - BelowName, FindNameBottom(cardName, parent, measure) - NameGap);

        // Overlays on the card grow over its art but not its name; when one column no longer fits, they use whichever column count keeps rows
        // larger.
        const float MaxAboveHeight = 1f;
        const float MaxInsideHeight = 0.75f;
        const float BottomMargin = 0.02f;
        const float BottomInset = 0.09f;
        var maxHeight = placement switch
        {
            OverlayPlacement.AboveCard => MaxAboveHeight,
            OverlayPlacement.InsideBottom => Mathf.Min(MaxInsideHeight, nameBottom - BottomInset),
            _ => nameBottom - BottomMargin,
        } * cardSize.y;

        var fit = FitRowHeight(1);
        var columns = !compact && fit < rowHeight && FitRowHeight(2) > fit ? 2 : 1;
        rowHeight = Mathf.Clamp(FitRowHeight(columns), 0, rowHeight);
        var gainRows = GainRows(columns);
        var rowCount = RowCount(columns);
        var pairWidth = pairWidthScale * rowHeight;
        var pairStep = (pairWidthScale + PairGapScale) * rowHeight;
        var valueOffset = (1 + ValueGapScale) * rowHeight;
        var width = RowWidthScale(columns) * rowHeight + 2 * padX;
        var height = rowCount * rowHeight + (rowCount - 1) * gapY + 2 * padY;

        const float AboveCardGap = 0.025f;
        var left = (1 - width / cardSize.x) / 2;
        var bottom = placement switch
        {
            OverlayPlacement.AboveCard => 1 + AboveCardGap,
            OverlayPlacement.InsideBottom => BottomInset,
            _ => nameBottom - height / cardSize.y,
        };

        var right = left + width / cardSize.x;
        var top = bottom + height / cardSize.y;
        Place(root, left, bottom, right, top);

        var valueSize = valueFontScale * rowHeight;
        var valueWidth = pairWidth - valueOffset;

        for (var i = 0; i < stats.Count; i++)
        {
            var (icon, label) = rows[i];
            var requirement = i >= gains;
            var index = requirement ? i - gains : i;
            var row = requirement ? gainRows + 1 + index / columns : index / columns;
            var x = padX + index % columns * pairStep;
            var valueX = x + valueOffset;
            PlaceInRow(icon.rectTransform, row, x, rowHeight);
            PlaceInRow(label.rectTransform, row, valueX, valueWidth);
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

            var headingWidth = width - 2 * padX;
            PlaceInRow(requirementHeading.rectTransform, gainRows, padX, headingWidth);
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

        float RowWidthScale(int pairs) => pairs * pairWidthScale + (pairs - 1) * PairGapScale;

        int GainRows(int columnCount) => (gains + columnCount - 1) / columnCount;

        int RowCount(int columnCount) => GainRows(columnCount) + (requirements == 0 ? 0 : 1 + (requirements + columnCount - 1) / columnCount);

        float FitRowHeight(int columnCount)
        {
            var count = RowCount(columnCount);
            var heightFit = (maxHeight - 2 * padY - (count - 1) * gapY) / count;
            var widthFit = (maxWidth - 2 * padX) / RowWidthScale(columnCount);

            return Mathf.Min(heightFit, widthFit);
        }

        void PlaceInRow(
            RectTransform rect,
            int row,
            float x,
            float rowWidth)
        {
            var rowTop = height - padY - row * (rowHeight + gapY);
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
    /// <remarks>Values get room for at least two digits, so cards with one- and two-digit values share their column layout.</remarks>
    private static (float FontScale, float ValueWidthScale) MeasureValues(TMP_Text label, IReadOnlyList<OverlayStat> stats)
    {
        // Preferred sizes scale linearly with the font size, so measurements at one size cover every row height.
        const float ReferenceSize = 100f;
        label.fontSize = ReferenceSize;
        GameAssets.SetFont(label, stats[0].Font);
        var reference = label.GetPreferredValues(SizingValue);
        var fontScale = reference.y > 0 ? Mathf.Min(MaxFontScale, ReferenceSize / reference.y) : MaxFontScale;

        var widest = reference.x;

        // Indexing avoids boxing the list's enumerator through the interface.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var i = 0; i < stats.Count; i++)
        {
            GameAssets.SetFont(label, stats[i].Font);
            widest = Mathf.Max(widest, label.GetPreferredValues(stats[i].Value).x);
        }

        return (fontScale, widest / ReferenceSize * fontScale);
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

internal sealed class EventSortSettings
{
    internal sealed record ControlStyle(TMP_FontAsset Font, Material Material, FontStyles Style, FontWeight Weight, float Spacing);

    internal readonly record struct FeatureState(bool Enabled, bool Available);

    private const string SortTitle = "Event Sort";
    private const string CharactersTitle = "Event character labels";
    private const string BookStatsTitle = "Book stats";
    private const string OutlineWidthProperty = "_OutlineWidth";
    private const float PanelHalfHeight = 0.225f;
    private const float MaxCanvasWidthFraction = 0.95f;
    private const float TitleHeight = 0.089f;
    private const float ToggleHeight = 0.08f;
    private const float PlacementHeadingHeight = 0.08f;
    private const float ControlHeight = 0.071f;
    private const float RowGap = 0.017f;
    private const float VerticalInset = 0.0333f;
    private const float ControlFontSizeFraction = 0.0516f;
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
    private (OverlayPlacement, float, FeatureState, FeatureState, FeatureState)? displayedSettings;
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
        Action<bool> setBooks)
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
            sortToggle = AddToggle(body, SortTitle, TakeRow(ToggleHeight), setSort);
            charactersToggle = AddToggle(body, CharactersTitle, TakeRow(ToggleHeight), setCharacters);
            booksToggle = AddToggle(body, BookStatsTitle, TakeRow(ToggleHeight), setBooks);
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
        FeatureState sort,
        FeatureState characters,
        FeatureState books)
    {
        var current = (placement, scale, sort, characters, books);
        var canvasSize = canvasRect.rect.size;
        if (displayedSettings == current && fittedCanvasSize == canvasSize) return;

        displayedSettings = current;
        var size = $"Size {scale.ToString("P0", CultureInfo.InvariantCulture)}";
        scaleLabel.text = size;
        SetToggle(sortToggle, SortTitle, sort);
        SetToggle(charactersToggle, CharactersTitle, characters);
        SetToggle(booksToggle, BookStatsTitle, books);
        var overlaysShown = sort is { Enabled: true, Available: true } || books is { Enabled: true, Available: true };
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
