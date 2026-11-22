extern alias GameCommon;

using System.Runtime.InteropServices;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using NativeCard = GameCommon::CardExtensions;
using Object = UnityEngine.Object;

namespace SultansGameFxQol.EventCharacters;

internal sealed class EventCharacterLabels
{
    private const string PatchId = "local.sultansgame.fxqol.characters";

    private static EventCharacterLabels? instance;
    private readonly ConfigEntry<bool> preference;
    private readonly ManualLogSource log;
    private readonly Dictionary<nint, RiteRender> renders = new();
    private readonly Dictionary<nint, MapLabel> labels = new();
    private readonly Dictionary<nint, EventDefinition> definitions = new();
    private readonly Dictionary<int, CardIdentity> identities = new();
    private readonly HashSet<int> placed = new();
    private readonly List<CharacterSlot> slots = new();
    private readonly HashSet<int> referencedIds = new();
    private readonly HashSet<IdentityTag> referencedRoles = new();
    private Harmony? harmony;
    private bool dirty;
    private bool failed;

    public EventCharacterLabels(ConfigEntry<bool> preference, ManualLogSource log)
    {
        this.preference = preference;
        this.log = log;
    }

    public bool Enabled => preference.Value;
    public bool Available => harmony != null && !failed;

    public void Load()
    {
        try
        {
            harmony = new Harmony(PatchId);
            Patch(typeof(RiteRender), nameof(RiteRender.Init), nameof(Register));
            Patch(typeof(RiteRender), nameof(RiteRender.OnDestroy), nameof(Unregister));
            Patch(typeof(RiteRender), nameof(RiteRender.UpdateRiteShow), nameof(Invalidate));
            Patch(typeof(RiteRender), nameof(RiteRender.OnRiteShow), nameof(Invalidate));
            Patch(typeof(RiteRender), nameof(RiteRender.UpdateTitleOutLineWidth), nameof(Invalidate));
            Patch(typeof(RiteRender), nameof(RiteRender.OnLanguageChanged), nameof(Invalidate));
            Patch(typeof(Rite), nameof(Rite.NotifyPropertyChanged), nameof(Invalidate));
            Patch(typeof(RitePanelShowController), nameof(RitePanelShowController.SetCard), nameof(Invalidate));
            Patch(typeof(RitePanelShowController), nameof(RitePanelShowController.TryUpdateCard), nameof(Invalidate));
            Patch(typeof(RitePanelShowController), nameof(RitePanelShowController.OnClose), nameof(Invalidate));
            Patch(typeof(CardSlotController), nameof(CardSlotController.AddCard), nameof(Invalidate));
            Patch(typeof(CardSlotController), nameof(CardSlotController.RemoveCard), nameof(Invalidate));
            Patch(typeof(Player), nameof(Player.NotifyCardsChanged), nameof(Invalidate));
            Patch(typeof(Player), nameof(Player.NotifyRitesChanged), nameof(Invalidate));
            Patch(typeof(Player), nameof(Player.NotifyPlayerCardNameChanged), nameof(Invalidate));
            Patch(typeof(Card), nameof(Card.NotifyPropertyChanged), nameof(InvalidateCard));
            Patch(typeof(Card), $"set_{nameof(Card.rareup)}", nameof(Invalidate));

            instance = this;
            log.LogInfo("Event character label hooks active.");
        }
        catch (Exception ex)
        {
            log.LogError($"Could not enable event character labels: {ex}");
            Unload();
        }
    }

    public void Unload()
    {
        failed = true;
        instance = null;
        if (harmony is { } patches && FxQolPlugin.TryRelease(patches.UnpatchSelf, log, "event character label hooks")) harmony = null;
        FxQolPlugin.TryRelease(Reset, log, "event character label display state");
    }

    public void Reset()
    {
        ClearLabels();
        renders.Clear();
        definitions.Clear();
        dirty = false;
    }

    public void SetEnabled(bool value)
    {
        try
        {
            preference.Value = value;
            if (value) dirty = true;
            else ClearLabels();
        }
        catch (Exception ex)
        {
            StopAfterIntegrationFailure(ex);
        }
    }

    public void Tick()
    {
        if (!Available || !Enabled || !dirty) return;

        dirty = false;
        try
        {
            Refresh();
        }
        catch (Exception ex)
        {
            StopAfterIntegrationFailure(ex);
        }
    }

    private void StopAfterIntegrationFailure(Exception failure)
    {
        log.LogError($"Event character labels stopped after an integration failure: {failure}");
        Unload();
    }

