extern alias GameCommon;

using System.Globalization;
using System.Text.Json;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using SultansGameFxQol.BookStats;
using SultansGameFxQol.EventSort;
using UnityEngine;
using UnityEngine.InputSystem;
using NativeCard = GameCommon::CardExtensions;

namespace SultansGameFxQol.SlotRewards;

internal sealed class SlotRewardFeature
{
    private const string PatchId = "local.sultansgame.fxqol.slotrewards";
    private const string OverlayName = "Slot reward preview";

    private static SlotRewardFeature? instance;

    private readonly ConfigEntry<bool> preference;
    private readonly ManualLogSource log;
    private readonly AttributeTooltip tooltip;
    private readonly OverlayPresets presets;
    private readonly Dictionary<int, SlotRewardRules?> rulesByEvent = new();
    private readonly Dictionary<int, RewardCard?> cards = new();
    private readonly Dictionary<nint, SlotBadge> badges = new();
    private readonly HashSet<nint> usedBadges = new();
    private readonly List<nint> staleBadges = new();
    private readonly List<RectTransform> waiting = new();
    private readonly List<OverlayStat> stats = new();
    private readonly Dictionary<string, string> tagCodes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, OverlayAttribute> eventAttributes = new(StringComparer.Ordinal);

    private Harmony? harmony;
    private RitePanelShowController? panel;
    private int eventUid;
    private int eventId;
    private bool dirty;

    public SlotRewardFeature(
        ConfigEntry<bool> preference,
        ManualLogSource log,
        AttributeTooltip tooltip,
        OverlayPresets presets)
    {
        this.preference = preference;
        this.log = log;
        this.tooltip = tooltip;
        this.presets = presets;
    }

    public bool Enabled => preference.Value;
    public bool Available => harmony is not null && instance == this;

    public void Load()
    {
        harmony = new Harmony(PatchId);
        Patch(typeof(CardSlotController), nameof(CardSlotController.SetCard));
        Patch(typeof(CardSlotController), nameof(CardSlotController.AddCard));
        Patch(typeof(CardSlotController), nameof(CardSlotController.RemoveCard));
        Patch(typeof(RitePanelShowController), nameof(RitePanelShowController.TryUpdateCard));
        Patch(typeof(RitePanelShowController), nameof(RitePanelShowController.ChooseSlotCard));
        Patch(typeof(RitePanelShowController), nameof(RitePanelShowController.OnConfirm));
        Patch(typeof(RitePanelShowController), nameof(RitePanelShowController.OnClose));
        Patch(typeof(RitePanelTitleController), nameof(RitePanelTitleController.UpdateTagTipsValue));
        Patch(typeof(Card), nameof(Card.NotifyPropertyChanged));
        var show = new[] { typeof(int), typeof(Il2CppSystem.Collections.Generic.List<Card>), typeof(int), typeof(Il2CppSystem.Action) };
        Patch(typeof(RitePanelShowController), nameof(RitePanelShowController.Show), show);

        instance = this;
        log.LogInfo("Slot Reward Preview hooks active.");

        void Patch(Type type, string name, Type[]? parameters = null)
        {
            var method = AccessTools.DeclaredMethod(type, name, parameters) ?? throw new MissingMethodException(type.FullName, name);
            harmony.Patch(method, postfix: new HarmonyMethod(typeof(SlotRewardFeature), nameof(OnChanged)));
        }
    }

    public void Unload()
    {
        instance = null;
        FxQolPlugin.TryRelease(Reset, log, "slot reward display state");
        if (harmony is { } patches && FxQolPlugin.TryRelease(patches.UnpatchSelf, log, "slot reward hooks")) harmony = null;
    }

    public void SetEnabled(bool enabled)
    {
        if (preference.Value == enabled) return;

        preference.Value = enabled;
        if (enabled) Invalidate();
        else Reset();
    }

    public void Invalidate() => dirty = true;

    public void Reset()
    {
        tooltip.Clear(this);
        foreach (var badge in badges.Values)
        {
            badge.Overlay.SetVisible(false);
            badge.Overlay.Destroy();
        }
        badges.Clear();
        waiting.Clear();
        cards.Clear();
        panel = null;
    }

