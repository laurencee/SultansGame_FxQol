extern alias GameCommon;

using System.Diagnostics;
using System.Globalization;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SultansGameFxQol.EventSort;
using TMPro;
using UnityEngine;
using NativeCard = GameCommon::CardExtensions;

namespace SultansGameFxQol.BookStats;

/// <summary>Shows each book card's attribute gains and the attributes its reader needs.</summary>
internal sealed class BookStatsFeature
{
    /// <summary>The tag that marks book cards.</summary>
    public const string BookTag = "read";

    private const string PatchId = "local.sultansgame.fxqol.bookstats";
    private const string OverlayName = "Book stats";

    private static BookStatsFeature? instance;

    private readonly ConfigEntry<bool> preference;
    private readonly ManualLogSource log;
    private readonly Func<OverlayPlacement> placement;
    private readonly Func<float> scale;
    private readonly Dictionary<nint, TrackedBook> books = new();
    private readonly HashSet<string> missingIcons = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> attributeNames = new(StringComparer.Ordinal);
    private readonly Dictionary<nint, bool> compactHands = new();
    private readonly List<OverlayStat> stats = new();
    private readonly List<nint> removed = new();
    private readonly List<RectTransform> waiting = new();
    private Dictionary<int, BookReading>? readings;
    private Harmony? harmony;
    private bool valueFontMissing;
    private bool headingFontMissing;
    private bool eventsMissing;
    private Exception? hookFailure;
    private bool dirty;
    private bool failed;

    public BookStatsFeature(
        ConfigEntry<bool> preference,
        ManualLogSource log,
        Func<OverlayPlacement> placement,
        Func<float> scale)
    {
        this.preference = preference;
        this.log = log;
        this.placement = placement;
        this.scale = scale;
    }

    public bool Enabled => preference.Value;
    public bool Available => harmony != null && !failed && hookFailure is null;

    public void Load()
    {
        try
        {
            harmony = new Harmony(PatchId);
            Patch(typeof(CardController), nameof(CardController.Init), nameof(Track));
            Patch(typeof(CardController), nameof(CardController.InitInBag), nameof(Track));
            Patch(typeof(CardController), nameof(CardController.OnDestroy), nameof(Forget), prefix: true);
            Patch(typeof(GameController), nameof(GameController.UpdateHandCards), nameof(OnGameChanged));
            Patch(typeof(GameController), nameof(GameController.ChangeCurrentBag), nameof(OnGameChanged));
            Patch(typeof(Card), nameof(Card.NotifyPropertyChanged), nameof(OnCardChanged));

            // The language setter swaps the localized fonts before it returns.
            Patch(typeof(Datapool), $"set_{nameof(Datapool.languageCode)}", nameof(OnGameChanged));

            instance = this;
            log.LogInfo("Book stats hooks active.");
        }
        catch (Exception ex)
        {
            log.LogError($"Could not enable book stats: {ex}");
            Unload();
        }
    }

    public void Unload()
    {
        failed = true;
        hookFailure = null;
        instance = null;
        if (harmony is { } patches && FxQolPlugin.TryRelease(patches.UnpatchSelf, log, "book stats hooks")) harmony = null;
        FxQolPlugin.TryRelease(Reset, log, "book stats display state");
    }

    public void Reset()
    {
        ClearOverlays();
        books.Clear();
        waiting.Clear();
        readings = null;
        dirty = false;
    }

    public void SetEnabled(bool value)
    {
        try
        {
            preference.Value = value;
            if (value) dirty = true;
            else ClearOverlays();
        }
        catch (Exception ex)
        {
            StopAfterIntegrationFailure(ex);
        }
    }

    public void Invalidate() => dirty = true;

    public void Tick()
    {
        if (hookFailure is { } failure)
        {
            StopAfterIntegrationFailure(failure);
            return;
        }

        if (!Available || !Enabled || books.Count == 0) return;

        try
        {
            if (!dirty) dirty = CardOverlay.AnyReady(waiting);
            if (dirty) Refresh();
        }
        catch (Exception ex)
        {
            StopAfterIntegrationFailure(ex);
        }
    }

