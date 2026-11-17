extern alias GameCommon;

using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using NativeCard = GameCommon::CardExtensions;

namespace SultansGameFxQol.EventSort;

internal sealed class EventSortFeature
{
    private const string PatchId = "local.sultansgame.fxqol.eventsort";
    private const string SupportedGameHash = "5EE36FB3907C9EF3217DBC899CFF1CB4CF6D8B2BEFD5F5EF55CBBAB543BCCDC3";
    private const float MinScale = 0.75f;
    private const float MaxScale = 1.35f;
    private const float ScaleStep = 0.05f;
    private const int MaxAttributes = 8;

    private static readonly HashSet<string> AttributeCodes = new(StringComparer.Ordinal)
    {
        "physique", "charm", "wisdom", "conceal", "battle", "social", "survival", "magic",
    };

    private static EventSortFeature? instance;

    private readonly BasePlugin host;
    private readonly List<NativeHandComparison> comparisons = new();
    private readonly List<EventAttribute> attributes = new(MaxAttributes);
    private readonly Dictionary<nint, CardOverlay> overlays = new();
    private readonly HashSet<nint> visibleOverlays = new();
    private readonly Dictionary<nint, int> ranks = new();
    private readonly Dictionary<int, List<int>> originalGroups = new();
    private readonly List<RankedCard> cards = new();
    private readonly List<nint> inactiveOverlays = new();
    private readonly List<CardSlotController> slots = new();

    private ConfigEntry<bool> enabled = null!;
    private ConfigEntry<bool> diagnostics = null!;
    private ConfigEntry<OverlayPlacement> placement = null!;
    private ConfigEntry<float> scale = null!;
    private ConfigEntry<Key> settingsKey = null!;
    private GameController? game;
    private RitePanelShowController? panel;
    private CardSlotController? selectedSlot;
    private CardController? hoveredCard;
    private CardTagController? tooltipTag;
    private RitePanelTitleController? tooltipTitle;
    private Camera? hoverCamera;
    private Il2CppSystem.Func<Card, bool>? nativeSlotFilter;
    private List<NativePosition>? filterPositions;
    private EventSortSettings? settings;
    private Harmony? harmony;
    private EventSortFramePump? framePump;
    private int eventUid;
    private bool dirty;
    private bool dragging;
    private bool paused;
    private bool failed;
    private bool tooltipUnavailable;
    private bool legacyInput = true;
    private KeyCode legacySettingsKey;
    private float scaleValue;

    public EventSortFeature(BasePlugin host)
    {
        this.host = host;
    }

    public void Load()
    {
        var config = host.Config;
        enabled = config.Bind("General", "Enabled", true, "Enable event sorting and card attributes.");
        diagnostics = config.Bind("General", "LogRefreshTime", false, "Log the elapsed time of event hand refreshes.");
        placement = config.Bind("Display", "Placement", OverlayPlacement.BelowName, "Position of the attributes on hand cards.");
        var range = new AcceptableValueRange<float>(MinScale, MaxScale);
        var description = new ConfigDescription("Relative size of the card attribute display.", range);
        scale = config.Bind("Display", "Scale", 1f, description);
        settingsKey = config.Bind("Display", "SettingsKey", Key.F8, "Key that opens the display settings panel.");
        Enum.TryParse(settingsKey.Value.ToString(), out legacySettingsKey);
        scaleValue = scale.Value;
        if (!enabled.Value) return;

        try
        {
            var installedDll = Path.Combine(Paths.GameRootPath, "GameAssembly.dll");
            using var stream = File.OpenRead(installedDll);
            using var sha256 = SHA256.Create();
            var hash = Convert.ToHexString(sha256.ComputeHash(stream));
            if (!string.Equals(hash, SupportedGameHash, StringComparison.Ordinal))
            {
                host.Log.LogWarning($"Unsupported GameAssembly.dll ({hash}). Event Sort is inactive.");
                return;
            }

            using var process = Process.GetCurrentProcess();
            var module = process.Modules.Cast<ProcessModule>().Single(entry => entry.ModuleName == "GameAssembly.dll");
            var hand = NativeHandComparison.GetAddress(typeof(HandCardsController), "_Update_b__19_0", module.BaseAddress, module.ModuleMemorySize);
            var bag = NativeHandComparison.GetAddress(typeof(HandBagController), "_Update_b__21_0", module.BaseAddress, module.ModuleMemorySize);

            instance = this;
            InstallPatches();
            comparisons.Add(new NativeHandComparison(hand, TryCompare));
            if (bag != hand) comparisons.Add(new NativeHandComparison(bag, TryCompare));

            framePump = host.AddComponent<EventSortFramePump>();
            host.Log.LogInfo($"Event Sort hooks active for GameAssembly.dll {hash}.");
        }
        catch (Exception ex)
        {
            Unload();
            host.Log.LogError($"Could not enable Event Sort: {ex}");
        }
    }