    public void Tick(
        GameController? game,
        EventSortFeature? sort,
        BookStatsFeature? books,
        bool settingsOpen)
    {
        if (!Available || !Enabled) return;

        try
        {
            if (game == null || !game.HasRitePanelShow() || game.ritePanel is not { } shown || shown.Current is not { } rite)
            {
                if (panel != null) Reset();
                return;
            }

            if (panel != shown || eventUid != rite.uid || eventId != rite.id)
            {
                Reset();
                panel = shown;
                eventUid = rite.uid;
                eventId = rite.id;
                dirty = true;
            }

            if (dirty || StatOverlay.AnyReady(waiting)) Refresh(game, shown, rite);

            var mouse = Mouse.current;
            var checkHover = !settingsOpen && mouse != null && !mouse.leftButton.isPressed;
            var pointer = checkHover ? mouse!.position.ReadValue() : default;
            foreach (var badge in badges.Values)
            {
                var card = badge.Slot.Current;
                var view = card?.gameObject;
                var controller = view == null ? null : view.GetComponent<CardController>();
                var existing = controller == null
                    ? null
                    : books?.FindOverlay(controller)?.VisibleBounds ?? sort?.FindOverlay(controller)?.VisibleBounds;

                badge.Overlay.AvoidCardBadge(existing);

                if (!checkHover || badge.Overlay.FindHoveredTag(pointer, badge.Camera, badge.Attributes) is not { } tag) continue;

                tooltip.Request(owner: this, title: shown.RiteTitle, tag: tag, hand: game.hand);
                checkHover = false;
            }
        }
        catch (Exception ex)
        {
            log.LogError($"Slot Reward Preview stopped after an integration failure: {ex}");
            Unload();
        }
    }

    private void Refresh(GameController game, RitePanelShowController shown, Rite rite)
    {
        dirty = false;
        waiting.Clear();
        usedBadges.Clear();
        var rules = FindRules(rite);
        var font = rules is null ? null : GameAssets.FindValueFont(game);
        if (rules is not null && font != null)
        {
            ReadEventAttributes(shown.RiteTitle);
            var slots = shown.Slots;
            cards.Clear();
            foreach (var pair in rite.data.cards_slot)
                if (pair.Key.Length > 1 && pair.Key[0] == 's' && int.TryParse(pair.Key.AsSpan(1), out var index))
                    cards.TryAdd(index, null);

            foreach (var slot in slots)
            {
                if (slot == null) continue;

                var current = slot.Current;
                cards[slot.Index + 1] = current == null ? null : ReadCard(current);
            }

            foreach (var slot in slots)
            {
                if (slot == null || slot.Slot.is_enemy) continue;

                var preset = presets.ForSlot(slot);
                var parent = preset.Parent;
                if (parent == null) continue;
                if (!StatOverlay.IsReady(parent))
                {
                    waiting.Add(parent);
                    continue;
                }

                stats.Clear();
                List<OverlayAttribute>? attributes = null;
                foreach (var reward in rules.Read(slot.Index + 1, cards))
                {
                    if (reward.IsEquipmentSlot || !eventAttributes.TryGetValue(reward.Tag, out var attribute))
                    {
                        if (OverlayPresets.FindAttribute(reward.Tag, font, reward.IsEquipmentSlot) is not { } resolved) continue;

                        attribute = resolved;
                    }

                    attributes ??= new List<OverlayAttribute>();
                    var value = reward.Amount?.ToString("+0", CultureInfo.InvariantCulture) ?? "";
                    stats.Add(attribute.WithValue(value));
                    attributes.Add(attribute);
                }

                if (attributes is null) continue;

                var key = slot.Pointer;
                if (!badges.TryGetValue(key, out var badge) || !badge.Overlay.IsAlive)
                {
                    var canvas = parent.GetComponentInParent<Canvas>()?.rootCanvas;
                    var camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
                    var overlay = new StatOverlay(parent, OverlayName);
                    badge = new SlotBadge(slot: slot, overlay: overlay, camera: camera, attributes: attributes);
                    badges[key] = badge;
                }

                badge.Attributes = attributes;
                badge.Overlay.Refresh(stats, stats.Count, preset);
                usedBadges.Add(key);
            }
        }

        staleBadges.Clear();
        foreach (var (key, badge) in badges)
        {
            if (usedBadges.Contains(key)) continue;

            badge.Overlay.SetVisible(false);
            badge.Overlay.Destroy();
            staleBadges.Add(key);
        }

        foreach (var key in staleBadges) badges.Remove(key);
        if (rules is not null && font == null) dirty = true;
    }

