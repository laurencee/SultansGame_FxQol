using System.Text.Json;
using SultansGameFxQol.SlotRewards;
using Xunit;

namespace SultansGameFxQol.Tests;

public sealed class SlotRewardRulesShould
{
    [Fact]
    public void PreviewOrdinaryTrainingUntilLittleMoonTakesTheSpecialPath()
    {
        using var json = Parse("""
            {
              "id": 5000812,
              // The shipped condition has repeated clauses and a separate non-training settlement.
              "settlement_prior": [
                { "condition": { "!s13": 1 } },
                { "condition": { "s13": 1, "any": { "s7.is": 2000989, "s8.is": 2000989 } } }
              ],
              "settlement_extre": [
                { "condition": { "s1": 1, "s7": 1, "s13": 1 }, "result": { "s7+生存": 1, "s7+烂泥训练": 1 } }
              ],
              "cards_slot": { "s7": { "condition": { "any": { "all": { "type": "char", "!烂泥训练": 1 }, "all": { "is": 2000989 } } } } },
            }
            """);
        var rules = Rules(json);
        var slots = new Dictionary<int, RewardCard?> { [1] = null, [7] = null, [8] = null, [13] = null };

        Assert.Equal(new SlotReward("survival", 1), Assert.Single(rules.Read(7, slots)));

        slots[7] = Character(tag: "trained", value: 1);
        Assert.Empty(rules.Read(7, slots));

        slots[7] = Character();
        slots[8] = Item(2000989);
        Assert.Empty(rules.Read(7, slots));

        slots[8] = null;
        Assert.Equal(new SlotReward("survival", 1), Assert.Single(rules.Read(7, slots)));
    }

    [Fact]
    public void RefineTavernCombatWhenGoldIsPlacedAndClearForOtherPayment()
    {
        using var json = Parse("""
            {
              "id": 5008123,
              "cards_slot": { "s1": { "condition": { "type": "char", "is": 2000948 } }, "s2": {} },
              "settlement": [
                { "condition": { "s2.金币<=": 5, "s2.金币>=": 1 }, "result": { "s1+战斗": 1 } },
                { "condition": { "s2.金币>": 5 }, "result": { "s1+战斗": 2 } },
                { "condition": { "s2.is": 2000725 }, "result": { "s2+战斗": 1, "card": 2000724 } }
              ]
            }
            """);
        var rules = Rules(json);
        var slots = new Dictionary<int, RewardCard?> { [1] = Character(2000948), [2] = null };

        Assert.Equal(new SlotReward("battle", null), Assert.Single(rules.Read(1, slots)));
        slots[2] = Item(1, "coin", 5);
        Assert.Equal(new SlotReward("battle", 1), Assert.Single(rules.Read(1, slots)));
        slots[2] = Item(1, "coin", 6);
        Assert.Equal(new SlotReward("battle", 2), Assert.Single(rules.Read(1, slots)));
        slots[2] = Item(2000725);
        Assert.Empty(rules.Read(1, slots));
        Assert.Empty(rules.Read(2, slots));
    }

    [Fact]
    public void PreviewOptionalMealParticipantsOnTheirOwnSlots()
    {
        using var json = Parse("""
            {
              "id": 5008090,
              "cards_slot": {
                "s2": { "condition": { "type": "char", "主角": 1 } },
                "s3": { "condition": { "type": "char", "妻子": 1 } },
                "s4": { "condition": { "type": "char", "!主角": 1 } }
              },
              "settlement": [
                { "condition": { "s2": 1, "s3": 1 }, "result": { "s2+体魄": 1, "s3+体魄": 1, "s4+体魄": 1 } },
                { "condition": { "s2": 1, "!s3": 1 }, "result": { "s2+体魄": 1, "s4+体魄": 1 } },
                { "condition": { "!s2": 1, "s3": 1 }, "result": { "s3+体魄": 1, "s4+体魄": 1 } },
                { "condition": { "!s2": 1, "!s3": 1 }, "result": { "s4+体魄": 1 } }
              ]
            }
            """);
        var rules = Rules(json);
        var slots = new Dictionary<int, RewardCard?> { [2] = null, [3] = null, [4] = null };
        var reward = new SlotReward("physique", 1);

        Assert.All([2, 3, 4], slot => Assert.Equal(reward, Assert.Single(rules.Read(slot, slots))));

        slots[2] = Character(tag: "protagonist", value: 1);
        slots[3] = Character();
        Assert.Empty(rules.Read(3, slots));
        Assert.Equal(reward, Assert.Single(rules.Read(2, slots)));
        Assert.Equal(reward, Assert.Single(rules.Read(4, slots)));

        slots[3] = Character(tag: "wife", value: 1);
        Assert.Equal(reward, Assert.Single(rules.Read(3, slots)));
    }

