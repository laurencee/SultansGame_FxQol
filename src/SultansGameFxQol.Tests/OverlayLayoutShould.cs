using Xunit;

namespace SultansGameFxQol.Tests;

public sealed class OverlayLayoutShould
{
    [Theory]
    [InlineData(0.75f, 0f)]
    [InlineData(1f, 0.5f)]
    [InlineData(1.35f, 0.8f)]
    public void CenterTheVisibleIconAndValueOnAnUnnamedFrame(float scale, float valueWidthScale)
    {
        const float width = 272;
        const float height = 496;
        var layout = OverlayLayout.Measure(
            width, height, OverlayPlacement.BelowName, scale, nameBottom: null, compact: false, gains: 1, requirements: 0, valueWidthScale);
        var valueWidth = valueWidthScale * layout.RowHeight;
        var (_, iconLeft, valueLeft) = layout.Position(index: 0, requirement: false);
        var visibleRight = valueWidth > 0 ? valueLeft + valueWidth : iconLeft + layout.RowHeight;

        Assert.Equal(width / 2, layout.Left * width + (iconLeft + visibleRight) / 2, precision: 3);
        Assert.Equal(height / 2, layout.Bottom * height + layout.PadY + layout.RowHeight / 2, precision: 3);
    }

    [Fact]
    public void KeepAnUnpairedEntryAlignedWithTheFirstColumn()
    {
        var layout = OverlayLayout.Measure(
            frameWidth: 500, frameHeight: 300, placement: OverlayPlacement.BelowName, scale: 1f,
            nameBottom: null, compact: false, gains: 9, requirements: 0, valueWidthScale: 0.7f);
        var first = layout.Position(index: 0, requirement: false);
        var last = layout.Position(index: 8, requirement: false);

        Assert.Equal(4, last.Row);
        Assert.Equal(first.IconLeft, last.IconLeft);
        Assert.Equal(first.ValueLeft, last.ValueLeft);
    }

    [Fact]
    public void AlignBelowTheCardNameWhenTheFrameHasOne()
    {
        const float nameBottom = 0.7f;
        const float height = 496;
        var layout = OverlayLayout.Measure(
            frameWidth: 272, frameHeight: height, placement: OverlayPlacement.BelowName, scale: 1f,
            nameBottom, compact: false, gains: 1, requirements: 0, valueWidthScale: 0.8f);

        Assert.Equal(nameBottom, layout.Bottom + layout.Height / height, precision: 4);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MoveOverlappingRewardBadgesToTheRequestedSide(bool moveUp)
    {
        const float bottom = 0.2f;
        const float height = 0.2f;
        const float cardBottom = 0.3f;
        const float cardTop = 0.5f;
        var adjusted = OverlayLayout.AvoidCardBadge(
            bottom: bottom,
            height: height,
            cardBottom: cardBottom,
            cardTop: cardTop,
            moveUp: moveUp);

        Assert.True(moveUp ? adjusted > cardTop : adjusted + height < cardBottom);
    }

    [Fact]
    public void KeepThePreferredPlacementWhenTheOtherBadgeDoesNotOverlap()
    {
        const float bottom = 0.1f;
        var adjusted = OverlayLayout.AvoidCardBadge(
            bottom: bottom,
            height: 0.15f,
            cardBottom: 0.7f,
            cardTop: 0.9f,
            moveUp: true);

        Assert.Equal(bottom, adjusted);
    }
}
