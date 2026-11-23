extern alias GameCommon;

using System.Diagnostics;
using System.Globalization;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using SultansGameFxQol.BookStats;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using NativeCard = GameCommon::CardExtensions;

namespace SultansGameFxQol.EventSort;

internal sealed class EventSortFeature
{
    private const string PatchId = "local.sultansgame.fxqol.eventsort";
    private const float MinScale = 0.75f;
    private const float MaxScale = 1.35f;
    private const float ScaleStep = 0.05f;
    private const int NoSlot = -1;
    private const string ConsumableTag = "consumable";
    private const string RerollTag = "reroll";
    private const string EquipmentTag = "equipment";

    private static readonly int MaxAttributes = GameAssets.AttributeCodes.Length;

    private static EventSortFeature? instance;

    private readonly BasePlugin host;
    private readonly List<NativeHandComparison> comparisons = new();
    private readonly List<EventAttribute> eventAttributes = new(MaxAttributes);
    private readonly List<EventAttribute> attributes = new(MaxAttributes);
    private readonly Dictionary<nint, CardOverlay> overlays = new();
    private readonly HashSet<nint> usedOverlays = new();
    private readonly List<RectTransform> waitingParents = new();
    private readonly Dictionary<nint, int> ranks = new();
    private readonly Dictionary<int, List<int>> originalGroups = new();
    private readonly List<RankedCard> cards = new();
    private readonly List<nint> inactiveOverlays = new();
    private readonly List<CardSlotController> slots = new();
    private readonly List<OverlayStat> overlayStats = new(MaxAttributes);

    private ConfigEntry<bool> enabled = null!;
    private ConfigEntry<bool> diagnostics = null!;
    private ConfigEntry<OverlayPlacement> placement = null!;
    private ConfigEntry<float> scale = null!;
    private GameController? game;
    private RitePanelShowController? panel;
    private CardSlotController? selectedSlot;
    private CardController? hoveredCard;
    private CardTagController? tooltipTag;
    private RitePanelTitleController? tooltipTitle;
    private SlotTipsController? iconTooltip;
    private Camera? hoverCamera;
    private Il2CppSystem.Func<Card, bool>? nativeSlotFilter;
    private List<NativePosition>? filterPositions;
    private Harmony? harmony;
    private SlotRollAttributes? slotRollAttributes;
    private string? slotRequirementAttribute;
    private int eventUid;
    private int attributeSlot = NoSlot;
    private bool dirty;
    private bool canRankHand;
    private bool slotRequirementRead;
    private bool showCharacterRequirement;
    private bool dragging;
    private bool paused;
    private bool pendingSlotSelection;
    private Exception? hookFailure;
    private bool failed;
    private bool tooltipUnavailable;
    private float scaleValue;

    public EventSortFeature(BasePlugin host)
    {
        this.host = host;
    }

    public bool Enabled => enabled.Value;
    public bool Available => harmony != null && !failed && hookFailure is null;
    public bool SettingsOpen { private get; set; }
    public OverlayPlacement Placement => placement.Value;
    public float Scale => scaleValue;

    public void Load()
    {
        var config = host.Config;
        enabled = config.Bind("General", "Enabled", true, "Enable event sorting and card attributes.");
        diagnostics = config.Bind(
            "General",
            "LogRefreshTime",
            false,
            "Log the elapsed time of event hand refreshes at Debug level. Enable Debug in the BepInEx.cfg LogLevels settings to see it.");
        placement = config.Bind("Display", "Placement", OverlayPlacement.BelowName, "Position of the attributes on hand and slotted cards.");
        var range = new AcceptableValueRange<float>(MinScale, MaxScale);
        var description = new ConfigDescription("Relative size of the card attribute display.", range);
        scale = config.Bind("Display", "Scale", 1f, description);
        scaleValue = scale.Value;
        try
        {
            using var process = Process.GetCurrentProcess();
            var module = process.Modules.Cast<ProcessModule>().Single(entry => entry.ModuleName == "GameAssembly.dll");
            var modulePath = module.FileName ?? throw new InvalidOperationException("The path to GameAssembly.dll is unavailable.");
            using var stream = File.OpenRead(modulePath);
            using var image = new PEReader(stream);
            var hand = NativeHandComparison.GetAddress(typeof(HandCardsController), module, image.PEHeaders);
            var bag = NativeHandComparison.GetAddress(typeof(HandBagController), module, image.PEHeaders);

            InstallPatches();
            InstallComparison(hand);
            if (bag != hand) InstallComparison(bag);

            instance = this;
            host.Log.LogInfo("Event Sort hooks active.");
        }
        catch (Exception ex)
        {
            host.Log.LogError($"Could not enable Event Sort: {ex}");
            Unload();
        }
    }

