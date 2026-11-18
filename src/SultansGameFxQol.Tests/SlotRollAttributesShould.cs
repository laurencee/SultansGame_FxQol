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
        roles.AddRoll(".|s1|conceal|.|s1|wisdom|+|.|s4|conceal|+|.|s4|wisdom|+|.|s6|conceal|+|.|s6|wisdom|+".Split('|'));
        roles.AddRoll(".|s5|social|.|s5|charm|+|.|s6|social|+|.|s6|charm|+".Split('|'));
        roles.AddRoll(".|s2|physique|.|s2|survival|+".Split('|'));

        Assert.Equal(new[] { "conceal", "wisdom" }, roles.Find(0)?.Order(StringComparer.Ordinal));
        Assert.Equal(new[] { "physique", "survival" }, roles.Find(1)?.Order(StringComparer.Ordinal));
        Assert.Equal(new[] { "battle", "physique" }, roles.Find(2)?.Order(StringComparer.Ordinal));
        Assert.Equal(new[] { "conceal", "wisdom" }, roles.Find(3)?.Order(StringComparer.Ordinal));
        Assert.Equal(new[] { "charm", "social" }, roles.Find(4)?.Order(StringComparer.Ordinal));
        Assert.Null(roles.Find(5));
        Assert.Null(roles.Find(6));
    }

    [Theory]
    [InlineData("battle")]
    [InlineData(".|s2|battle|.|s2|physique|*")]
    [InlineData(".|s2|battle|.|s2|battle|+")]
    [InlineData(".|s2|battle|+")]
    public void RetainEventWideRankingForUnsupportedExpressions(string expression)
    {
        var roles = new SlotRollAttributes();
        roles.AddRoll(".|s2|battle|.|s2|physique|+".Split('|'));
        roles.AddRoll(expression.Split('|'));

        Assert.Null(roles.Find(1));
    }

    [Fact]
    public void KeepIndependentSlotsWhenAnotherRollHasUnsupportedArithmetic()
    {
        var roles = new SlotRollAttributes();
        roles.AddRoll(".|s2|battle|.|s2|physique|+".Split('|'));
        roles.AddRoll(".|s4|wisdom|1|-|.|s5|survival|+".Split('|'));
        roles.AddRoll(".|s4|wisdom|.|s4|survival|+".Split('|'));

        Assert.Equal(new[] { "battle", "physique" }, roles.Find(1)?.Order(StringComparer.Ordinal));
        Assert.Null(roles.Find(3));
        Assert.Null(roles.Find(4));
    }
}