    private void Patch(Type type, string target, string callback)
    {
        var method = AccessTools.DeclaredMethod(type, target) ?? throw new MissingMethodException(type.FullName, target);
        harmony!.Patch(method, postfix: new HarmonyMethod(typeof(EventCharacterLabels), callback));
    }

    private static void Register(RiteRender __instance)
    {
        if (instance is not { failed: false } feature) return;

        feature.renders[__instance.Pointer] = __instance;
        Invalidate();
    }

    private static void Unregister(RiteRender __instance)
    {
        if (instance is not { } feature) return;

        feature.renders.Remove(__instance.Pointer);
        Invalidate();
    }

    private static void Invalidate()
    {
        if (instance is { failed: false, Enabled: true } feature) feature.dirty = true;
    }

    private static void InvalidateCard(string __1)
    {
        if (__1 is "id" or "tag" or "custom_name") Invalidate();
    }

    private void Refresh()
    {
        foreach (var pointer in labels.Keys)
            if (!renders.ContainsKey(pointer)) RemoveLabel(pointer);

        var player = Common.Player;
        if (player == null) return;

        identities.Clear();
        var cards = player.cards;
        foreach (var card in cards) ReadCard(card);

        var rites = player.rites;
        foreach (var rite in rites)
        {
            if (rite != null) ReadCards(rite);
        }

        foreach (var (pointer, render) in renders)
        {
            // Collapsed events get labels once the first hover expands them (isShowing); is_show marks events the game keeps expanded.
            if (render == null || render.rite is not { start: false, IsCleaned: false } rite || !(rite.is_show || render.isShowing) ||
                render.TitleBGImage == null || render.Title == null || render.Title.font == null || CharacterRequirements.IsRoutine(rite.id))
            {
                RemoveLabel(pointer);
                continue;
            }

            var descriptions = Describe(rite);
            if (descriptions.Length == 0)
            {
                RemoveLabel(pointer);
                continue;
            }

            var title = render.Title;
            var titleRect = title.rectTransform;
            if (!labels.TryGetValue(pointer, out var label) || !label.IsFor(rite.uid, titleRect))
            {
                RemoveLabel(pointer);
                label = new MapLabel(rite.uid, titleRect, title.font);
                labels[pointer] = label;
            }

            label.Refresh(title, render.TitleBGImage.rectTransform, descriptions);
        }
    }

    private string[] Describe(Rite rite)
    {
        var node = rite.data;
        if (node == null || node.cards_slot == null) return Array.Empty<string>();

        if (!definitions.TryGetValue(node.Pointer, out var definition))
        {
            var parsed = new List<SlotDefinition>();
            foreach (var pair in node.cards_slot)
            {
                var slot = pair.Value;
                if (slot == null || slot.open_adsorb || pair.Key.Length < 2 || pair.Key[0] != 's') continue;
                if (!int.TryParse(pair.Key.AsSpan(1), out var index) || index < 1) continue;

                var condition = ReadCondition(slot.condition);
                parsed.Add(new SlotDefinition(index - 1, condition, slot.is_empty));
            }

            parsed.Sort(static (left, right) => left.Index.CompareTo(right.Index));
            definition = new EventDefinition(parsed.ToArray(), ReadStartConditions(node));
            definitions[node.Pointer] = definition;
        }

        if (definition.Slots.Length == 0) return Array.Empty<string>();

        placed.Clear();
        slots.Clear();
        referencedIds.Clear();
        referencedRoles.Clear();
        var cards = rite.cards;
        if (cards != null)
        {
            foreach (var card in cards)
            {
                if (card != null) placed.Add(card.id);
            }
        }

        foreach (var slot in definition.Slots)
        {
            var occupied = cards != null && slot.Index < cards.Count && cards[slot.Index] != null;
            if (!occupied) slot.Condition.CollectIdentities(referencedIds, referencedRoles);
            var characterSlot = new CharacterSlot(slot.Condition, slot.Optional, Automatic: false, occupied) { Index = slot.Index };
            slots.Add(characterSlot);
        }

        foreach (var id in referencedIds)
        {
            if (identities.ContainsKey(id)) continue;

            var card = Common.GetCardNode(id);
            if (card != null) identities.Add(id, ReadIdentity(card, NativeCard.GetName(card), ReadRole(card)) with { Owned = false });
        }

        var activeSlots = CollectionsMarshal.AsSpan(slots);

        return CharacterRequirements.Describe(rite.id, activeSlots, identities, placed, definition.StartCondition);
    }

