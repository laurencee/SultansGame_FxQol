using SultansGameFxQol.EventCharacters;
using Xunit;

namespace SultansGameFxQol.Tests;

public sealed class CharacterRequirementsShould
{
    private const int Player = 10;
    private const int Wife = 20;
    private const int Visitor = 30;
    private const int Item = 40;
    private const int Encyclopedia = 5006718;
    private const int AnotherRite = 5006704;
    private const int LadyBecky = 2000461;
    private const int Silver = 3;
    private const int Gold = 4;

    private static readonly Dictionary<int, CardIdentity> Cards = new()
    {
        [Player] = new(Player, "char", IdentityTag.Player, "Custom protagonist"),
        [Wife] = new(Wife, "char", IdentityTag.Wife, "Custom Maggie"),
        [Visitor] = new(Visitor, "char", IdentityTag.None, "Visitor"),
        [Item] = new(Item, "item", IdentityTag.None, "Item"),
    };

    [Fact]
    public void PutYouFirstAndOmitTheAutomaticallyPlacedVisitor()
    {
        var slots = new[]
        {
            new CharacterSlot(Ids(Visitor), Optional: false, Automatic: true, Occupied: true),
            Manual(new SlotCondition.Role(IdentityTag.Wife), optional: true),
            Manual(new SlotCondition.Role(IdentityTag.Player), optional: true),
        };

        Assert.Equal(new[] { "Optional You", "Optional Custom Maggie" }, Describe(slots));
    }

    [Fact]
    public void HidePlacedCharactersAndRestoreThemWhenRemoved()
    {
        var required = Manual(Ids(Player));
        var otherSlot = Manual(Ids(Wife), optional: true);

        Assert.Equal(new[] { "Optional Custom Maggie" }, Describe(new[] { required with { Occupied = true }, otherSlot }));
        Assert.Equal(new[] { "Optional Custom Maggie" }, Describe(new[] { required, otherSlot }, Player));
        Assert.Equal(new[] { "Requires You", "Optional Custom Maggie" }, Describe(new[] { required, otherSlot }));
    }

    [Fact]
    public void ListOneEntryForDifferentCardsRepresentingTheProtagonist()
    {
        const int alternatePlayer = 11;
        var cards = new Dictionary<int, CardIdentity>(Cards)
        {
            [alternatePlayer] = new(alternatePlayer, "char", IdentityTag.Player, "Alternate protagonist"),
        };
        var slots = new[]
        {
            Manual(new SlotCondition.Role(IdentityTag.Wife), optional: true),
            Manual(new SlotCondition.Role(IdentityTag.Player), optional: true),
        };

        var placed = new HashSet<int>();
        Assert.Equal(new[] { "Optional You", "Optional Custom Maggie" }, CharacterRequirements.Describe(AnotherRite, slots, cards, placed));

        placed.Add(alternatePlayer);
        Assert.Equal(new[] { "Optional Custom Maggie" }, CharacterRequirements.Describe(AnotherRite, slots, cards, placed));
    }

    [Fact]
    public void PreserveNamedAlternativesAndMarkItemAlternativesOptional()
    {
        var eitherCharacter = Any(Ids(Wife), Ids(Player));
        var characterOrItem = Any(Ids(Visitor), Ids(Item));

        Assert.Equal(new[] { "Requires You or Custom Maggie", "Optional Visitor" }, Describe(new[] { Manual(eitherCharacter), Manual(characterOrItem) }));
    }

    [Fact]
    public void RespectConjunctionsAndNegationsAndDeduplicateTheResult()
    {
        var either = Ids(Player, Wife);
        var notWife = new SlotCondition.Negated(Ids(Wife));
        var onlyPlayer = new SlotCondition.Group(false, new[] { either, notWife });

        Assert.Equal(new[] { "Requires You" }, Describe(new[] { Manual(onlyPlayer), Manual(Ids(Player), optional: true), Manual(onlyPlayer) }));
    }

    [Fact]
    public void SkipSlotsThatAcceptUnnamedCharactersOrOnlyItems()
    {
        var genericCharacter = new SlotCondition.Types(new[] { "char" });
        var genericOrNamed = Any(Ids(Player), genericCharacter);
        var allButPlayer = new SlotCondition.Negated(Ids(Player));

        Assert.Empty(Describe(new[] { Manual(genericOrNamed), Manual(allButPlayer), Manual(Ids(Item)) }));
    }

    [Theory]
    [InlineData(Encyclopedia, null, false)]
    [InlineData(Encyclopedia, Silver, false)]
    [InlineData(Encyclopedia, Gold, true)]
    [InlineData(AnotherRite, Silver, true)]
    public void ListLadyBeckyInEncyclopediaOnlyAtGoldTier(int riteId, int? liveRarity, bool listed)
    {
        var becky = new CardIdentity(LadyBecky, "char", IdentityTag.None, "Lady Becky") { LiveRarity = liveRarity };
        var cards = new Dictionary<int, CardIdentity> { [LadyBecky] = becky };
        var items = new SlotCondition.Types(new[] { "item", "sudan" });
        var slots = new[] { Manual(Any(items, Ids(LadyBecky))) };
        var placed = new HashSet<int>();

        var labels = CharacterRequirements.Describe(riteId, slots, cards, placed);

        Assert.Equal(listed ? new[] { "Optional Lady Becky" } : Array.Empty<string>(), labels);
    }

    [Theory]
    [InlineData(5002003, true)]
    [InlineData(5002004, true)]
    [InlineData(5002005, true)]
    [InlineData(5002035, true)]
    [InlineData(5006029, false)]
    public void DistinguishRoutineActivitiesFromStoryEvents(int id, bool excluded)
    {
        Assert.Equal(excluded, CharacterRequirements.IsRoutine(id));
    }

    private static SlotCondition Ids(params int[] ids) => new SlotCondition.Ids(ids);
    private static SlotCondition Any(params SlotCondition[] conditions) => new SlotCondition.Group(true, conditions);

    private static CharacterSlot Manual(SlotCondition condition, bool optional = false) => new(condition, optional, Automatic: false, Occupied: false);

    private static string[] Describe(CharacterSlot[] slots, params int[] placed)
    {
        var placedIds = placed.ToHashSet();

        return CharacterRequirements.Describe(AnotherRite, slots, Cards, placedIds);
    }
}
