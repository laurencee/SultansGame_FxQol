namespace SultansGameFxQol.EventSort;

internal readonly record struct HandOrder(
    bool MatchesSlot,
    bool Scored,
    bool Equipment,
    bool Eligible,
    long Score,
    int Rerolls,
    int Baseline)
{
    public static int Compare(HandOrder left, HandOrder right)
    {
        var result = right.MatchesSlot.CompareTo(left.MatchesSlot);
        if (result != 0) return result;

        if (left.MatchesSlot)
        {
            result = right.Scored.CompareTo(left.Scored);
            if (result != 0) return result;
            if (!left.Scored) return left.Baseline.CompareTo(right.Baseline);

            result = left.Equipment.CompareTo(right.Equipment);
            if (result != 0) return result;

            result = right.Eligible.CompareTo(left.Eligible);
            if (result != 0) return result;
        }
        else
        {
            result = right.Equipment.CompareTo(left.Equipment);
            if (result != 0) return result;
            if (!left.Equipment) return left.Baseline.CompareTo(right.Baseline);
        }

        result = right.Score.CompareTo(left.Score);
        if (result != 0) return result;

        result = right.Rerolls.CompareTo(left.Rerolls);
        if (result != 0) return result;

        return left.Baseline.CompareTo(right.Baseline);
    }
}

internal readonly record struct RollContribution(long AttributeTotal, int Rerolls, bool HasAttributes)
{
    public static RollContribution Normalize(Span<int> attributes, int rerolls, int copies)
    {
        long total = 0;
        var hasAttributes = false;
        for (var i = 0; i < attributes.Length; i++)
        {
            var value = attributes[i] / copies;
            attributes[i] = value;
            total += value;
            hasAttributes |= value != 0;
        }

        return new RollContribution(total, rerolls / copies, hasAttributes);
    }
}
