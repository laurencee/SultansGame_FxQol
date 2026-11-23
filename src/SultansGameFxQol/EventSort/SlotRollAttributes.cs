namespace SultansGameFxQol.EventSort;

/// <summary>Finds the attributes through which a card in a slot raises the event's rolls.</summary>
/// <remarks>
/// A slot's attributes are the union of its own stats over the rolls that name it and the party-wide stats of every roll, since a
/// slotted card is part of the party total. A slot whose stats lower a roll, count with unequal weights or combine other than by sum
/// has no set, so the event-wide attributes apply; one unreadable roll applies them to every slot.
/// </remarks>
internal sealed class SlotRollAttributes
{
    private readonly Dictionary<int, HashSet<string>?> bySlot = new();
    private bool hasUnreadableRoll;

    public IReadOnlySet<string>? Find(int slot)
    {
        if (hasUnreadableRoll) return null;

        var hasParty = bySlot.TryGetValue(RollFormula.PartySlot, out var party);
        if (!bySlot.TryGetValue(slot, out var own)) return party;
        if (own == null || !hasParty) return own;
        if (party == null) return null;

        var attributes = new HashSet<string>(own, StringComparer.Ordinal);
        attributes.UnionWith(party);

        return attributes;
    }

    public void AddRoll(IReadOnlyList<string> tokens)
    {
        if (hasUnreadableRoll) return;

        if (!RollFormula.TryRead(tokens, out var roll))
        {
            hasUnreadableRoll = true;
            return;
        }

        if (roll.Coefficients is not { } coefficients) return;

        var slots = new Dictionary<int, Dictionary<string, double>>();
        var partyStats = new Dictionary<string, double>(StringComparer.Ordinal);

        foreach (var ((slot, tag), coefficient) in coefficients)
        {
            if (slot == RollFormula.PartySlot)
            {
                partyStats[tag] = coefficient;
                continue;
            }

            if (!slots.TryGetValue(slot, out var stats))
            {
                stats = new Dictionary<string, double>(StringComparer.Ordinal);
                slots.Add(slot, stats);
            }

            stats[tag] = coefficient;
        }

        // A card in a named slot is also part of the party total.
        foreach (var (slot, stats) in slots)
        {
            foreach (var (tag, coefficient) in partyStats) stats[tag] = stats.GetValueOrDefault(tag) + coefficient;

            Merge(slot, stats, roll.Nonlinear);
        }

        Merge(RollFormula.PartySlot, partyStats, roll.Nonlinear);
    }

    private void Merge(int slot, Dictionary<string, double> stats, bool nonlinear)
    {
        HashSet<string>? attributes = null;
        var weight = 0d;
        var rankable = !nonlinear;

        foreach (var (tag, coefficient) in stats)
        {
            if (coefficient == 0) continue;

            attributes ??= new HashSet<string>(StringComparer.Ordinal);
            attributes.Add(tag);
            if (weight == 0) weight = coefficient;

            // One shared positive weight orders the slot's candidates like a plain sum of these stats. Weights are integer sums
            // scaled by the same formula constants, so equal weights compare exactly.
            // ReSharper disable once CompareOfFloatsByEqualityOperator
            rankable &= coefficient > 0 && coefficient == weight;
        }

        if (attributes == null) return;

        if (!rankable) bySlot[slot] = null;
        else if (!bySlot.TryGetValue(slot, out var previous)) bySlot.Add(slot, attributes);
        else previous?.UnionWith(attributes);
    }
}