    private void StopAfterIntegrationFailure(Exception failure)
    {
        log.LogError($"Book stats stopped after an integration failure: {failure}");
        Unload();
    }

    private void Patch(
        Type type,
        string target,
        string callback,
        bool prefix = false)
    {
        var method = AccessTools.DeclaredMethod(type, target) ?? throw new MissingMethodException(type.FullName, target);
        var patch = new HarmonyMethod(typeof(BookStatsFeature), callback);
        if (prefix) harmony!.Patch(method, prefix: patch);
        else harmony!.Patch(method, postfix: patch);
    }

    private static void Track(CardController __instance)
    {
        if (instance is not { Available: true } feature) return;

        try
        {
            feature.TrackCard(__instance);
        }
        catch (Exception ex)
        {
            feature.hookFailure = ex;
        }
    }

    private void TrackCard(CardController controller)
    {
        var pointer = controller.Pointer;
        var card = controller.card;
        if (card != null && NativeCard.GetTag(card, BookTag) > 0)
        {
            books[pointer] = new TrackedBook(controller, card.Pointer, books.GetValueOrDefault(pointer)?.Overlay);
            dirty = true;
            return;
        }

        // Card views can be rebound to another card.
        if (!books.Remove(pointer, out var previous)) return;

        previous.Overlay?.Destroy();
    }

    private static void Forget(CardController __instance)
    {
        // The overlay is a child of the card view and is destroyed with it.
        instance?.books.Remove(__instance.Pointer);
    }

    private static void OnGameChanged()
    {
        if (instance is { Available: true, books.Count: > 0 } feature) feature.dirty = true;
    }

    private static void OnCardChanged(Card __instance)
    {
        if (instance is not { Available: true, Enabled: true, dirty: false } feature) return;

        var card = __instance.Pointer;
        foreach (var book in feature.books.Values)
        {
            if (book.CardPointer != card) continue;

            feature.dirty = true;
            return;
        }
    }

    private void Refresh()
    {
        // The event definitions and the tag prefab load with the game; keep checking until then.
        readings ??= IndexReadingEvents();
        var valueFont = FindValueFont(GameController.Inst);
        if (readings == null || valueFont == null) return;

        dirty = false;
        compactHands.Clear();
        removed.Clear();
        waiting.Clear();

        var position = placement();
        var size = scale();
        var headingFont = FindHeadingFont();
        var withRequirements = headingFont != null;

        foreach (var (pointer, book) in books)
        {
            var controller = book.Controller;
            if (controller == null || controller.card is not { } card)
            {
                book.Overlay?.Destroy();
                removed.Add(pointer);
                continue;
            }

            // Books in hidden views, such as a closed bag, wait until they are shown.
            var parent = CardOverlay.FindParent(controller, position);
            if (!CardOverlay.IsReady(parent))
            {
                book.Overlay?.SetVisible(false);
                waiting.Add(parent);
                continue;
            }

            var reading = readings.GetValueOrDefault(card.id);
            var gains = ReadStats(card, reading, valueFont, withRequirements);
            if (stats.Count == 0)
            {
                book.Overlay?.Destroy();
                book.Overlay = null;
                continue;
            }

            // The overlay goes with the card visual when the game replaces it.
            if (book.Overlay is { IsAlive: false }) book.Overlay = null;

            book.Overlay ??= new CardOverlay(parent, OverlayName);
            var name = CardOverlay.FindCardName(controller);
            var compact = IsCompact(controller);
            book.Overlay.Refresh(stats, gains, position, size, compact, parent, name, headingFont);
        }

        foreach (var pointer in removed) books.Remove(pointer);
    }

