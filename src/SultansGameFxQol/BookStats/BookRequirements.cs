using System.Globalization;

namespace SultansGameFxQol.BookStats;

internal enum Comparison
{
    AtLeast,
    LessThan,
    Exactly,
}

internal readonly record struct AttributeRequirement(string Attribute, Comparison Comparison, int Value)
{
    /// <summary>Formats the threshold, leaving the common "at least" comparison implicit like the game's attribute values.</summary>
    public string FormatValue()
    {
        var value = Value.ToString(CultureInfo.InvariantCulture);

        return Comparison switch
        {
            Comparison.LessThan => "<" + value,
            Comparison.Exactly => "=" + value,
            _ => value,
        };
    }
}

/// <summary>A reading event slot condition reduced to the parts that decide attribute requirements.</summary>
internal abstract record BookCondition
{
    /// <summary>A condition that restricts the card without an attribute threshold, e.g. its type or a trait.</summary>
    public sealed record Other : BookCondition;

    public sealed record Attribute(AttributeRequirement Requirement) : BookCondition;

    /// <summary>An attribute condition whose comparison cannot be shown as a threshold.</summary>
    public sealed record Unsupported : BookCondition;

    public sealed record CardIds(int[] Values) : BookCondition;

    public sealed record Group(bool Any, BookCondition[] Children) : BookCondition;
}

/// <summary>One slot of a two-slot event.</summary>
/// <param name="Optional">Whether the event can start with the slot empty.</param>
/// <param name="ReaderGains">
/// The attribute changes the event's unconditional settlements give this slot's card, one value per attribute, or null when they cannot be read.
/// </param>
internal readonly record struct ReadingSlot(BookCondition Condition, bool Optional, int[]? ReaderGains);

/// <summary>What a book's reading events give and ask of its reader; each part is null when the events give no single answer.</summary>
internal sealed record BookReading(int[]? Gains, AttributeRequirement[]? Requirements);

internal static class BookRequirements
{
    /// <summary>Indexes a two-slot event where one slot accepts only specific cards and the other names who uses them.</summary>
    public static void AddReadingEvent(ReadingSlot first, ReadingSlot second, Dictionary<int, BookReading> readings)
    {
        Add(first, second);
        Add(second, first);

        void Add(ReadingSlot item, ReadingSlot reader)
        {
            // A slot open to several specific cards is a hand-in rather than the reading of one book.
            var ids = FindPinnedIds(item.Condition);
            if (ids is not { Length: 1 }) return;

            // A reader slot the event can start without has no thresholds every reading must meet.
            var requirements = reader.Optional ? null : Read(reader.Condition);
            var reading = new BookReading(reader.ReaderGains, requirements);

            // A book read by several events shows only what they agree on.
            var id = ids[0];
            readings[id] = readings.TryGetValue(id, out var existing) ? Merge(existing, reading) : reading;
        }
    }

    /// <summary>Returns the attribute thresholds a reader must meet unless named as a bypass, or null when they are not one set.</summary>
    public static AttributeRequirement[]? Read(BookCondition reader)
    {
        var result = new List<AttributeRequirement>();

        // A threshold listed twice asks no more than once.
        return Collect(reader, result) ? result.Distinct().ToArray() : null;
    }

    private static BookReading Merge(BookReading left, BookReading right)
    {
        var gains = left.Gains is { } leftGains && right.Gains is { } rightGains && leftGains.AsSpan().SequenceEqual(rightGains) ? leftGains : null;
        var requirements = SameRequirements(left.Requirements, right.Requirements) ? left.Requirements : null;

        return new BookReading(gains, requirements);
    }

    private static bool Collect(BookCondition condition, List<AttributeRequirement> result)
    {
        switch (condition)
        {
            case BookCondition.Attribute attribute:
                result.Add(attribute.Requirement);
                return true;
            case BookCondition.Unsupported:
                return false;
            case BookCondition.Group { Any: false } all:
                foreach (var child in all.Children)
                {
                    if (!Collect(child, result)) return false;
                }

                return true;
            case BookCondition.Group any:
                return CollectAlternative(any.Children, result);
            default:
                return true;
        }
    }

    private static bool CollectAlternative(BookCondition[] children, List<AttributeRequirement> result)
    {
        AttributeRequirement[]? shared = null;

        foreach (var child in children)
        {
            var thresholds = Read(child);
            if (thresholds is null) return false;

            // Specific cards without a threshold, such as a reader who ignores the usual one, are exceptions.
            if (thresholds.Length == 0 && FindPinnedIds(child) is not null) continue;

            // Alternatives give one set only when each asks for the same thresholds.
            if (shared is not null && !SameRequirements(shared, thresholds)) return false;

            shared = thresholds;
        }

        if (shared is not null) result.AddRange(shared);

        return true;
    }

    /// <summary>Returns the cards that a card ID condition, alone or in an all-of group, allows, or null without such a condition.</summary>
    private static int[]? FindPinnedIds(BookCondition condition)
    {
        switch (condition)
        {
            case BookCondition.CardIds ids:
                return ids.Values;

            case BookCondition.Group { Any: false } all:
            {
                // Each restriction must hold, so only cards named by all of them fit.
                int[]? pinned = null;

                foreach (var child in all.Children)
                {
                    if (FindPinnedIds(child) is { } childIds) pinned = pinned is null ? childIds : pinned.Intersect(childIds).ToArray();
                }

                return pinned;
            }
            default:
                return null;
        }
    }

    /// <summary>Whether two requirement sets, each without duplicates, hold the same requirements.</summary>
    private static bool SameRequirements(AttributeRequirement[]? left, AttributeRequirement[]? right)
    {
        if (left is null || right is null) return false;

        return left.Length == right.Length && left.All(right.Contains);
    }
}
