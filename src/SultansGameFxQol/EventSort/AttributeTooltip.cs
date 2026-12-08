using System.Runtime.CompilerServices;
using BepInEx.Logging;
using UnityEngine;

namespace SultansGameFxQol.EventSort;

internal sealed class AttributeTooltip
{
    private readonly ManualLogSource log;
    private Target active;
    private Target requested;
    private SlotTipsController? iconTooltip;
    private bool unavailable;

    public AttributeTooltip(ManualLogSource log)
    {
        this.log = log;
    }

    public void BeginFrame() => requested = default;

    public void Request(
        object owner,
        RitePanelTitleController title,
        CardTagController tag,
        Transform hand)
    {
        requested = new Target(Owner: owner, Title: title, Tag: tag, Hand: hand, Code: tag.Tag);
    }

    public void FinishFrame()
    {
        if (unavailable || active == requested) return;

        Retire();
        if (unavailable || requested is not { Title: { } title, Tag: { } tag, Hand: { } hand }) return;

        active = requested;
        ShowIconTooltip(title, tag, hand);
    }

    public void Clear(object owner)
    {
        if (requested.Owner == owner) requested = default;
        if (active.Owner == owner) Retire();
    }

    private readonly record struct Target(
        object? Owner,
        RitePanelTitleController? Title,
        CardTagController? Tag,
        Transform? Hand,
        string? Code);

    private void Retire()
    {
        var title = active.Title;
        var tip = iconTooltip;
        active = default;
        iconTooltip = null;
        if (tip is null) return;

        try
        {
            if (TryRetireNativeTooltip(title, tip)) return;
        }
        catch (Exception ex)
        {
            unavailable = true;
            log.LogWarning($"Could not retire the native attribute tooltip: {ex.Message}");
        }

        if (!FxQolPlugin.TryRelease(() => DestroyIconTooltip(tip), log, "attribute tooltip"))
            unavailable = true;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryRetireNativeTooltip(RitePanelTitleController? title, SlotTipsController tip)
    {
        if (tip == null) return true;
        if (title == null || title.slotTips != tip) return false;

        title.DestroyTips();

        return true;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void DestroyIconTooltip(SlotTipsController tip)
    {
        if (tip != null) UnityEngine.Object.Destroy(tip.gameObject);
    }

    private void ShowIconTooltip(RitePanelTitleController title, CardTagController tag, Transform hand)
    {
        try
        {
            var previous = title.slotTips;
            try
            {
                title.OnTagHover(tag, true);
            }
            finally
            {
                var current = title.slotTips;
                if (current != previous) iconTooltip = current;
            }

            if (iconTooltip != null) RaiseIconTooltip(iconTooltip, hand);
        }
        catch (Exception ex)
        {
            unavailable = true;
            log.LogWarning($"The native attribute tooltip is unavailable: {ex.Message}");
            Retire();
        }
    }

    private static void RaiseIconTooltip(SlotTipsController tip, Transform hand)
    {
        var handCanvas = hand.GetComponentInParent<Canvas>();
        var tipParent = tip.transform.parent;
        if (handCanvas == null || tipParent == null) return;

        var front = tipParent.GetComponentInParent<Canvas>();
        if (front == null) return;

        Consider(front.rootCanvas);
        Consider(handCanvas.rootCanvas);
        Consider(handCanvas);
        foreach (var canvas in hand.GetComponentsInChildren<Canvas>()) Consider(canvas);

        // Keep the native tooltip's parent and positioning while drawing it above the hand.
        var tooltipCanvas = tip.GetComponent<Canvas>();
        if (tooltipCanvas == null) tooltipCanvas = tip.gameObject.AddComponent<Canvas>();

        tooltipCanvas.overrideSorting = true;
        tooltipCanvas.sortingLayerID = front.sortingLayerID;
        tooltipCanvas.sortingOrder = front.sortingOrder + 1;

        void Consider(Canvas canvas)
        {
            if (!canvas.isActiveAndEnabled || canvas is { isRootCanvas: false, overrideSorting: false }) return;

            var layer = SortingLayer.GetLayerValueFromID(canvas.sortingLayerID);
            var frontLayer = SortingLayer.GetLayerValueFromID(front.sortingLayerID);
            if (layer > frontLayer || (layer == frontLayer && canvas.sortingOrder > front.sortingOrder)) front = canvas;
        }
    }
}