    /// <summary>Fills <see cref="stats"/> with the gains, then the requirements if requested; returns the gain count.</summary>
    private int ReadStats(
        Card card,
        BookReading? reading,
        TMP_FontAsset font,
        bool withRequirements)
    {
        stats.Clear();

        // The card's tags describe its usual gains; the reading event's unconditional settlements give the actual ones when it has them.
        // The game multiplies tag values by the stack size, but one copy is read at a time.
        var eventGains = reading?.Gains;
        var copies = Math.Max(card.count, 1);
        var codes = GameAssets.AttributeCodes;

        for (var i = 0; i < codes.Length; i++)
        {
            var code = codes[i];
            var value = eventGains?[i] ?? NativeCard.GetTag(card, code) / copies;
            if (value != 0 && FindIcon(code) is { } icon) stats.Add(new OverlayStat(icon, font, value.ToString(CultureInfo.InvariantCulture)));
        }

        var gains = stats.Count;
        if (!withRequirements || reading?.Requirements is not { } needed) return gains;

        foreach (var requirement in needed)
        {
            // Requirements show as one set or not at all.
            if (FindIcon(requirement.Attribute) is not { } icon)
            {
                stats.RemoveRange(gains, stats.Count - gains);
                break;
            }

            stats.Add(new OverlayStat(icon, font, requirement.FormatValue()));
        }

        return gains;
    }

    private Sprite? FindIcon(string code)
    {
        var icon = GameAssets.FindIcon(Common.GetTagNode(code));
        if (icon == null && missingIcons.Add(code)) log.LogWarning($"Book stats cannot show the {code} attribute because its icon is unavailable.");

        return icon;
    }

    private TMP_FontAsset? FindValueFont(GameController? game)
    {
        var font = game == null ? null : GameAssets.FindValueFont(game);
        if (font == null && !valueFontMissing) log.LogWarning("Book stats is waiting for the game's attribute value font.");
        valueFontMissing = font == null;

        return font;
    }

    private TMP_FontAsset? FindHeadingFont()
    {
        // Match the event character labels, which use the map event title font; requirements stay hidden without their heading.
        var font = GameAssets.FindStyleFont(GameAssets.EventTitleStyle);
        if (font == null && !headingFontMissing) log.LogWarning("Book stats cannot show requirements because the event title font is unavailable.");
        headingFontMissing = font == null;

        return font;
    }

    private bool IsCompact(CardController controller)
    {
        var hand = controller.controller == null ? null : controller.controller.hand;
        if (hand == null || !controller.transform.IsChildOf(hand)) return false;
        if (compactHands.TryGetValue(hand.Pointer, out var compact)) return compact;

        compact = CardOverlay.IsCompactHand(hand, hand.GetComponentsInChildren<CardController>().Length);
        compactHands[hand.Pointer] = compact;

        return compact;
    }

    /// <summary>Indexes reading events by book, or returns null until the event definitions are loaded.</summary>
    private Dictionary<int, BookReading>? IndexReadingEvents()
    {
        var rites = GameApplication.datapool?.config?.rite;
        if (rites == null)
        {
            if (!eventsMissing) log.LogWarning("Book stats is waiting for the event definitions.");
            eventsMissing = true;
            return null;
        }

        var start = Stopwatch.GetTimestamp();

        foreach (var code in GameAssets.AttributeCodes)
        {
            var name = Common.GetTagNode(code)?.name;
            if (!string.IsNullOrEmpty(name)) attributeNames[name] = code;
        }

        var index = new Dictionary<int, BookReading>();
        var events = 0;

        foreach (var pair in rites)
        {
            var rite = pair.Value;
            var slots = rite?.cards_slot;
            if (slots == null || slots.Count != 2) continue;

            var readingSlots = new List<ReadingSlot>(2);

            foreach (var slot in slots)
            {
                var condition = ReadCondition(slot.Value?.condition);
                var optional = slot.Value?.is_empty ?? false;
                readingSlots.Add(new ReadingSlot(condition, optional, ReadReaderGains(rite!, slot.Key)));
            }

            BookRequirements.AddReadingEvent(readingSlots[0], readingSlots[1], index);
            events++;
        }

        var elapsed = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
        log.LogInfo($"Book stats read {events} two-slot events in {elapsed:F1} ms.");

        return index;
    }