    private void ReadEventAttributes(RitePanelTitleController title)
    {
        eventAttributes.Clear();
        var tags = title.tagTips;
        if (tags == null) return;

        foreach (var pair in tags)
        {
            if (pair.Value != null && OverlayPresets.FromTagView(pair.Value) is { } attribute)
                eventAttributes.TryAdd(attribute.TagNode.code, attribute);
        }
    }

    private SlotRewardRules? FindRules(Rite rite)
    {
        var id = rite.id;
        if (rulesByEvent.TryGetValue(id, out var rules)) return rules;
        if (!SlotRewardRules.IsCurated(id) && rite.data?.cards_slot?.Count != 2) return null;

        var config = Path.Combine(Application.streamingAssetsPath, "config");
        var file = id.ToString(CultureInfo.InvariantCulture) + ".json";
        var path = Path.Combine(config, "rite", file);
        if (!File.Exists(path)) return rulesByEvent[id] = null;

        try
        {
            if (tagCodes.Count == 0) ReadTagCodes(Path.Combine(config, "tag.json"));

            using var stream = File.OpenRead(path);
            using var document = JsonDocument.Parse(stream, SlotRewardRules.JsonOptions);
            rules = new SlotRewardRules(
                definition: document.RootElement.Clone(),
                findTag: tagCodes.GetValueOrDefault,
                advertisedByBook: IsAdvertisedByBook,
                readItemTag: ReadItemTag,
                readCounter: ReadCounter,
                readPlayerTag: ReadPlayerTag);
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            log.LogWarning($"Could not read slot reward definitions for event {id}: {ex.Message}");
        }

        return rulesByEvent[id] = rules;
    }

    private void ReadTagCodes(string path)
    {
        using var stream = File.OpenRead(path);
        using var tags = JsonDocument.Parse(stream, SlotRewardRules.JsonOptions);
        foreach (var entry in tags.RootElement.EnumerateObject())
        {
            var code = entry.Value.GetProperty("code").GetString();
            var name = entry.Value.GetProperty("name").GetString();
            if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(name)) continue;

            tagCodes.TryAdd(code, code);
            tagCodes.TryAdd(name, code);
        }
    }

    private static RewardCard ReadCard(Card card) => new(
        Id: card.id,
        Type: card.Type,
        Tier: card.Rare,
        Tag: tag => NativeCard.GetTag(card, tag),
        HasEquipmentSlot: tag => card.equip_slots?.Contains(tag) == true);

    private static bool IsAdvertisedByBook(int id, string tag)
    {
        var source = Common.GetCardNode(id);

        return source != null && NativeCard.GetTag(source, BookStatsFeature.BookTag) > 0 && NativeCard.GetTag(source, tag) > 0;
    }

    private static int ReadItemTag(int id, string tag)
    {
        var source = Common.GetCardNode(id);

        return source == null ? 0 : NativeCard.GetTag(source, tag);
    }

    private static int ReadCounter(int id) => Common.Player.counter.TryGetValue(id, out var value) ? value : 0;

    private static int ReadPlayerTag(string tag)
    {
        foreach (var card in Common.Player.cards)
            if (card != null && NativeCard.GetTag(card, tag) > 0)
                return 1;

        return 0;
    }

    private static void OnChanged() => instance?.Invalidate();

    private sealed class SlotBadge
    {
        public SlotBadge(
            CardSlotController slot,
            StatOverlay overlay,
            Camera? camera,
            List<OverlayAttribute> attributes)
        {
            Slot = slot;
            Overlay = overlay;
            Camera = camera;
            Attributes = attributes;
        }

        public CardSlotController Slot { get; }
        public StatOverlay Overlay { get; }
        public Camera? Camera { get; }
        public List<OverlayAttribute> Attributes { get; set; }
    }
}
