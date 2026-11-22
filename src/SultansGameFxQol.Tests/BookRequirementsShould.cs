using SultansGameFxQol.BookStats;
using Xunit;

namespace SultansGameFxQol.Tests;

public sealed class BookRequirementsShould
{
    private const int Book = 2000207;
    private const int OtherBook = 2000208;
    private const int ExceptionalReader = 2000123;
    private const int OtherReader = 2000124;

    private static readonly BookCondition CharacterOnly = new BookCondition.Other();
    private static readonly BookCondition BookItem = All(new BookCondition.Other(), new BookCondition.CardIds(new[] { Book }));

    private static readonly Dictionary<string, BookCondition> UnlistableReaders = new()
    {
        ["alternative attributes"] = Any(AtLeast("wisdom", 4), AtLeast("survival", 4)),
        ["optional attribute"] = Any(AtLeast("wisdom", 4), CharacterOnly),
        ["unsupported comparison"] = All(CharacterOnly, new BookCondition.Unsupported()),
    };

    [Fact]
    public void ListTheThresholdAndIgnoreSpecificReadersThatBypassIt()
    {
        var reader = All(CharacterOnly, Any(AtLeast("wisdom", 3), new BookCondition.CardIds(new[] { ExceptionalReader })));

        var readings = Index(BookItem, reader);

        Assert.Equal(new[] { new AttributeRequirement("wisdom", Comparison.AtLeast, 3) }, readings[Book].Requirements);
    }

    [Fact]
    public void IgnoreSpecificReadersWithFurtherConditions()
    {
        var namedReader = All(new BookCondition.Other(), All(new BookCondition.CardIds(new[] { ExceptionalReader }), new BookCondition.Other()));
        var reader = All(CharacterOnly, Any(AtLeast("wisdom", 3), namedReader));

        var readings = Index(BookItem, reader);

        Assert.Equal(new[] { new AttributeRequirement("wisdom", Comparison.AtLeast, 3) }, readings[Book].Requirements);
    }

    [Fact]
    public void ListAThresholdThatEveryAlternativeShares()
    {
        var alternative = All(AtLeast("wisdom", 3), new BookCondition.Other());

        var readings = Index(BookItem, All(CharacterOnly, Any(alternative, alternative)));

        Assert.Equal(new[] { new AttributeRequirement("wisdom", Comparison.AtLeast, 3) }, readings[Book].Requirements);
    }

    [Fact]
    public void ListAThresholdThatEveryNamedReaderShares()
    {
        var namedReader = All(new BookCondition.CardIds(new[] { ExceptionalReader }), AtLeast("wisdom", 3));
        var otherNamedReader = All(new BookCondition.CardIds(new[] { OtherReader }), AtLeast("wisdom", 3));

        var readings = Index(BookItem, All(CharacterOnly, Any(namedReader, otherNamedReader)));

        Assert.Equal(new[] { new AttributeRequirement("wisdom", Comparison.AtLeast, 3) }, readings[Book].Requirements);
    }

    [Fact]
    public void IgnoreNamedReadersWithoutAThresholdAmongNamedReaders()
    {
        var bypassingReader = new BookCondition.CardIds(new[] { ExceptionalReader });
        var namedReader = All(new BookCondition.CardIds(new[] { OtherReader }), AtLeast("wisdom", 3));

        var readings = Index(BookItem, All(CharacterOnly, Any(bypassingReader, namedReader)));

        Assert.Equal(new[] { new AttributeRequirement("wisdom", Comparison.AtLeast, 3) }, readings[Book].Requirements);
    }

    [Fact]
    public void LeaveRequirementsUnknownWhenANamedReaderNeedsOtherThresholds()
    {
        var namedReader = All(new BookCondition.CardIds(new[] { ExceptionalReader }), AtLeast("wisdom", 3), AtLeast("magic", 2));
        var reader = All(CharacterOnly, Any(All(AtLeast("wisdom", 3), new BookCondition.Other()), namedReader));

        var readings = Index(BookItem, reader);

        Assert.Null(readings[Book].Requirements);
    }

    [Fact]
    public void TreatARepeatedThresholdAsOne()
    {
        var readings = Index(BookItem, All(CharacterOnly, AtLeast("wisdom", 3), AtLeast("wisdom", 3)));
        BookRequirements.AddReadingEvent(Slot(BookItem), Slot(All(CharacterOnly, AtLeast("wisdom", 3))), readings);

        Assert.Equal(new[] { new AttributeRequirement("wisdom", Comparison.AtLeast, 3) }, readings[Book].Requirements);
    }

    [Fact]
    public void ListEveryThresholdOfARequiredConjunction()
    {
        var reader = All(CharacterOnly, Any(All(AtLeast("wisdom", 5), AtLeast("magic", 3)), new BookCondition.CardIds(new[] { ExceptionalReader })));

        var readings = Index(reader, BookItem);

        Assert.Equal(new[] { "wisdom", "magic" }, readings[Book].Requirements!.Select(requirement => requirement.Attribute));
    }

    [Fact]
    public void ReportNoRequirementWhenAnyCharacterCanRead()
    {
        var readings = Index(BookItem, All(CharacterOnly, new BookCondition.Other()));

        Assert.Empty(readings[Book].Requirements!);
    }