    /// <summary>
    /// Returns the attribute changes the unconditional settlements give the card in a slot, or null without an unconditional main settlement
    /// or when a change cannot be read.
    /// </summary>
    /// <remarks>
    /// The game applies the first main settlement whose condition holds, so an unconditional one applies to every reader the earlier ones do not
    /// match; unconditional prior and extra settlements apply in addition.
    /// </remarks>
    private int[]? ReadReaderGains(RiteNode rite, string slotKey)
    {
        const string SlotPrefix = "s";
        if (!slotKey.StartsWith(SlotPrefix, StringComparison.Ordinal)) return null;

        var slotNumber = slotKey.AsSpan(SlotPrefix.Length);
        if (!int.TryParse(slotNumber, NumberStyles.None, CultureInfo.InvariantCulture, out var number)) return null;

        // Operations address slots from zero, while slot keys count from s1.
        var slot = number - 1;
        var gains = new int[GameAssets.AttributeCodes.Length];
        var main = FindUnconditional(rite.settlement);
        if (main == null || !AddGains(main.result, slot, gains)) return null;

        foreach (var extra in new[] { rite.settlement_prior, rite.settlement_extre })
        {
            if (extra == null) continue;

            foreach (var settlement in extra)
            {
                if (settlement != null && IsUnconditional(settlement) && !AddGains(settlement.result, slot, gains)) return null;
            }
        }

        return gains;
    }

    private static RiteNode.Settlement? FindUnconditional(Il2CppReferenceArray<RiteNode.Settlement>? settlements)
    {
        if (settlements == null) return null;

        foreach (var settlement in settlements)
        {
            // IL2CPP arrays from the game's definitions can hold null entries despite the interop annotations.
            // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
            if (settlement != null && IsUnconditional(settlement)) return settlement;
        }

        return null;
    }

    private static bool IsUnconditional(RiteNode.Settlement settlement)
    {
        var condition = settlement.condition;

        return condition == null || condition.TryCast<ConditionContainer>() is { conditions.Count: 0 };
    }

    /// <summary>Adds the attribute changes for the card in <paramref name="slot"/>; returns false for a change it cannot read.</summary>
    /// <remarks><paramref name="certain"/> says whether all the operations run, rather than ones the player, chance or the outcome picks.</remarks>
    private bool AddGains(
        Operations? result,
        int slot,
        int[] gains,
        bool certain = true)
    {
        var operations = result?.operations;
        if (operations == null) return true;

        foreach (var operation in operations)
        {
            // Of the nested groups, only AllOperations and its subclasses run all their operations.
            if (operation?.TryCast<Operations>() is { } group)
            {
                var groupCertain = certain && group.TryCast<AllOperations>() != null;
                if (!AddGains(group, slot, gains, groupCertain)) return false;

                continue;
            }

            // Attribute changes across the player's cards can include the reader.
            if (operation?.TryCast<TotalModifyTag>() is { } total && FindAttributeCode(total.tagConfig?.code, total.tagCode) is not null)
                return false;

            var modify = operation?.TryCast<ModifyTag>();
            if (modify == null) continue;

            var attribute = Array.IndexOf(GameAssets.AttributeCodes, FindAttributeCode(modify.tagConfig?.code, modify.tagCode));
            if (attribute < 0) continue;

            // Only a change addressed to one slot alone shows whether the reader gets it; other selectors can include or exclude the reader.
            var filter = modify.operationFilter;
            if (filter == null || filter.filterType != OperationFilter.FilterType.Index) return false;
            if (filter.slot_index != slot) continue;
            if (!certain) return false;

            switch (modify.op)
            {
                case '+':
                    gains[attribute] += modify.Value;
                    break;
                case '-':
                    gains[attribute] -= modify.Value;
                    break;
                default:
                    return false;
            }
        }

        return true;
    }