    private void ReadCards(Rite rite)
    {
        var cards = rite.cards;
        if (cards == null) return;

        foreach (var card in cards) ReadCard(card);
    }

    private void ReadCard(Card? card)
    {
        if (card == null || identities.ContainsKey(card.id)) return;

        var node = card.data;
        if (node == null || !NativeCard.IsChar(card)) return;

        var role = ReadRole(node);
        if (NativeCard.HasTag(card, "player")) role = IdentityTag.Player;
        else if (NativeCard.HasTag(card, "wife")) role = IdentityTag.Wife;
        else if (NativeCard.HasTag(card, "falajie")) role = IdentityTag.Faraj;

        var identity = ReadIdentity(node, NativeCard.GetName(card), role);
        if (identity.Id == CharacterRequirements.LadyBeckyId) identity = identity with { LiveRarity = card.Rare };

        identities.Add(card.id, identity);
    }

    private static IdentityTag ReadRole(CardNode card)
    {
        if (NativeCard.HasTag(card, "player")) return IdentityTag.Player;
        if (NativeCard.HasTag(card, "wife")) return IdentityTag.Wife;
        if (NativeCard.HasTag(card, "falajie")) return IdentityTag.Faraj;

        return IdentityTag.None;
    }

    private static CardIdentity ReadIdentity(CardNode node, string? name, IdentityTag role) => new(node.id, node.type, role, name ?? "");

    private static StartCondition? ReadStartConditions(RiteNode node)
    {
        if (node.waiting_round != 0 || node.open_conditions is not { Length: > 0 } conditions) return null;

        var clauses = new List<StartCondition>();
        foreach (var condition in conditions) clauses.Add(ReadStartCondition(condition?.condition));

        return new StartCondition.Group(Any: false, clauses.ToArray());
    }

    private static StartCondition ReadStartCondition(ICondition? condition)
    {
        if (condition == null) return new StartCondition.Unknown();
        if (condition.TryCast<SlotExists>() is { invert: false } occupied) return new StartCondition.OccupiedSlot(occupied.index);

        if (condition.TryCast<SlotHasTag>() is
            {
                tag: "player" or "主角",
                filter: { filterType: OperationFilter.FilterType.Index } filter,
                compare: { } comparison,
            } tagged)
        {
            var value = tagged.Value;
            if (!comparison.Check(0, value) && comparison.Check(1, value)) return new StartCondition.OccupiedSlot(filter.slot_index, PlayerTag: true);
        }

        if (condition.TryCast<AllCondition>() is { } all) return ReadGroup(all, any: false);
        if (condition.TryCast<AnyCondition>() is { } any) return ReadGroup(any, any: true);

        return new StartCondition.Unknown();

        static StartCondition ReadGroup(ConditionContainer group, bool any)
        {
            var children = new List<StartCondition>();
            foreach (var child in group.conditions) children.Add(ReadStartCondition(child));

            return new StartCondition.Group(any, children.ToArray());
        }
    }

    private static SlotCondition ReadCondition(ICondition? condition)
    {
        if (condition == null) return new SlotCondition.Unknown();

        if (condition.TryCast<IsCardId>() is { } id)
        {
            var ids = new List<int>();
            if (id.Values != null)
            {
                foreach (var value in id.Values) ids.Add(value);
            }
            else ids.Add(id.Value);

            return Negate(new SlotCondition.Ids(ids.ToArray()), id.invert);
        }

        if (condition.TryCast<IsCardType>() is { } type)
        {
            var types = new List<string>();
            if (type.Values != null)
            {
                foreach (var value in type.Values) types.Add(value);
            }
            else types.Add(type.Value);

            return Negate(new SlotCondition.Types(types.ToArray()), type.invert);
        }

        if (condition.TryCast<HasTag>() is { } tag)
        {
            var role = tag.tagCode switch
            {
                "player" or "主角" => IdentityTag.Player,
                "wife" or "妻子" => IdentityTag.Wife,
                "falajie" or "法拉杰" => IdentityTag.Faraj,
                _ => IdentityTag.None,
            };

            var comparison = tag.compare;
            if (role != IdentityTag.None && comparison != null)
            {
                var withoutTag = comparison.Check(0, tag.Value);
                var withTag = comparison.Check(1, tag.Value);
                if (withTag != withoutTag) return Negate(new SlotCondition.Role(role), withoutTag);
            }
        }

        if (condition.TryCast<ConditionContainer>() is { } group)
        {
            var children = new List<SlotCondition>();
            foreach (var child in group.conditions) children.Add(ReadCondition(child));

            var notAny = condition.TryCast<NotAnyCondition>() != null;
            var any = notAny || condition.TryCast<AnyCondition>() != null;
            var negate = notAny || condition.TryCast<NotCondition>() != null;

            return Negate(new SlotCondition.Group(any, children.ToArray()), negate);
        }

        return new SlotCondition.Unknown();
    }