    [Fact]
    public void KeepSilverSaddlesOtherBonusesOutOfThePreview()
    {
        using var json = Parse("""
            {
              "id": 5000826,
              "cards_slot": { "s1": { "condition": { "type": "item" } }, "s2": { "condition": { "type": "char" } } },
              "settlement": [{ "result": { "s2+equip_slot": "animal_handling", "s2+生存": 2, "s2+体魄": 2 } }]
            }
            """);
        var slots = new Dictionary<int, RewardCard?> { [1] = Item(2000983), [2] = null };

        Assert.Empty(Rules(json).Read(1, slots));
        Assert.Equal(new SlotReward("animal_handling", 1, IsEquipmentSlot: true), Assert.Single(Rules(json).Read(2, slots)));
    }

    [Theory]
    [InlineData(5006159, "accessory", "{}")]
    [InlineData(5008261, "cloth", """{ "!s2.is": 2000460 }""")]
    public void PreviewTheAdvertisedEquipmentSlotForItsRecipient(int eventId, string equipmentSlot, string condition)
    {
        using var json = Parse($$"""
            {
              "id": {{eventId}},
              "cards_slot": { "s1": {}, "s2": { "condition": { "type": "char" } } },
              "settlement": [{ "condition": {{condition}}, "result": { "s2+equip_slot": "{{equipmentSlot}}" } }]
            }
            """);
        var rules = Rules(json);
        var slots = new Dictionary<int, RewardCard?> { [1] = null, [2] = null };
        var gain = new SlotReward(equipmentSlot, 1, IsEquipmentSlot: true);

        Assert.Empty(rules.Read(1, slots));
        Assert.Equal(gain, Assert.Single(rules.Read(2, slots)));
        slots[2] = Character();
        Assert.Equal(gain, Assert.Single(rules.Read(2, slots)));
        slots[2] = Character(2000460);
        if (eventId == 5008261) Assert.Empty(rules.Read(2, slots));
        else Assert.Equal(gain, Assert.Single(rules.Read(2, slots)));
    }

    [Fact]
    public void PreviewAdvertisedRodBonusesOnlyForTheCharacterReceivingIt()
    {
        using var json = Parse("""
            {
              "id": 5006020,
              "cards_slot": { "s1": { "condition": { "type": "char" } }, "s2": { "condition": { "is": 2000556 } }, "s3": {} },
              "settlement": [{ "condition": { "s1.主角": 1 }, "result": { "s1+s2": 1, "s3+激情": 1 } }]
            }
            """);
        var rules = Rules(json);
        var slots = new Dictionary<int, RewardCard?> { [1] = null, [2] = null, [3] = null };
        var expected = new[] { new SlotReward("physique", 2), new SlotReward("charm", 2) };

        Assert.Equal(expected, rules.Read(1, slots));
        slots[1] = Character();
        Assert.Empty(rules.Read(1, slots));
        slots[1] = Character(tag: "protagonist", value: 1);
        Assert.Equal(expected, rules.Read(1, slots));
        slots[2] = Item(2000556, "physique", 3);
        Assert.Equal(new SlotReward("physique", 3), Assert.Single(rules.Read(1, slots)));
        Assert.Empty(rules.Read(2, slots));
        Assert.Empty(rules.Read(3, slots));
    }

    [Fact]
    public void RefineAnAdvertisedJewelryGainFromOnlyTheEligibleSelectedItem()
    {
        using var json = Parse("""
            {
              "id": 5008242, "cards_slot": { "s1": {}, "s3": { "condition": { "type": "item", "魅力>=": 4 } } },
              "settlement_extre": [{ "condition": { "s3": 1 }, "result": { "s1+s3": 1, "s1+支持": 1 } }]
            }
            """);
        var rules = Rules(json);
        var slots = new Dictionary<int, RewardCard?> { [1] = Character(), [3] = null };

        Assert.Equal(new SlotReward("charm", null), Assert.Single(rules.Read(1, slots)));
        slots[3] = Item(1, "charm", 6);
        Assert.Equal(new SlotReward("charm", 6), Assert.Single(rules.Read(1, slots)));
        slots[3] = Item(2, "charm", 3);
        Assert.Empty(rules.Read(1, slots));
    }

    [Fact]
    public void SuppressOrdinaryMountTrainingWhenTheSelectedCharacterHasASpecialOutcome()
    {
        using var json = Parse("""
            {
              "id": 5000201,
              "cards_slot": { "s1": {}, "s2": { "condition": { "type": "char" } } },
              "settlement": [
                { "condition": { "s2.is": 2000461 }, "result": { "s2+生存": 1 } },
                { "condition": { "s2": 1, "!s2.equip_slot:驯兽": 1 }, "result": { "s2+equip_slot": "animal_handling" } }
              ]
            }
            """);
        var rules = Rules(json);
        var slots = new Dictionary<int, RewardCard?> { [1] = Item(2001149), [2] = null };

        Assert.Equal(new SlotReward("animal_handling", 1, IsEquipmentSlot: true), Assert.Single(rules.Read(2, slots)));
        slots[2] = Character(2000461);
        Assert.Empty(rules.Read(2, slots));
        slots[2] = Character() with { HasEquipmentSlot = tag => tag == "animal_handling" };
        Assert.Empty(rules.Read(2, slots));
    }