    private string? FindAttributeCode(string? code, string? key)
    {
        var codes = GameAssets.AttributeCodes;
        if (code is not null && Array.IndexOf(codes, code) >= 0) return code;

        key ??= "";

        return Array.IndexOf(codes, key) >= 0 ? key : attributeNames.GetValueOrDefault(key);
    }

    private BookCondition ReadCondition(ICondition? condition)
    {
        if (condition == null) return new BookCondition.Other();

        if (condition.TryCast<IsCardId>() is { } id)
        {
            if (id.invert) return new BookCondition.Other();
            if (id.Values == null) return new BookCondition.CardIds(new[] { id.Value });

            var ids = new List<int>();
            foreach (var value in id.Values) ids.Add(value);

            return new BookCondition.CardIds(ids.ToArray());
        }

        if (condition.TryCast<HasTag>() is { } tag) return ReadTag(tag);

        // Formulas can combine attributes in ways a threshold list cannot show.
        if (condition.TryCast<FuncCompare>() != null) return new BookCondition.Unsupported();

        // A tag total over slots restricts the cards placed there, but an attribute total can include the reader's own value.
        if (condition.TryCast<SlotHasTag>() is { } slotTag)
        {
            // The game's tag lookup throws on a null code.
            var code = slotTag.tag;
            var otherTag = !string.IsNullOrEmpty(code) && Common.GetTagNode(code) != null && FindAttributeCode(code, null) is null;

            return otherTag ? new BookCondition.Other() : new BookCondition.Unsupported();
        }

        // Shipped reading events negate traits, such as being an animal, but never attribute values.
        if (condition.TryCast<NotCondition>() != null || condition.TryCast<NotAnyCondition>() != null) return new BookCondition.Other();

        if (condition.TryCast<ConditionContainer>() is { } group)
        {
            var children = new List<BookCondition>();
            foreach (var child in group.conditions) children.Add(ReadCondition(child));

            return new BookCondition.Group(condition.TryCast<AnyCondition>() != null, children.ToArray());
        }

        return new BookCondition.Other();
    }

    private BookCondition ReadTag(HasTag tag)
    {
        var code = FindAttributeCode(tag.TagNode?.code, tag.tagCode);
        if (code is null) return new BookCondition.Other();

        var comparison = tag.compare;
        if (comparison == null || comparison.Invert) return new BookCondition.Unsupported();

        // Attributes are whole numbers, so "> n" means ">= n + 1" and "<= n" means "< n + 1"; one form per threshold lets reading events agree.
        var op = comparison.Op & ConditionModifier.MASK;
        (Comparison Kind, int Value)? threshold = op switch
        {
            ConditionModifier.GREATER | ConditionModifier.EQUAL => (Comparison.AtLeast, tag.Value),
            ConditionModifier.GREATER => (Comparison.AtLeast, tag.Value + 1),
            ConditionModifier.LESS | ConditionModifier.EQUAL => (Comparison.LessThan, tag.Value + 1),
            ConditionModifier.LESS => (Comparison.LessThan, tag.Value),
            ConditionModifier.EQUAL => (Comparison.Exactly, tag.Value),
            _ => null,
        };
        if (threshold is not { } found) return new BookCondition.Unsupported();

        return new BookCondition.Attribute(new AttributeRequirement(code, found.Kind, found.Value));
    }

    private void ClearOverlays()
    {
        foreach (var book in books.Values)
        {
            book.Overlay?.Destroy();
            book.Overlay = null;
        }
    }

    private sealed class TrackedBook
    {
        public TrackedBook(CardController controller, nint cardPointer, CardOverlay? overlay)
        {
            Controller = controller;
            CardPointer = cardPointer;
            Overlay = overlay;
        }

        public CardController Controller { get; }
        public nint CardPointer { get; }
        public CardOverlay? Overlay { get; set; }
    }
}