    private static SlotCondition Negate(SlotCondition condition, bool negate) => negate ? new SlotCondition.Negated(condition) : condition;

    private void RemoveLabel(nint pointer)
    {
        if (!labels.TryGetValue(pointer, out var label)) return;

        label.Destroy();
        labels.Remove(pointer);
    }

    private void ClearLabels()
    {
        foreach (var label in labels.Values) label.Destroy();
        labels.Clear();
    }

    private readonly record struct EventDefinition(SlotDefinition[] Slots, StartCondition? StartCondition);
    private readonly record struct SlotDefinition(int Index, SlotCondition Condition, bool Optional);

    private sealed class MapLabel
    {
        private const float SidePadding = 5f;
        private const float VerticalPadding = 3f;
        private const float Gap = 2f;
        private const float RelativeFontSize = 0.6f;

        private readonly int uid;
        private readonly RectTransform root;
        private readonly TextMeshProUGUI label;

        public MapLabel(int uid, RectTransform anchor, TMP_FontAsset font)
        {
            this.uid = uid;
            root = EventSort.CardOverlay.CreateRect("Event character labels", anchor);
            try
            {
                root.anchorMin = anchor.pivot;
                root.anchorMax = anchor.pivot;
                root.pivot = new Vector2(0, 1);
                var background = root.gameObject.AddComponent<Image>();
                background.color = new Color(0.08f, 0.05f, 0.03f, 0.88f);
                background.raycastTarget = false;

                label = EventSort.CardOverlay.CreateText("Character requirements", root, font);
                EventSort.CardOverlay.Place(label.rectTransform, 0, 0, 1, 1);
                label.rectTransform.offsetMin = new Vector2(SidePadding, VerticalPadding);
                label.rectTransform.offsetMax = new Vector2(-SidePadding, -VerticalPadding);
                label.alignment = TextAlignmentOptions.TopLeft;
                label.enableAutoSizing = false;
                label.enableWordWrapping = true;
                label.richText = false;
            }
            catch
            {
                Destroy();
                throw;
            }
        }

        public bool IsFor(int riteUid, RectTransform anchor) => root != null && uid == riteUid && root.parent == anchor;

        public void Refresh(TMP_Text title, RectTransform titleBacking, string[] lines)
        {
            GameAssets.SetFont(label, title.font);
            label.fontSize = title.fontSize * RelativeFontSize;
            label.text = string.Join("\n", lines);

            // The frame image marks the right edge, while the title glyphs mark where the label starts.
            var backingRect = titleBacking.rect;
            var backingCorner = new Vector3(backingRect.xMax, backingRect.yMin);
            var worldCorner = titleBacking.TransformPoint(backingCorner);
            var localCorner = title.rectTransform.InverseTransformPoint(worldCorner);
            var bounds = title.textBounds;
            var top = Mathf.Min(localCorner.y, bounds.min.y);
            var right = Mathf.Max(localCorner.x, bounds.max.x);
            var available = Mathf.Max(1, right - bounds.min.x - SidePadding);
            var natural = label.GetPreferredValues(label.text, float.PositiveInfinity, float.PositiveInfinity);
            var width = Mathf.Min(available, natural.x);
            if (natural.x > available)
            {
                // Wrap long lines at spaces. Extend the backing only far enough to keep a word intact.
                foreach (var line in lines)
                {
                    foreach (var word in line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var size = label.GetPreferredValues(word, float.PositiveInfinity, float.PositiveInfinity);
                        width = Mathf.Max(width, size.x);
                    }
                }
            }

            var content = label.GetPreferredValues(label.text, width, float.PositiveInfinity);
            root.anchoredPosition = new Vector2(bounds.min.x - SidePadding, top - Gap);
            root.sizeDelta = new Vector2(width + 2 * SidePadding, content.y + 2 * VerticalPadding);
        }

        public void Destroy()
        {
            if (root == null) return;

            root.gameObject.SetActive(false);
            Object.Destroy(root.gameObject);
        }
    }
}
