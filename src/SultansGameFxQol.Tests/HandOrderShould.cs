using SultansGameFxQol.EventSort;
using Xunit;

namespace SultansGameFxQol.Tests;

public sealed class HandOrderShould
{
    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 4)]
    public void ScoreConsumablesByWhatOneCopyContributes(int copies, int stackValue)
    {
        var values = new[] { stackValue, 0, stackValue };

        var contribution = RollContribution.Normalize(values, stackValue, copies);

        Assert.Equal(new[] { 2, 0, 2 }, values);
        Assert.Equal(4, contribution.AttributeTotal);
        Assert.Equal(2, contribution.Rerolls);
    }

    [Fact]
    public void RankSupportItemsByDisplayedAttributeTotalBeforeRerolls()
    {
        var stronger = new HandOrder(MatchesSlot: true, Scored: true, Equipment: false, Eligible: true, Score: 2, Rerolls: 1, Baseline: 1);
        var weaker = stronger with { Score = 1, Rerolls = 3, Baseline = 0 };

        Assert.True(HandOrder.Compare(stronger, weaker) < 0);
    }

    [Fact]
    public void RankEqualAttributeTotalsByRerollsThenHandOrder()
    {
        var first = new HandOrder(MatchesSlot: true, Scored: true, Equipment: false, Eligible: true, Score: 0, Rerolls: 3, Baseline: 1);
        var second = first with { Baseline = 2 };
        var third = first with { Rerolls = 1, Baseline = 0 };

        Assert.True(HandOrder.Compare(first, second) < 0);
        Assert.True(HandOrder.Compare(second, third) < 0);
    }

    [Fact]
    public void RankEligibleSupportBeforeUnscoredCardsAndIneligibleCharacters()
    {
        var support = new HandOrder(MatchesSlot: true, Scored: true, Equipment: false, Eligible: true, Score: 1, Rerolls: 1, Baseline: 2);
        var character = support with { Eligible = false, Score = 10, Rerolls = 0, Baseline = 1 };
        var unscored = new HandOrder { MatchesSlot = true };

        Assert.True(HandOrder.Compare(support, unscored) < 0);
        Assert.True(HandOrder.Compare(support, character) < 0);
    }

    [Fact]
    public void RankEquipmentByAttributeTotalAfterCharactersAndBeforeUnscoredCards()
    {
        var character = new HandOrder(MatchesSlot: true, Scored: true, Equipment: false, Eligible: false, Score: 0, Rerolls: 0, Baseline: 3);
        var stronger = new HandOrder(MatchesSlot: true, Scored: true, Equipment: true, Eligible: true, Score: 5, Rerolls: 0, Baseline: 2);
        var weaker = stronger with { Score = 1, Baseline = 1 };
        var unscored = new HandOrder { MatchesSlot = true, Baseline = 0 };

        Assert.True(HandOrder.Compare(character, stronger) < 0);
        Assert.True(HandOrder.Compare(stronger, weaker) < 0);
        Assert.True(HandOrder.Compare(weaker, unscored) < 0);
    }

    [Fact]
    public void RankReturnedEquipmentByAttributeTotalWhenTheSlotRejectsEquipment()
    {
        var returned = new HandOrder(MatchesSlot: false, Scored: true, Equipment: true, Eligible: false, Score: 1, Rerolls: 0, Baseline: 4);
        var stronger = returned with { Score = 2, Baseline = 1 };
        var weaker = returned with { Score = 0, Baseline = 2 };
        var matching = new HandOrder { MatchesSlot = true, Baseline = 3 };
        var unrelated = new HandOrder { Baseline = 0 };

        Assert.True(HandOrder.Compare(matching, stronger) < 0);
        Assert.True(HandOrder.Compare(stronger, returned) < 0);
        Assert.True(HandOrder.Compare(returned, weaker) < 0);
        Assert.True(HandOrder.Compare(weaker, unrelated) < 0);
    }

    [Fact]
    public void PutSlotMatchesFirstAndKeepNonmatchingCardsInHandOrder()
    {
        var matching = new HandOrder { MatchesSlot = true, Baseline = 2 };
        var first = new HandOrder { Baseline = 0 };
        var second = new HandOrder(MatchesSlot: false, Scored: true, Equipment: false, Eligible: false, Score: 5, Rerolls: 3, Baseline: 1);

        Assert.True(HandOrder.Compare(matching, first) < 0);
        Assert.True(HandOrder.Compare(first, second) < 0);
    }
}
