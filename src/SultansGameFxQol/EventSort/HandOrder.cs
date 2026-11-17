namespace SultansGameFxQol.EventSort;

internal readonly record struct HandOrder(bool MatchesSlot, bool Character, bool Eligible, long Score, int Baseline)
{
    public static int Compare(HandOrder left, HandOrder right)
    {
        var result = right.MatchesSlot.CompareTo(left.MatchesSlot);
        if (result != 0) return result;

        if (left.MatchesSlot)
        {
            result = right.Character.CompareTo(left.Character);
            if (result != 0) return result;

            if (left.Character)
            {
                result = right.Eligible.CompareTo(left.Eligible);
                if (result != 0) return result;

                result = right.Score.CompareTo(left.Score);
                if (result != 0) return result;
            }
        }

        return left.Baseline.CompareTo(right.Baseline);
    }
}