    public void Unload()
    {
        if (framePump != null)
        {
            framePump.enabled = false;
            UnityEngine.Object.Destroy(framePump);
            framePump = null;
        }

        CloseEvent(true);
        harmony?.UnpatchSelf();
        harmony = null;
        foreach (var comparison in comparisons) comparison.Dispose();
        comparisons.Clear();
        instance = null;
    }

    internal static void Tick()
    {
        var feature = instance;
        if (feature is null || feature.failed) return;

        try
        {
            feature.Update();
        }
        catch (Exception ex)
        {
            feature.failed = true;
            feature.CloseEvent(true);
            feature.host.Log.LogError($"Event Sort stopped after an integration failure: {ex}");
        }
    }

    private void InstallPatches()
    {
        harmony = new Harmony(PatchId);

        Patch(typeof(GameController), nameof(GameController.ShowRite), nameof(OnShowRite));
        Patch(typeof(GameController), nameof(GameController.UpdateHandCards), nameof(OnUpdateHand));
        Patch(typeof(GameController), nameof(GameController.ChangeCurrentBag), nameof(MarkDirty));
        Patch(typeof(GameController), nameof(GameController.ClearQualifiedBags), nameof(OnClearSlot));
        Patch(typeof(GameController), nameof(GameController.HandCardSort), nameof(OnSortHand), prefix: true);
        var nativeFilter = AccessTools.DeclaredMethod(typeof(GameController), nameof(GameController.HandCardSortByCondition));
        var filterStart = new HarmonyMethod(typeof(EventSortFeature), nameof(OnNativeFilterStart));
        var filterFinish = new HarmonyMethod(typeof(EventSortFeature), nameof(OnNativeFilterFinish));
        harmony.Patch(nativeFilter, prefix: filterStart, finalizer: filterFinish);
        Patch(typeof(Datapool), nameof(Datapool.SavePlayer), nameof(OnSavePlayer), prefix: true);
        Patch(typeof(GameController), nameof(GameController.OnDestroy), nameof(OnGameDestroyed));
        Patch(typeof(RitePanelShowController), nameof(RitePanelShowController.OnClose), nameof(OnCloseRite));
        Patch(typeof(RitePanelShowController), nameof(RitePanelShowController.ChooseSlotCard), nameof(OnChooseSlot));
        Patch(typeof(RitePanelShowController), nameof(RitePanelShowController.TryUpdateCard), nameof(MarkDirty));
        Patch(typeof(RitePanelShowController), nameof(RitePanelShowController.OnConfirm), nameof(MarkDirty));
        Patch(typeof(RitePanelShowController), nameof(RitePanelShowController.OnStop), nameof(MarkDirty));
        Patch(typeof(RitePanelTitleController), nameof(RitePanelTitleController.UpdateTagTipsValue), nameof(MarkDirty));
        Patch(typeof(CardController), nameof(CardController.OnBeginDrag), nameof(OnBeginDrag));
        Patch(typeof(CardController), nameof(CardController.OnEndDrag), nameof(OnEndDrag));
        Patch(typeof(CardController), nameof(CardController.OnPointerEnter), nameof(OnPointerEnterCard));
        Patch(typeof(CardController), nameof(CardController.OnPointerExit), nameof(OnPointerExitCard));
        Patch(typeof(CardHandler), nameof(CardHandler.SwitchCardBagPos), nameof(OnManualOrder), prefix: true);
        Patch(typeof(Card), nameof(Card.NotifyPropertyChanged), nameof(MarkDirty));
    }