    [Theory]
    [InlineData("alternative attributes")]
    [InlineData("optional attribute")]
    [InlineData("unsupported comparison")]
    public void LeaveRequirementsUnknownWhenTheyCannotBeListedAsOneSet(string reader)
    {
        var readings = Index(BookItem, UnlistableReaders[reader]);

        Assert.Null(readings[Book].Requirements);
    }

    [Fact]
    public void LeaveRequirementsUnknownWhenTheReaderSlotIsOptional()
    {
        var readings = new Dictionary<int, BookReading>();
        var reader = new ReadingSlot(All(CharacterOnly, AtLeast("wisdom", 3)), Optional: true, ReaderGains: null);

        BookRequirements.AddReadingEvent(Slot(BookItem), reader, readings);

        Assert.Null(readings[Book].Requirements);
    }

    [Fact]
    public void LeaveRequirementsUnknownWhenReadingEventsDisagree()
    {
        var readings = Index(BookItem, All(CharacterOnly, AtLeast("wisdom", 3)));
        BookRequirements.AddReadingEvent(Slot(BookItem), Slot(All(CharacterOnly, AtLeast("wisdom", 4))), readings);

        Assert.Null(readings[Book].Requirements);
    }

    [Fact]
    public void LeaveRequirementsUnknownWhenReadingEventsDisagreeInEitherOrder()
    {
        var repeated = All(CharacterOnly, AtLeast("wisdom", 3), AtLeast("wisdom", 3));
        var different = All(CharacterOnly, AtLeast("wisdom", 3), AtLeast("magic", 2));

        var repeatedFirst = Index(BookItem, repeated);
        BookRequirements.AddReadingEvent(Slot(BookItem), Slot(different), repeatedFirst);
        var differentFirst = Index(BookItem, different);
        BookRequirements.AddReadingEvent(Slot(BookItem), Slot(repeated), differentFirst);

        Assert.Null(repeatedFirst[Book].Requirements);
        Assert.Null(differentFirst[Book].Requirements);
    }

    [Fact]
    public void KeepRequirementsWhenReadingEventsListThemInAnotherOrder()
    {
        var readings = Index(BookItem, All(CharacterOnly, AtLeast("wisdom", 3), AtLeast("magic", 2)));
        BookRequirements.AddReadingEvent(Slot(BookItem), Slot(All(CharacterOnly, AtLeast("magic", 2), AtLeast("wisdom", 3))), readings);

        Assert.Equal(2, readings[Book].Requirements!.Length);
    }

    [Fact]
    public void IndexOnlyCardsThatEveryRestrictionAllows()
    {
        var nested = All(new BookCondition.CardIds(new[] { OtherBook, ExceptionalReader }), new BookCondition.Other());
        var item = All(new BookCondition.CardIds(new[] { Book, OtherBook }), nested);

        var readings = Index(item, All(CharacterOnly, AtLeast("wisdom", 3)));

        Assert.Equal(new[] { OtherBook }, readings.Keys);
    }

    [Fact]
    public void IgnoreSlotsThatAcceptSeveralBooks()
    {
        var item = All(new BookCondition.Other(), new BookCondition.CardIds(new[] { Book, OtherBook }));

        var readings = Index(item, All(CharacterOnly, AtLeast("wisdom", 3)));

        Assert.Empty(readings);
    }

    [Fact]
    public void KeepReaderGainsThatReadingEventsAgreeOn()
    {
        var readings = new Dictionary<int, BookReading>();
        var reader = new ReadingSlot(CharacterOnly, Optional: false, ReaderGains: new[] { 0, 0, 0, 0, 0, 0, 0, 3 });

        BookRequirements.AddReadingEvent(Slot(BookItem), reader, readings);
        BookRequirements.AddReadingEvent(Slot(BookItem), reader with { ReaderGains = new[] { 0, 0, 0, 0, 0, 0, 0, 3 } }, readings);

        Assert.Equal(new[] { 0, 0, 0, 0, 0, 0, 0, 3 }, readings[Book].Gains);
    }

    [Fact]
    public void LeaveReaderGainsUnknownWhenReadingEventsDisagree()
    {
        var readings = new Dictionary<int, BookReading>();
        var reader = new ReadingSlot(CharacterOnly, Optional: false, ReaderGains: new[] { 0, 0, 0, 0, 0, 0, 0, 3 });

        BookRequirements.AddReadingEvent(Slot(BookItem), reader, readings);
        BookRequirements.AddReadingEvent(Slot(BookItem), reader with { ReaderGains = new[] { 0, 0, 0, 0, 0, 0, 0, 2 } }, readings);

        Assert.Null(readings[Book].Gains);
    }

    private static Dictionary<int, BookReading> Index(BookCondition first, BookCondition second)
    {
        var readings = new Dictionary<int, BookReading>();
        BookRequirements.AddReadingEvent(Slot(first), Slot(second), readings);

        return readings;
    }

    private static ReadingSlot Slot(BookCondition condition) => new(condition, Optional: false, ReaderGains: null);

    private static BookCondition AtLeast(string attribute, int value) =>
        new BookCondition.Attribute(new AttributeRequirement(attribute, Comparison.AtLeast, value));

    private static BookCondition All(params BookCondition[] children) => new BookCondition.Group(Any: false, children);

    private static BookCondition Any(params BookCondition[] children) => new BookCondition.Group(Any: true, children);
}
