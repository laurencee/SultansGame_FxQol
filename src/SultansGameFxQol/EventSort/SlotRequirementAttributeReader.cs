namespace SultansGameFxQol.EventSort;

internal static class SlotRequirementAttributeReader
{
    public static string? Find(RiteNode node)
    {
        if (node.tag_tips_up?.tips is { Length: > 0 } || node.cards_slot is not { } slots) return null;

        string? eventAttribute = null;
        foreach (var pair in slots)
        {
            var slot = pair.Value;
            if (slot == null || slot.is_enemy || slot.open_adsorb) continue;

            var requirement = new CharacterSlotAttribute();
            if (!TryReadCondition(slot.condition, unconditional: true, ref requirement)) return null;
            if (!requirement.TryContributeTo(ref eventAttribute)) return null;
        }

        return eventAttribute;
    }

    private static bool TryReadCondition(ICondition? condition, bool unconditional, ref CharacterSlotAttribute requirement)
    {
        if (condition == null) return true;

        if (condition.TryCast<HasTag>() is { } tag)
        {
            var code = tag.TagNode?.code ?? tag.tagCode;
            if (Array.IndexOf(GameAssets.AttributeCodes, code) < 0) return true;

            var comparison = tag.compare;
            if (comparison == null || comparison.Invert) return false;

            // A tag key without an operator uses the game's default greater-than-or-equal comparison.
            const int ImplicitMinimumOperator = 0;
            var op = comparison.Op & ConditionModifier.MASK;
            var isLowerBound = op == ImplicitMinimumOperator || op == ConditionModifier.GREATER
                || op == (ConditionModifier.GREATER | ConditionModifier.EQUAL);
            if (!isLowerBound && op != ConditionModifier.EQUAL) return false;

            return requirement.TryRequire(code, unconditional);
        }

        if (condition.TryCast<IsCardType>() is { } type)
        {
            if (unconditional && RequiresCharacter(type)) requirement.RequiresCharacter = true;

            return true;
        }

        // Formulas can combine multiple attributes or slots.
        if (condition.TryCast<FuncCompare>() != null) return false;
        if (condition.TryCast<ConditionContainer>() is not { } group) return true;

        var requiredChild = unconditional && condition.TryCast<AllCondition>() != null;
        foreach (var child in group.conditions)
            if (!TryReadCondition(child, requiredChild, ref requirement))
                return false;

        return true;
    }

    private static bool RequiresCharacter(IsCardType type)
    {
        if (type.invert) return false;
        if (type.Values is not { } values) return type.Value == "char";

        return values.Count == 1 && values.Contains("char");
    }
}
