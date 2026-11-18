using System.Globalization;

namespace SultansGameFxQol.EventSort;

internal sealed class SlotRollAttributes
{
    private readonly Dictionary<int, HashSet<string>?> bySlot = new();
    private bool hasUnscopedRoll;

    public IReadOnlySet<string>? Find(int slot) => hasUnscopedRoll ? null : bySlot.GetValueOrDefault(slot);

    public void AddRoll(IReadOnlyList<string> tokens)
    {
        if (hasUnscopedRoll) return;

        var roll = new Dictionary<int, HashSet<string>>();
        if (!TryReadContributions(tokens, roll, out var canRank))
        {
            hasUnscopedRoll = true;
            return;
        }

        foreach (var (slot, attributes) in roll)
        {
            if (!canRank) bySlot[slot] = null;
            else if (!bySlot.TryGetValue(slot, out var previous)) bySlot.Add(slot, attributes);
            else if (previous != null && !previous.SetEquals(attributes)) bySlot[slot] = null;
        }
    }

    private static bool TryReadContributions(IReadOnlyList<string> tokens, Dictionary<int, HashSet<string>> roll, out bool canRank)
    {
        // FuncCompare stores each stat access as '.', slot, tag code, with postfix arithmetic operators.
        const int StatAccessLength = 3;
        canRank = true;
        var operandCount = 0;
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token is "+" or "-" or "*" or "/" or "%")
            {
                canRank &= token == "+" && operandCount >= 2;
                operandCount--;
                continue;
            }

            if (int.TryParse(token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _))
            {
                canRank = false;
                operandCount++;
                continue;
            }

            if (token != "." || tokens.Count - i < StatAccessLength) return false;

            var subject = tokens[++i].AsSpan();
            var tag = tokens[++i];
            if (subject.Length < 2 || subject[0] != 's' || string.IsNullOrEmpty(tag)) return false;
            if (!int.TryParse(subject[1..], NumberStyles.None, CultureInfo.InvariantCulture, out var slot) || slot < 1) return false;

            var index = slot - 1;
            if (!roll.TryGetValue(index, out var attributes))
            {
                attributes = new HashSet<string>(StringComparer.Ordinal);
                roll.Add(index, attributes);
            }

            canRank &= attributes.Add(tag);
            operandCount++;
        }

        canRank &= operandCount == 1;

        return roll.Count > 0;
    }
}