    private void Patch(Type type, string methodName, string patchName, bool prefix = false)
    {
        var target = AccessTools.DeclaredMethod(type, methodName);
        var patch = AccessTools.DeclaredMethod(typeof(EventSortFeature), patchName);
        if (target is null || patch is null) throw new MissingMethodException(type.FullName, methodName);

        if (prefix) harmony!.Patch(target, prefix: new HarmonyMethod(patch));
        else harmony!.Patch(target, postfix: new HarmonyMethod(patch));
    }

    private static void OnShowRite(GameController __instance, Rite __0)
    {
        var feature = instance;
        if (feature is null || feature.failed || __0 is null) return;

        feature.game = __instance;
        feature.panel = __instance.ritePanel;
        if (feature.eventUid != __0.uid)
        {
            feature.eventUid = __0.uid;
            feature.paused = false;
            feature.selectedSlot = null;
            feature.nativeSlotFilter = null;
        }

        feature.dirty = true;
    }

    private static void OnUpdateHand(GameController __instance)
    {
        if (instance is not { } feature || feature.failed) return;

        feature.game = __instance;
        MarkDirty();
    }

    private static void MarkDirty()
    {
        if (instance is { panel: not null } feature) feature.dirty = true;
    }

    private static void OnCloseRite(RitePanelShowController __instance)
    {
        if (instance is { panel: not null } feature && feature.panel.Pointer == __instance.Pointer)
            feature.CloseEvent(false);
    }

    private static void OnGameDestroyed()
    {
        if (instance is not { } feature) return;

        feature.CloseEvent(true);
        feature.game = null;
    }

    private static void OnChooseSlot(CardSlotController __0)
    {
        if (instance is not { panel: not null, game: not null } feature || feature.failed) return;

        feature.selectedSlot = __0 != null && feature.game.CurrentSlot == __0.Index ? __0 : null;
        feature.dirty = true;
    }

    private static void OnClearSlot()
    {
        if (instance is not { panel: not null } feature) return;

        feature.selectedSlot = null;
        feature.nativeSlotFilter = null;
        feature.dirty = true;
    }

    private static void OnNativeFilterStart(Il2CppSystem.Func<Card, bool> __0, out bool __state)
    {
        __state = false;
        if (instance is not { panel: not null, attributes.Count: > 0, filterPositions: null } feature || feature.failed) return;

        // The vanilla filter rewrites hand positions. Use its matching rule and keep the layout changes temporary.
        var positions = new List<NativePosition>();
        var playerCards = Common.Player.cards;
        for (var i = 0; i < playerCards.Count; i++)
        {
            var card = playerCards[i];
            if (card != null && NativeCard.IsHandCard(card)) positions.Add(new NativePosition(card, card.bag, card.bagpos));
        }

        feature.nativeSlotFilter = __0;
        feature.filterPositions = positions;
        feature.dirty = true;
        __state = true;
    }

    private static void OnNativeFilterFinish(bool __state)
    {
        if (!__state || instance is not { } feature) return;

        feature.RestoreFilterPositions();
        feature.filterPositions = null;
    }

    private static void OnSavePlayer() => instance?.RestoreFilterPositions();

    private void RestoreFilterPositions()
    {
        if (filterPositions is not { } positions) return;

        // The native hand layout reads positions every frame. Restoring the raw value avoids scheduling another save.
        foreach (var position in positions)
        {
            var card = position.Card;
            if (card.bag == position.Group && card.bagpos != position.Position) card.____bagpos = position.Position;
        }
    }

    private static void OnBeginDrag(CardController __instance)
    {
        if (instance is not { panel: not null } feature) return;

        feature.dragging = true;
        feature.ClearIconTooltip();
        if (feature.overlays.TryGetValue(__instance.Pointer, out var overlay)) overlay.SetVisible(false);
    }