    [Theory]
    [InlineData("""{ "is": 2000204, "正在阅读": 1 }""")]
    [InlineData("""{ "is": 2000204, "type": "item" }""")]
    [InlineData("""{ "is": 2000204 }""")]
    public void PreviewAdvertisedBookGainsForAnEligibleReader(string bookCondition)
    {
        using var json = Parse($$"""
            {
              "id": 5000013,
              "cards_slot": {
                "s1": { "open_adsorb": 1, "condition": {{bookCondition}} },
                "s2": { "condition": { "type": "char", "any": { "智慧>=": 2, "is": 2000123 } } }
              },
              "settlement": [
                { "condition": { "is": 2000123 }, "result": { "s2+战斗": 1, "s2+战斗": 1, "s2+生存": 1 } },
                { "condition": { "f:2-s2.智慧<=": 0 }, "result": { "s2+战斗": 2, "s2+生存": 1 } }
              ]
            }
            """);
        var rules = Rules(json);
        var slots = new Dictionary<int, RewardCard?> { [1] = Item(2000204), [2] = null };
        var reward = new SlotReward("battle", 2);

        Assert.Equal(reward, Assert.Single(rules.Read(2, slots)));
        slots[2] = Character();
        Assert.Empty(rules.Read(2, slots));
        slots[2] = Character(tag: "wisdom", value: 2);
        Assert.Equal(reward, Assert.Single(rules.Read(2, slots)));
        slots[2] = Character(2000123);
        Assert.Equal(reward, Assert.Single(rules.Read(2, slots)));
    }

    [Theory]
    [InlineData(5006692, "{}")]
    [InlineData(5008096, """{ "r1:体魄>=": [2, 5] }""")]
    public void OmitHiddenStoryAndRollOnlyGains(int eventId, string condition)
    {
        using var json = Parse($$"""
            {
              "id": {{eventId}},
              "cards_slot": { "s1": { "condition": { "type": "char" } } },
              "settlement_extre": [{ "condition": {{condition}}, "result": { "s1+体魄": 1 } }]
            }
            """);
        var slots = new Dictionary<int, RewardCard?> { [1] = Character() };
        Assert.Empty(Rules(json).Read(1, slots));
    }

    [Fact]
    public void KeepTheKnownFeastAmountWhenEitherGuestCombinationGivesTheSameGain()
    {
        using var json = Parse("""
            {
              "id": 5008096,
              "cards_slot": { "s3": {}, "s4": {} },
              "settlement_extre": [
                { "condition": { "s3.is": 2000113, "!s4.is": 2000014 }, "result": { "s3+体魄": 1 } },
                { "condition": { "s3.is": 2000113, "s4.is": 2000014 }, "result": { "s3+体魄": 1 } }
              ]
            }
            """);
        var rules = Rules(json);
        var slots = new Dictionary<int, RewardCard?> { [3] = Character(2000113), [4] = null };
        var expected = new SlotReward("physique", 1);

        Assert.Equal(expected, Assert.Single(rules.Read(3, slots)));
        slots[4] = Character(2000014);
        Assert.Equal(expected, Assert.Single(rules.Read(3, slots)));
        slots[3] = Character();
        Assert.Empty(rules.Read(3, slots));
    }

    private static JsonDocument Parse(string json) => JsonDocument.Parse(json, SlotRewardRules.JsonOptions);

    private static SlotRewardRules Rules(JsonDocument json) => new(
        definition: json.RootElement,
        findTag: name => name switch
        {
            "驯兽" => "animal_handling",
            "主角" => "protagonist",
            "妻子" => "wife",
            "生存" => "survival",
            "智慧" => "wisdom",
            "体魄" => "physique",
            "魅力" => "charm",
            "战斗" => "battle",
            "金币" => "coin",
            "烂泥训练" => "trained",
            _ => null,
        },
        advertisedByBook: (id, tag) => id == 2000204 && tag == "battle",
        readItemTag: (id, tag) => id == 2000556 && tag is "charm" or "physique" ? 2 : 0,
        readCounter: _ => 0,
        readPlayerTag: _ => 0);

    private static RewardCard Character(int id = 1, string? tag = null, int value = 0) =>
        new(Id: id, Type: "char", Tier: 1, Tag: key => key == tag ? value : 0, HasEquipmentSlot: _ => false);

    private static RewardCard Item(int id, string? tag = null, int value = 0) =>
        new(Id: id, Type: "item", Tier: 1, Tag: key => key == tag ? value : 0, HasEquipmentSlot: _ => false);
}
