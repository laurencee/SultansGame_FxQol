using SultansGameFxQol.EventSort;
using Xunit;

namespace SultansGameFxQol.Tests;

public sealed class CharacterSlotAttributeShould
{
    [Fact]
    public void ShareOneAttributeAcrossCharacterSlotsAlongsideUnrestrictedSlots()
    {
        string? attribute = null;
        var first = new CharacterSlotAttribute { RequiresCharacter = true };
        var second = new CharacterSlotAttribute { RequiresCharacter = true };
        var payment = new CharacterSlotAttribute();

        Assert.True(first.TryRequire("conceal", unconditional: true));
        Assert.True(second.TryRequire("conceal", unconditional: true));
        Assert.True(first.TryContributeTo(ref attribute));
        Assert.True(payment.TryContributeTo(ref attribute));
        Assert.True(second.TryContributeTo(ref attribute));
        Assert.Equal("conceal", attribute);
    }

    [Fact]
    public void RejectAnAttributeThatIsOnlyRequiredByAnAlternative()
    {
        var slot = new CharacterSlotAttribute { RequiresCharacter = true };

        Assert.False(slot.TryRequire("magic", unconditional: false));
    }

    [Fact]
    public void RejectAStatRequirementOnASlotThatCanAcceptOtherCardTypes()
    {
        string? attribute = null;
        var equipment = new CharacterSlotAttribute();

        Assert.True(equipment.TryRequire("charm", unconditional: true));
        Assert.False(equipment.TryContributeTo(ref attribute));
    }

    [Fact]
    public void RejectDifferentAttributesWithinASlotOrAcrossRoles()
    {
        string? attribute = null;
        var foreman = new CharacterSlotAttribute { RequiresCharacter = true };
        var designer = new CharacterSlotAttribute { RequiresCharacter = true };

        Assert.True(foreman.TryRequire("physique", unconditional: true));
        Assert.False(foreman.TryRequire("social", unconditional: true));
        Assert.True(designer.TryRequire("wisdom", unconditional: true));
        Assert.True(foreman.TryContributeTo(ref attribute));
        Assert.False(designer.TryContributeTo(ref attribute));
    }
}