    private static void OnEndDrag()
    {
        if (instance is not { panel: not null } feature) return;

        feature.dragging = false;
        feature.dirty = true;
    }

    private static void OnPointerEnterCard(CardController __instance, PointerEventData __0)
    {
        if (instance is not { panel: not null } feature) return;

        feature.hoveredCard = __instance;
        feature.hoverCamera = __0.enterEventCamera;
    }

    private static void OnPointerExitCard(CardController __instance)
    {
        if (instance is not { hoveredCard: not null } feature || feature.hoveredCard.Pointer != __instance.Pointer) return;

        feature.hoveredCard = null;
    }

    private static bool OnSortHand()
    {
        if (instance is not { panel: not null, attributes.Count: > 0 } feature || feature.failed) return true;

        feature.paused = false;
        feature.dirty = true;

        return false;
    }

    private static bool OnManualOrder(CardController __0, CardController __1)
    {
        if (instance is not { panel: not null, attributes.Count: > 0 } feature || feature.failed) return true;
        if (__0 == null || __1 == null || __0.Pointer == __1.Pointer || __0.card.bag != __1.card.bag) return true;
        if (!feature.ranks.TryGetValue(__0.Pointer, out var left) || !feature.ranks.TryGetValue(__1.Pointer, out var right)) return true;

        feature.ranks[__0.Pointer] = right;
        feature.ranks[__1.Pointer] = left;
        feature.paused = true;

        return false;
    }

    private bool TryCompare(nint left, nint right, out int comparison)
    {
        comparison = 0;
        if (ranks.Count == 0) return false;

        var leftRanked = ranks.TryGetValue(left, out var first);
        var rightRanked = ranks.TryGetValue(right, out var second);
        if (!leftRanked && !rightRanked) return false;

        // Mixing native and event order across ranked and unranked pairs can create a comparison cycle.
        comparison = leftRanked && rightRanked ? first.CompareTo(second) : rightRanked.CompareTo(leftRanked);

        return true;
    }

    private void Update()
    {
        if (game == null) return;

        if (SettingsPressed()) ToggleSettings();
        UpdateIconTooltip();
        if (!dirty || panel == null) return;
        if (dragging && (Mouse.current?.leftButton.isPressed ?? false)) return;

        dragging = false;
        dirty = false;
        if (!game.HasRitePanelShow() || panel.Current is not { start: false })
        {
            CloseEvent(false);
            return;
        }

        var start = diagnostics.Value ? Stopwatch.GetTimestamp() : 0;
        ReadAttributes();
        if (attributes.Count == 0)
        {
            ResetHand();
            return;
        }

        ReadSlots();
        RefreshHand();
        if (start != 0)
        {
            var elapsed = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
            host.Log.LogInfo($"Event {panel.Current.id}: {cards.Count} hand cards, {visibleOverlays.Count} overlays, {elapsed:F2} ms refresh.");
        }
    }

    private void ReadAttributes()
    {
        attributes.Clear();
        var displayed = panel!.RiteTitle.tagTips;
        if (displayed == null) return;

        foreach (var pair in displayed)
        {
            var view = pair.Value;
            var tag = view.Tag;
            if (view.TagNode == null || !AttributeCodes.Contains(view.TagNode.code) || view.image == null || view.image.sprite == null) continue;

            if (attributes.Exists(attribute => attribute.Tag == tag)) continue;
            attributes.Add(new EventAttribute(tag, view.TagNode, view.image.sprite, view.textValue.font));
        }
    }

