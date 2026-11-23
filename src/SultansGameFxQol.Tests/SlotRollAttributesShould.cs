using SultansGameFxQol.EventSort;
using Xunit;

namespace SultansGameFxQol.Tests;

public sealed class SlotRollAttributesShould
{
    [Fact]
    public void ScopeEachRoleToItsContributionEvenWhenRolesShareARoll()
    {
        var roles = new SlotRollAttributes();
        roles.AddRoll(".|s2|survival|.|s2|physique|+|.|s6|survival|+|.|s6|physique|+".Split('|'));
        roles.AddRoll(".|s3|physique|.|s3|battle|+|.|s6|physique|+|.|s6|battle|+".Split('|'));
        roles.AddRoll(".|s1|conceal|.|s1|wisdom|+|.|s4|conceal|+|.|s4|wisdom|+".Split('|'));
        roles.AddRoll(".|s2|physique|.|s2|survival|+".Split('|'));

        Assert.Equal(new[] { "conceal", "wisdom" }, Sorted(roles.Find(0)));
        Assert.Equal(new[] { "physique", "survival" }, Sorted(roles.Find(1)));
        Assert.Equal(new[] { "battle", "physique" }, Sorted(roles.Find(2)));
        Assert.Equal(new[] { "conceal", "wisdom" }, Sorted(roles.Find(3)));
        Assert.Equal(new[] { "battle", "physique", "survival" }, Sorted(roles.Find(5)));
        Assert.Null(roles.Find(6));
    }

    [Fact]
    public void IgnoreOpposingTermsAndAddPartyStatsToEverySlot()
    {
        // Abridged from the Naked Tea Party: s8 is the enemy, e(...) the enemy total, and the bare tags the party total.
        var roles = new SlotRollAttributes();
        roles.AddRoll(".|s2|charm|.|s2|social|+|.|s7|charm|+|.|s7|social|+|e|social|wisdom|+|#|-".Split('|'));
        roles.AddRoll(".|s3|conceal|.|s3|wisdom|+|.|s7|conceal|+|.|s7|wisdom|+".Split('|'));
        roles.AddRoll(".|s2|conceal|.|s2|battle|+|.|s5|conceal|+|.|s5|battle|+|.|s8|conceal|-|.|s8|battle|-".Split('|'));
        roles.AddRoll("physique|battle|+|e|physique|battle|+|#|-".Split('|'));

        Assert.Equal(new[] { "battle", "physique" }, Sorted(roles.Find(0)));
        Assert.Equal(new[] { "battle", "charm", "conceal", "physique", "social" }, Sorted(roles.Find(1)));
        Assert.Equal(new[] { "battle", "conceal", "physique", "wisdom" }, Sorted(roles.Find(2)));
        Assert.Equal(new[] { "battle", "conceal", "physique" }, Sorted(roles.Find(4)));
        Assert.Equal(new[] { "battle", "charm", "conceal", "physique", "social", "wisdom" }, Sorted(roles.Find(6)));
        Assert.Null(roles.Find(7));
    }

    [Fact]
    public void CountPartyStatsOfARollThatAlsoNamesTheSlot()
    {
        var roles = new SlotRollAttributes();
        roles.AddRoll("magic|charm|+|.|s5|physique|+".Split('|'));

        Assert.Equal(new[] { "charm", "magic", "physique" }, Sorted(roles.Find(4)));
        Assert.Equal(new[] { "charm", "magic" }, Sorted(roles.Find(0)));
    }

    [Fact]
    public void TreatEquallyScaledStatsAsAPlainSum()
    {
        var roles = new SlotRollAttributes();
        roles.AddRoll(".|s2|battle|.|s10|conceal|@|2|/|+|.|s10|survival|@|2|/|+|@|3|.|s1|ether|*|-".Split('|'));
        roles.AddRoll(".|s3|wisdom|.|counter|7100005|+|@|5|-".Split('|'));

        Assert.Equal(new[] { "battle" }, Sorted(roles.Find(1)));
        Assert.Equal(new[] { "conceal", "survival" }, Sorted(roles.Find(9)));
        Assert.Equal(new[] { "wisdom" }, Sorted(roles.Find(2)));
        Assert.Null(roles.Find(0));
    }

    [Theory]
    [InlineData(".|s2|battle|.|s2|battle|+|.|s2|physique|+")]
    [InlineData(".|s2|battle|.|s2|charm|-")]
    [InlineData(".|s2|battle|.|s3|physique|*")]
    public void RetainEventWideRankingForSlotsWithUnequalOrNonlinearStats(string expression)
    {
        var roles = new SlotRollAttributes();
        roles.AddRoll(".|s2|battle|.|s2|physique|+".Split('|'));
        roles.AddRoll(".|s4|wisdom|.|s4|survival|+".Split('|'));
        roles.AddRoll(expression.Split('|'));

        Assert.Null(roles.Find(1));
        Assert.Equal(new[] { "survival", "wisdom" }, Sorted(roles.Find(3)));
    }

    [Theory]
    [InlineData("max|.|s2|battle|.|s3|battle|+|#")]
    [InlineData(".|s2|battle|+")]
    [InlineData(".|s2")]
    public void RetainEventWideRankingForUnreadableRolls(string expression)
    {
        var roles = new SlotRollAttributes();
        roles.AddRoll(".|s4|wisdom|.|s4|survival|+".Split('|'));
        roles.AddRoll(expression.Split('|'));

        Assert.Null(roles.Find(3));
    }

    private static string[]? Sorted(IReadOnlySet<string>? attributes) => attributes?.Order(StringComparer.Ordinal).ToArray();
}
