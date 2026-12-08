using BepInEx.Configuration;
using TMPro;
using UnityEngine;

namespace SultansGameFxQol;

internal readonly record struct OverlayPreset(
    RectTransform Parent,
    OverlayPlacement Placement,
    float Scale,
    TMP_Text? Name,
    bool Compact = false,
    bool FitSingleValue = false);

internal sealed class OverlayPresets
{
    private readonly ConfigEntry<OverlayPlacement> placement;
    private readonly ConfigEntry<float> scale;

    public OverlayPresets(ConfigFile config)
    {
        placement = config.Bind("Display", "Placement", OverlayPlacement.BelowName, "Position of the attributes on cards and slots.");
        var range = new AcceptableValueRange<float>(0.75f, 1.35f);
        scale = config.Bind("Display", "Scale", 1f, new ConfigDescription("Relative size of the attribute display.", range));
    }

    public OverlayPlacement Placement { get => placement.Value; set => placement.Value = value; }
    public float Scale => scale.Value;

    public void AdjustScale(float direction)
    {
        const float step = 0.05f;
        scale.Value += step * direction;
    }

    public OverlayPreset ForCard(CardController controller)
    {
        var render = controller.cardRender;
        if (render == null) return new OverlayPreset(Parent: controller.rect, Placement: Placement, Scale: Scale, Name: null);

        // The rendered card stays at its normal size when the controller expands its hover bounds.
        var visual = Placement == OverlayPlacement.AboveCard ? render.bg?.rectTransform : render.GetComponent<RectTransform>();
        var parent = visual != null ? visual : controller.rect;

        return new OverlayPreset(Parent: parent, Placement: Placement, Scale: Scale, Name: render.text);
    }

    // The slot root spans the frame. Its container child is only the mount point for a placed card.
    public OverlayPreset ForSlot(CardSlotController slot) =>
        new(Parent: slot.GetComponent<RectTransform>(), Placement: Placement, Scale: Scale, Name: null, FitSingleValue: true);

    public static OverlayAttribute? FindAttribute(string code, TMP_FontAsset font, bool equipmentSlot = false)
    {
        var node = Common.GetTagNode(code);
        if (node == null) return null;

        var icon = equipmentSlot ? GameAssets.FindEquipmentSlotIcon(code) : GameAssets.FindIcon(node);

        return icon == null ? null : new OverlayAttribute(code, node, icon, font);
    }

    public static OverlayAttribute? FromTagView(CardTagController view)
    {
        var node = view.TagNode;
        var icon = view.image?.sprite;
        var font = view.textValue?.font;

        return node == null || icon == null || font == null ? null : new OverlayAttribute(view.Tag, node, icon, font);
    }
}