    private void UpdateIconTooltip()
    {
        if (tooltipUnavailable || panel == null || dragging || overlays.Count == 0 || settings is { IsOpen: true }
            || hoveredCard == null && placement.Value != OverlayPlacement.AboveCard)
        {
            ClearIconTooltip();
            return;
        }

        var mouse = Mouse.current;
        if (mouse == null || mouse.leftButton.isPressed)
        {
            ClearIconTooltip();
            return;
        }

        var pointer = mouse.position.ReadValue();
        CardTagController? target = null;
        if (hoveredCard != null && overlays.TryGetValue(hoveredCard.Pointer, out var overlay))
            target = overlay.FindHoveredTag(pointer, hoverCamera, attributes);

        if (target == null && placement.Value == OverlayPlacement.AboveCard)
        {
            foreach (var entry in overlays.Values)
            {
                target = entry.FindHoveredTag(pointer, hoverCamera, attributes);
                if (target != null) break;
            }
        }

        if (target == tooltipTag) return;

        ClearIconTooltip();
        if (target == null) return;

        tooltipTitle = panel.RiteTitle;
        tooltipTag = target;
        ApplyIconTooltip(tooltipTitle, target, true);
    }

    private void ClearIconTooltip()
    {
        var tag = tooltipTag;
        var title = tooltipTitle;
        tooltipTag = null;
        tooltipTitle = null;

        if (!tooltipUnavailable && tag != null && title != null) ApplyIconTooltip(title, tag, false);
    }

    private void ApplyIconTooltip(RitePanelTitleController title, CardTagController tag, bool show)
    {
        try
        {
            title.OnTagHover(tag, show);
        }
        catch (Il2CppInterop.Runtime.Il2CppException ex)
        {
            tooltipUnavailable = true;
            host.Log.LogWarning($"The native attribute tooltip is unavailable: {ex.Message}");
        }
    }

    private void ReadSlots()
    {
        slots.Clear();
        var visibleSlots = panel!.Slots;
        for (var i = 0; i < visibleSlots.Count; i++)
        {
            var slot = visibleSlots[i];
            if (slot == null || slot.Slot.is_enemy || !slot.can_move) continue;
            if (slot.Current is { } occupant && !slot.CanMove(occupant)) continue;

            slots.Add(slot);
        }
    }

    private void RefreshHand()
    {
        var hand = game!.hand;
        var views = hand.GetComponentsInChildren<CardController>();
        var layout = hand.GetComponent<HandCardsController>();
        var compact = layout != null && views.Length > layout.minFullCount;

        cards.Clear();
        visibleOverlays.Clear();
        var activeFilter = nativeSlotFilter != null || selectedSlot != null;
        Span<int> values = stackalloc int[MaxAttributes];

        foreach (var controller in views)
        {
            var card = controller.card;
            if (card == null || !NativeCard.IsCurrentHandCard(card)) continue;

            var rank = new HandOrder(true, false, false, 0, 0);
            var isCharacter = NativeCard.IsChar(card);
            var matches = nativeSlotFilter != null
                ? nativeSlotFilter.Invoke(card)
                : selectedSlot == null || selectedSlot.IsCardSatisified(card);
            if (isCharacter)
            {
                long score = 0;
                for (var i = 0; i < attributes.Count; i++)
                {
                    values[i] = NativeCard.GetTagWithDiff(card, attributes[i].Tag, out _);
                    score += values[i];
                }

                var eligible = matches && (activeFilter || slots.Exists(slot => slot.IsCardSatisified(card)));
                rank = new HandOrder(matches, true, eligible, score, 0);
                RefreshOverlay(controller, values, compact);
            }
            else
            {
                rank = rank with { MatchesSlot = matches };
            }

            cards.Add(new RankedCard(controller.Pointer, card.uid, card.bag, card.bagpos, controller.transform.GetSiblingIndex(), rank));
        }

        HideUnusedOverlays();
        if (!paused) RankCards();
    }

    private void RankCards()
    {
        ranks.Clear();
        cards.Sort(static (left, right) =>
        {
            var position = left.NativePosition.CompareTo(right.NativePosition);

            return position != 0 ? position : left.Sibling.CompareTo(right.Sibling);
        });

        for (var i = 0; i < cards.Count; i++)
        {
            var card = cards[i];
            if (!originalGroups.TryGetValue(card.Group, out var order))
            {
                order = new List<int>();
                originalGroups.Add(card.Group, order);
            }

            var baseline = order.IndexOf(card.Id);
            if (baseline < 0)
            {
                baseline = order.Count;
                order.Add(card.Id);
            }

            cards[i] = card with { Order = card.Order with { Baseline = baseline } };
        }

        cards.Sort(static (left, right) => HandOrder.Compare(left.Order, right.Order));
        for (var i = 0; i < cards.Count; i++) ranks[cards[i].Controller] = i;
    }