    private void InstallComparison(nint address)
    {
        var comparison = new NativeHandComparison(address, TryCompare);
        comparisons.Add(comparison);
        comparison.Apply();
    }

    public void Unload()
    {
        failed = true;
        hookFailure = null;
        instance = null;
        var log = host.Log;
        FxQolPlugin.TryRelease(RestoreFilterPositions, log, "temporary hand positions");
        filterPositions = null;
        FxQolPlugin.TryRelease(CloseEvent, log, "Event Sort display state");
        if (harmony is { } patches && FxQolPlugin.TryRelease(patches.UnpatchSelf, log, "Event Sort patches")) harmony = null;

        for (var i = comparisons.Count - 1; i >= 0; i--)
        {
            if (FxQolPlugin.TryRelease(comparisons[i].Dispose, log, "native hand comparator")) comparisons.RemoveAt(i);
        }
    }

    public void SetEnabled(bool value, GameController? currentGame)
    {
        if (enabled.Value == value) return;

        try
        {
            ApplyEnabled(value, currentGame);
        }
        catch (Exception ex)
        {
            StopAfterIntegrationFailure(ex);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void ApplyEnabled(bool value, GameController? currentGame)
    {
        enabled.Value = value;
        if (!value)
        {
            RestoreFilterPositions();
            filterPositions = null;
            CloseEvent();
            return;
        }

        if (!Available || currentGame == null || !currentGame.HasRitePanelShow()) return;

        var currentPanel = currentGame.ritePanel;
        if (currentPanel == null || currentPanel.Current is not { } rite) return;

        OnShowRite(currentGame, rite);
        if (rite.start) return;

        var currentSlot = currentGame.CurrentSlot;
        var candidates = currentPanel.Slots;
        foreach (var slot in candidates)
        {
            if (slot == null || slot.Index != currentSlot) continue;

            selectedSlot = slot;
            break;
        }
    }

    public void Tick()
    {
        if (hookFailure is { } failure)
        {
            StopAfterIntegrationFailure(failure);
            return;
        }

        if (!Available || !Enabled) return;

        try
        {
            Update();
        }
        catch (Exception ex)
        {
            StopAfterIntegrationFailure(ex);
        }
    }

    private void StopAfterIntegrationFailure(Exception failure)
    {
        host.Log.LogError($"Event Sort stopped after an integration failure: {failure}");
        Unload();
    }

    private void InstallPatches()
    {
        harmony = new Harmony(PatchId);

        Patch(typeof(GameController), nameof(GameController.ShowRite), nameof(OnShowRite));
        Patch(typeof(GameController), nameof(GameController.UpdateHandCards), nameof(OnUpdateHand));
        Patch(typeof(GameController), nameof(GameController.ChangeCurrentBag), nameof(MarkDirty));
        Patch(typeof(GameController), nameof(GameController.ClearQualifiedBags), nameof(OnClearSlot));
        Patch(typeof(GameController), nameof(GameController.HandCardSort), nameof(OnSortHand), prefix: true);
        var filterParameters = new[] { typeof(Il2CppSystem.Func<Card, bool>), typeof(bool) };
        var nativeFilter = AccessTools.DeclaredMethod(typeof(GameController), nameof(GameController.HandCardSortByCondition), filterParameters)
            ?? throw new MissingMethodException(nameof(GameController), nameof(GameController.HandCardSortByCondition));
        var filterStart = new HarmonyMethod(typeof(EventSortFeature), nameof(OnNativeFilterStart));
        var filterFinish = new HarmonyMethod(typeof(EventSortFeature), nameof(OnNativeFilterFinish));
        harmony.Patch(nativeFilter, prefix: filterStart, finalizer: filterFinish);
        Patch(typeof(InputManagerNew), nameof(InputManagerNew.SetSelectionGameObject), nameof(OnSelectFilteredCard), prefix: true);
        Patch(typeof(Datapool), nameof(Datapool.SavePlayer), nameof(OnSavePlayer), prefix: true);
        Patch(typeof(GameController), nameof(GameController.OnDestroy), nameof(OnGameDestroyed));
        var showParameters = new[] { typeof(int), typeof(Il2CppSystem.Collections.Generic.List<Card>), typeof(int), typeof(Il2CppSystem.Action) };
        Patch(
            type: typeof(RitePanelShowController),
            methodName: nameof(RitePanelShowController.Show),
            patchName: nameof(OnShowRitePanel),
            parameters: showParameters);
        Patch(typeof(RitePanelShowController), nameof(RitePanelShowController.OnClose), nameof(OnCloseRite));
        Patch(typeof(RitePanelShowController), nameof(RitePanelShowController.ChooseSlotCard), nameof(OnChooseSlot));
        Patch(typeof(RitePanelShowController), nameof(RitePanelShowController.TryUpdateCard), nameof(MarkDirty));
        Patch(typeof(RitePanelShowController), nameof(RitePanelShowController.OnConfirm), nameof(MarkDirty));
        Patch(typeof(RitePanelTitleController), nameof(RitePanelTitleController.UpdateTagTipsValue), nameof(MarkDirty));
        Patch(typeof(CardController), nameof(CardController.OnBeginDrag), nameof(OnBeginDrag));
        Patch(typeof(CardController), nameof(CardController.OnEndDrag), nameof(OnEndDrag));
        Patch(typeof(CardController), nameof(CardController.OnPointerEnter), nameof(OnPointerEnterCard));
        Patch(typeof(CardController), nameof(CardController.OnPointerExit), nameof(OnPointerExitCard));
        Patch(typeof(CardHandler), nameof(CardHandler.SwitchCardBagPos), nameof(OnManualOrder), prefix: true);
        Patch(typeof(Card), nameof(Card.NotifyPropertyChanged), nameof(MarkDirty));
    }

    private void Patch(
        Type type,
        string methodName,
        string patchName,
        bool prefix = false,
        Type[]? parameters = null)
    {
        var target = AccessTools.DeclaredMethod(type, methodName, parameters);
        var patch = AccessTools.DeclaredMethod(typeof(EventSortFeature), patchName);
        if (target is null || patch is null) throw new MissingMethodException(type.FullName, methodName);

        if (prefix) harmony!.Patch(target, prefix: new HarmonyMethod(patch));
        else harmony!.Patch(target, postfix: new HarmonyMethod(patch));
    }

    private static void OnShowRite(GameController __instance, Rite? __0)
    {
        var feature = instance;
        if (feature is null || !feature.Available || !feature.Enabled || __0 is null) return;

        feature.game = __instance;
        feature.TrackEvent(__instance.ritePanel, __0);
    }

    private static void OnShowRitePanel(RitePanelShowController __instance)
    {
        if (instance is not { game: not null } feature || !feature.Available || !feature.Enabled) return;

        try
        {
            feature.TrackShownPanel(__instance);
        }
        catch (Exception ex)
        {
            feature.hookFailure = ex;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void TrackShownPanel(RitePanelShowController shownPanel)
    {
        if (game!.ritePanel != shownPanel || shownPanel.Current is not { } rite) return;

        // Reversing an event rebuilds this panel without calling GameController.ShowRite.
        TrackEvent(shownPanel, rite);
    }

    private void TrackEvent(RitePanelShowController currentPanel, Rite rite)
    {
        panel = currentPanel;
        if (eventUid != rite.uid)
        {
            eventUid = rite.uid;
            paused = false;
            selectedSlot = null;
            nativeSlotFilter = null;
            slotRollAttributes = null;
            slotRequirementAttribute = null;
            slotRequirementRead = false;
            attributeSlot = NoSlot;
        }

        dirty = true;
    }

    private static void OnUpdateHand(GameController __instance)
    {
        if (instance is not { } feature || !feature.Available || !feature.Enabled) return;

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
            feature.CloseEvent();
    }

    private static void OnGameDestroyed()
    {
        if (instance is not { } feature) return;

        feature.CloseEvent();
        feature.game = null;
    }

    private static void OnChooseSlot(CardSlotController __0)
    {
        if (instance is not { panel: not null, game: not null } feature || !feature.Available || !feature.Enabled) return;

        try
        {
            feature.TrackSelectedSlot(__0);
        }
        catch (Exception ex)
        {
            feature.hookFailure = ex;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void TrackSelectedSlot(CardSlotController slot)
    {
        selectedSlot = slot != null && game!.CurrentSlot == slot.Index ? slot : null;
        dirty = true;
    }

    private static void OnClearSlot()
    {
        if (instance is not { panel: not null } feature) return;

        feature.selectedSlot = null;
        feature.nativeSlotFilter = null;
        feature.dirty = true;
    }

    private static void OnNativeFilterStart(GameController __instance, Il2CppSystem.Func<Card, bool> __0, bool __1, out bool __state)
    {
        __state = false;
        if (instance is not { canRankHand: true, attributes.Count: > 0, filterPositions: null } feature) return;
        if (!feature.Available || !feature.Enabled) return;

        try
        {
            feature.BeginNativeFilter(__instance, __0, __1);
            __state = true;
        }
        catch (Exception ex)
        {
            // Leave the original filter running and remove the hooks from the frame pump after it returns.
            feature.hookFailure = ex;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void BeginNativeFilter(GameController controller, Il2CppSystem.Func<Card, bool> filter, bool select)
    {
        SelectAttributes(controller.CurrentSlot);

        // The vanilla filter rewrites hand positions. Use its matching rule and keep the layout changes temporary.
        var positions = new List<NativePosition>();
        var playerCards = Common.Player.cards;
        for (var i = 0; i < playerCards.Count; i++)
        {
            var card = playerCards[i];
            if (card != null && NativeCard.IsHandCard(card)) positions.Add(new NativePosition(card, card.bag, card.bagpos));
        }

        nativeSlotFilter = filter;
        filterPositions = positions;
        pendingSlotSelection = select;
        dirty = true;
    }

    private static void OnNativeFilterFinish(bool __state)
    {
        if (!__state || instance is not { } feature) return;

        feature.pendingSlotSelection = false;
        try
        {
            feature.RestoreFilterPositions();
            feature.filterPositions = null;
        }
        catch (Exception ex)
        {
            feature.hookFailure ??= ex;
        }
    }

    private static void OnSelectFilteredCard(ref GameObject __0)
    {
        if (instance is not { pendingSlotSelection: true } feature || !feature.Available || !feature.Enabled) return;

        try
        {
            var sortedCard = feature.SelectFilteredCard(__0);
            if (sortedCard != null) __0 = sortedCard;
        }
        catch (Exception ex)
        {
            feature.hookFailure = ex;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private GameObject? SelectFilteredCard(GameObject selection)
    {
        if (selection == null) return null;

        var nativeCard = selection.GetComponent<CardController>()?.card;
        if (nativeCard == null || nativeCard.gameObject != selection || !NativeCard.IsCurrentHandCard(nativeCard)) return null;

        // Only redirect the native filter's selection of an eligible card from the active hand.
        var filter = nativeSlotFilter;
        if (filter == null || !filter.Invoke(nativeCard)) return null;

        pendingSlotSelection = false;

        return FindFirstEligibleCard(nativeCard.bag, filter);
    }

    private GameObject? FindFirstEligibleCard(int group, Il2CppSystem.Func<Card, bool> filter)
    {
        if (filterPositions is not { } positions) return null;

        originalGroups.TryGetValue(group, out var baseline);
        GameObject? first = null;
        var firstOrder = default(HandOrder);
        var firstRank = int.MaxValue;
        Span<int> values = stackalloc int[MaxAttributes];
        foreach (var position in positions)
        {
            var card = position.Card;
            if (card.bag != group || !NativeCard.IsCurrentHandCard(card) || !filter.Invoke(card)) continue;

            var view = card.gameObject;
            if (view == null || !view.activeInHierarchy) continue;

            if (paused)
            {
                var controller = view.GetComponent<CardController>();
                if (controller == null || !ranks.TryGetValue(controller.Pointer, out var rank) || rank >= firstRank) continue;

                firstRank = rank;
            }
            else
            {
                var index = baseline?.IndexOf(card.uid) ?? -1;
                if (index < 0) index = (baseline?.Count ?? 0) + position.Position;

                var order = ScoreCard(card, matches: true, activeFilter: true, values: values) with { Baseline = index };
                if (first != null && HandOrder.Compare(order, firstOrder) >= 0) continue;

                firstOrder = order;
            }

            first = view;
        }

        return first;
    }

    private static void OnSavePlayer()
    {
        if (instance is not { filterPositions: not null } feature) return;

        try
        {
            feature.RestoreFilterPositions();
        }
        catch (Exception ex)
        {
            feature.hookFailure ??= ex;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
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
        if (instance is not { canRankHand: true, attributes.Count: > 0 } feature || !feature.Available || !feature.Enabled) return true;

        feature.paused = false;
        feature.dirty = true;

        return false;
    }

    private static bool OnManualOrder(CardController __0, CardController __1)
    {
        if (instance is not { canRankHand: true, attributes.Count: > 0 } feature || !feature.Available || !feature.Enabled) return true;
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
        if (failed || hookFailure is not null || ranks.Count == 0) return false;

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

        if (!dirty) dirty = CardOverlay.AnyReady(waitingParents);
        if (!dirty || panel == null)
        {
            UpdateIconTooltip();
            return;
        }

        if (dragging && (Mouse.current?.leftButton.isPressed ?? false)) return;

        dragging = false;
        dirty = false;
        if (!game.HasRitePanelShow() || panel.Current is not { } rite)
        {
            CloseEvent();
            return;
        }

        var start = diagnostics.Value ? Stopwatch.GetTimestamp() : 0;
        ReadAttributes();
        showCharacterRequirement = eventAttributes.Count == 0 && TryAddSlotRequirementAttribute(rite);
        canRankHand = !rite.start && !showCharacterRequirement;
        if (!canRankHand)
        {
            selectedSlot = null;
            nativeSlotFilter = null;
            paused = false;
            ranks.Clear();
            originalGroups.Clear();
        }

        SelectAttributes(canRankHand ? game.CurrentSlot : NoSlot);
        if (attributes.Count == 0)
        {
            ResetHand();
            return;
        }

        if (!showCharacterRequirement) ReadSlots();

        RefreshCards();
        UpdateIconTooltip();
        if (start != 0)
        {
            var elapsed = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
            host.Log.LogDebug($"Event {rite.id}: {cards.Count} hand cards, {usedOverlays.Count} overlays, {elapsed:F2} ms refresh.");
        }
    }

    private void ReadAttributes()
    {
        eventAttributes.Clear();
        var displayed = panel!.RiteTitle.tagTips;
        if (displayed == null) return;

        foreach (var pair in displayed)
        {
            var view = pair.Value;
            var tag = view.Tag;
            if (view.TagNode == null || view.image == null || view.image.sprite == null) continue;
            if (view.textValue == null || view.textValue.font == null) continue;
            if (Array.IndexOf(GameAssets.AttributeCodes, view.TagNode.code) < 0) continue;

            if (eventAttributes.Exists(attribute => attribute.Tag == tag)) continue;
            eventAttributes.Add(new EventAttribute(tag, view.TagNode, view.image.sprite, view.textValue.font));
        }
    }

    private bool TryAddSlotRequirementAttribute(Rite rite)
    {
        if (!slotRequirementRead && rite.data is { } node)
        {
            slotRequirementAttribute = SlotRequirementAttributeReader.Find(node);
            slotRequirementRead = true;
        }

        if (slotRequirementAttribute is not { } code) return false;

        var tagNode = Common.GetTagNode(code);
        var icon = GameAssets.FindIcon(tagNode);
        var font = GameAssets.FindValueFont(game!);
        if (tagNode == null || icon == null || font == null) return false;

        eventAttributes.Add(new EventAttribute(code, tagNode, icon, font));

        return true;
    }

    private void SelectAttributes(int slot)
    {
        attributes.Clear();
        if (slot >= 0 && eventAttributes.Count > 0)
        {
            slotRollAttributes ??= ReadSlotRollAttributes();
            if (slotRollAttributes.Find(slot) is { } tags)
            {
                foreach (var attribute in eventAttributes)
                {
                    if (tags.Contains(attribute.TagNode.code)) attributes.Add(attribute);
                }

                if (attributes.Count != tags.Count) attributes.Clear();
            }
        }

        if (slot != attributeSlot) ClearIconTooltip();

        attributeSlot = slot;
        if (attributes.Count == 0) attributes.AddRange(eventAttributes);
    }

    private SlotRollAttributes ReadSlotRollAttributes()
    {
        var result = new SlotRollAttributes();
        var node = panel!.Current?.data;
        if (node == null) return result;

        try
        {
            ReadSettlements(node.settlement_prior);
            ReadSettlements(node.settlement);
            ReadSettlements(node.settlement_extre);
        }
        catch (Exception ex)
        {
            host.Log.LogWarning($"Could not read slot-specific roll attributes: {ex.Message}");
            return new SlotRollAttributes();
        }

        return result;

        void ReadSettlements(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<RiteNode.Settlement>? settlements)
        {
            if (settlements == null) return;

            foreach (var settlement in settlements) ReadCondition(settlement?.condition);
        }

        void ReadCondition(ICondition? condition)
        {
            if (condition == null) return;

            if (condition.TryCast<ConditionContainer>() is { conditions: { } children })
            {
                foreach (var child in children) ReadCondition(child);
                return;
            }

            if (condition.TryCast<FuncCompare>() is not { } roll) return;

            var type = roll.type.AsSpan();
            if (type.Length < 2 || type[0] != 'r' || !int.TryParse(type[1..], out _)) return;

            var tokens = roll.tokens;
            var expression = new List<string>(tokens.Count);
            foreach (var token in tokens) expression.Add(token);

            result.AddRoll(expression);
        }
    }

    private void UpdateIconTooltip()
    {
        if (tooltipUnavailable || panel == null || dragging || overlays.Count == 0 || SettingsOpen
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
        ShowIconTooltip(tooltipTitle, target);
    }

    private void ClearIconTooltip()
    {
        var title = tooltipTitle;
        var tip = iconTooltip;
        tooltipTag = null;
        tooltipTitle = null;
        iconTooltip = null;
        if (tip is null) return;

        try
        {
            if (TryRetireNativeTooltip(title, tip)) return;
        }
        catch (Exception ex)
        {
            tooltipUnavailable = true;
            host.Log.LogWarning($"Could not retire the native attribute tooltip: {ex.Message}");
        }

        if (!FxQolPlugin.TryRelease(() => DestroyIconTooltip(tip), host.Log, "attribute tooltip"))
            tooltipUnavailable = true;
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

    private void ShowIconTooltip(RitePanelTitleController title, CardTagController tag)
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

            if (iconTooltip != null && game != null) RaiseIconTooltip(iconTooltip, game.hand);
        }
        catch (Il2CppInterop.Runtime.Il2CppException ex)
        {
            tooltipUnavailable = true;
            host.Log.LogWarning($"The native attribute tooltip is unavailable: {ex.Message}");
            ClearIconTooltip();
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
            if (!canvas.isActiveAndEnabled || (!canvas.isRootCanvas && !canvas.overrideSorting)) return;

            var layer = SortingLayer.GetLayerValueFromID(canvas.sortingLayerID);
            var frontLayer = SortingLayer.GetLayerValueFromID(front.sortingLayerID);
            if (layer > frontLayer || (layer == frontLayer && canvas.sortingOrder > front.sortingOrder)) front = canvas;
        }
    }

    private void ReadSlots()
    {
        slots.Clear();
        var visibleSlots = panel!.Slots;
        for (var i = 0; i < visibleSlots.Count; i++)
        {
            var slot = visibleSlots[i];
            if (slot == null || slot.Slot.is_enemy) continue;
            if (canRankHand && (!slot.can_move || slot.Current is { } occupant && !slot.CanMove(occupant))) continue;

            slots.Add(slot);
        }
    }

    private void RefreshCards()
    {
        var hand = game!.hand;
        var views = hand.GetComponentsInChildren<CardController>();
        var compact = CardOverlay.IsCompactHand(hand, views.Length);

        cards.Clear();
        usedOverlays.Clear();
        waitingParents.Clear();
        var activeFilter = nativeSlotFilter != null || selectedSlot != null;
        Span<int> values = stackalloc int[MaxAttributes];

        foreach (var controller in views)
        {
            var card = controller.card;
            if (card == null || !NativeCard.IsCurrentHandCard(card)) continue;

            var matches = nativeSlotFilter != null
                ? nativeSlotFilter.Invoke(card)
                : selectedSlot == null || selectedSlot.IsCardSatisified(card);

            var rank = ScoreCard(card, matches, activeFilter, values);
            if (rank.Scored) RefreshOverlay(controller, values, compact);

            cards.Add(new RankedCard(controller.Pointer, card.uid, card.bag, card.bagpos, controller.transform.GetSiblingIndex(), rank));
        }

        RefreshSlottedCards(values);
        HideUnusedOverlays();
        if (canRankHand && !paused) RankCards();
    }

    private void RefreshSlottedCards(Span<int> values)
    {
        var visibleSlots = panel!.Slots;
        foreach (var slot in visibleSlots)
        {
            if (slot == null || slot.Slot.is_enemy || slot.Current is not { } card) continue;
            if (showCharacterRequirement && slot.Slot.open_adsorb) continue;

            var view = card.gameObject;
            if (view == null || !view.activeInHierarchy) continue;

            var controller = view.GetComponent<CardController>();
            if (controller == null) continue;

            var score = ScoreCard(card, matches: true, activeFilter: true, values: values);
            if (score.Scored) RefreshOverlay(controller, values, compact: false);
        }
    }

    private HandOrder ScoreCard(Card card, bool matches, bool activeFilter, Span<int> values)
    {
        // Book stats shows what books give their reader, so books only follow slot matching here.
        if (NativeCard.GetTag(card, BookStatsFeature.BookTag) > 0) return new HandOrder { MatchesSlot = matches };

        var character = NativeCard.IsChar(card);
        if (showCharacterRequirement && !character) return new HandOrder { MatchesSlot = matches };

        var equipment = !character && NativeCard.GetTag(card, EquipmentTag) > 0;
        if (!character && !equipment && (!matches || card.Type != "item")) return new HandOrder { MatchesSlot = matches };

        values = values[..attributes.Count];
        for (var i = 0; i < values.Length; i++) values[i] = NativeCard.GetTagWithDiff(card, attributes[i].Tag, out _);

        if (showCharacterRequirement) return new HandOrder { MatchesSlot = matches, Scored = true };

        // The game multiplies effective tag values by stack size, but a consumable contributes one copy.
        var copies = character ? 1 : card.count;
        if (copies <= 1 || NativeCard.GetTag(card, ConsumableTag) <= 0) copies = 1;
        var rerolls = character ? 0 : NativeCard.GetTagWithDiff(card, RerollTag, out _);
        var contribution = RollContribution.Normalize(values, rerolls, copies);

        var contributes = character || contribution.HasAttributes || contribution.Rerolls > 0;
        var eligible = matches && contributes && (activeFilter || slots.Exists(slot => slot.IsCardSatisified(card)));
        var scored = character || equipment || eligible;

        return new HandOrder(
            MatchesSlot: matches,
            Scored: scored,
            Equipment: equipment,
            Eligible: eligible,
            Score: contribution.AttributeTotal,
            Rerolls: contribution.Rerolls,
            Baseline: 0);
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
        var parent = CardOverlay.FindParent(controller, position);

        // The overlay goes with the card visual when the game replaces it.
        if (!overlays.TryGetValue(controller.Pointer, out var overlay) || !overlay.IsAlive)
        {
            overlay = new CardOverlay(parent);
            overlays[controller.Pointer] = overlay;
        }

        overlayStats.Clear();

        for (var i = 0; i < attributes.Count; i++)
        {
            var value = values[i].ToString(CultureInfo.InvariantCulture);
            overlayStats.Add(new OverlayStat(attributes[i].Icon, attributes[i].ValueFont, value));
        }

        var name = CardOverlay.FindCardName(controller);

        // An overlay that cannot be laid out yet stays hidden until its parent is ready instead of being rebuilt.
        usedOverlays.Add(controller.Pointer);
        if (!overlay.Refresh(overlayStats, overlayStats.Count, position, scaleValue, compact, parent, name)) waitingParents.Add(parent);
    }

    private void HideUnusedOverlays()
    {
        inactiveOverlays.Clear();
        foreach (var (pointer, overlay) in overlays)
        {
            if (usedOverlays.Contains(pointer)) continue;

            overlay.Destroy();
            inactiveOverlays.Add(pointer);
        }

        foreach (var pointer in inactiveOverlays) overlays.Remove(pointer);
    }

    public void ChangePlacement(OverlayPlacement value)
    {
        placement.Value = value;
        MarkDirty();
    }

    public void AdjustScale(float direction)
    {
        scaleValue = Mathf.Clamp(scaleValue + ScaleStep * direction, MinScale, MaxScale);
        scale.Value = scaleValue;
        MarkDirty();
    }

    private void CloseEvent()
    {
        hoveredCard = null;
        hoverCamera = null;
        panel = null;
        selectedSlot = null;
        nativeSlotFilter = null;
        slotRollAttributes = null;
        slotRequirementAttribute = null;
        attributeSlot = NoSlot;
        eventUid = 0;
        dirty = false;
        canRankHand = false;
        slotRequirementRead = false;
        showCharacterRequirement = false;
        dragging = false;
        paused = false;
        originalGroups.Clear();
        ResetHand();
    }

    private void ResetHand()
    {
        ClearIconTooltip();
        foreach (var overlay in overlays.Values) overlay.Destroy();

        overlays.Clear();
        usedOverlays.Clear();
        waitingParents.Clear();
        eventAttributes.Clear();
        attributes.Clear();
        cards.Clear();
        slots.Clear();
        ranks.Clear();
    }

    private readonly record struct NativePosition(Card Card, int Group, int Position);

    private readonly record struct RankedCard(nint Controller, int Id, int Group, int NativePosition, int Sibling, HandOrder Order);
}