    private void RefreshOverlay(CardController controller, ReadOnlySpan<int> values, bool compact)
    {
        var position = placement.Value;
        var parent = controller.rect;
        if (position == OverlayPlacement.AboveCard)
        {
            // The controller's hover bounds extend beyond the rendered card.
            var frame = controller.cardRender?.bg;
            if (frame != null) parent = frame.rectTransform;
        }

        if (!overlays.TryGetValue(controller.Pointer, out var overlay))
        {
            overlay = new CardOverlay(parent);
            overlays[controller.Pointer] = overlay;
        }

        overlay.Refresh(attributes, values, position, scaleValue, compact, parent);
        visibleOverlays.Add(controller.Pointer);
    }

    private void HideUnusedOverlays()
    {
        inactiveOverlays.Clear();
        foreach (var (pointer, overlay) in overlays)
        {
            if (visibleOverlays.Contains(pointer)) continue;

            overlay.Destroy();
            inactiveOverlays.Add(pointer);
        }

        foreach (var pointer in inactiveOverlays) overlays.Remove(pointer);
    }

    private void ToggleSettings()
    {
        if (settings is { IsOpen: true })
        {
            settings.Close();
            return;
        }

        var canvas = game!.hand.GetComponentInParent<Canvas>()?.rootCanvas;
        if (canvas == null) return;

        if (settings is null)
        {
            var label = game.hand.GetComponentInChildren<TMPro.TMP_Text>();
            if (label == null) return;

            settings = new EventSortSettings(canvas.transform, label.font, ChangePlacement, AdjustScale);
        }

        settings.Refresh(placement.Value, scaleValue);
        settings.Open();
    }

    private bool SettingsPressed()
    {
        var key = settingsKey.Value;
        if (key == Key.None) return false;

        if (legacyInput && legacySettingsKey != KeyCode.None)
        {
            try
            {
                if (Input.GetKeyDown(legacySettingsKey)) return true;
            }
            catch (Il2CppInterop.Runtime.Il2CppException)
            {
                legacyInput = false;
            }
        }

        var keyboard = Keyboard.current;

        return keyboard != null && keyboard[key].wasPressedThisFrame;
    }

    private void ChangePlacement(OverlayPlacement value)
    {
        placement.Value = value;
        settings?.Refresh(value, scaleValue);
        MarkDirty();
    }

    private void AdjustScale(float direction)
    {
        scaleValue = Mathf.Clamp(scaleValue + ScaleStep * direction, MinScale, MaxScale);
        scale.Value = scaleValue;
        settings?.Refresh(placement.Value, scaleValue);
        MarkDirty();
    }

    private void CloseEvent(bool destroySettings)
    {
        hoveredCard = null;
        hoverCamera = null;
        panel = null;
        selectedSlot = null;
        nativeSlotFilter = null;
        eventUid = 0;
        dirty = false;
        dragging = false;
        paused = false;
        originalGroups.Clear();
        ResetHand();

        if (destroySettings)
        {
            settings?.Destroy();
            settings = null;
        }
    }

    private void ResetHand()
    {
        ClearIconTooltip();
        foreach (var overlay in overlays.Values) overlay.Destroy();

        overlays.Clear();
        visibleOverlays.Clear();
        attributes.Clear();
        cards.Clear();
        slots.Clear();
        ranks.Clear();
    }

    private readonly record struct NativePosition(Card Card, int Group, int Position);

    private readonly record struct RankedCard(nint Controller, int Id, int Group, int NativePosition, int Sibling, HandOrder Order);
}

public sealed class EventSortFramePump : MonoBehaviour
{
    public EventSortFramePump(IntPtr pointer) : base(pointer)
    {
    }

    public void LateUpdate() => EventSortFeature.Tick();
}
