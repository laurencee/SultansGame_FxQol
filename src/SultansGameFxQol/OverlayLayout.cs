namespace SultansGameFxQol;

internal enum OverlayPlacement
{
    BelowName,
    AboveCard,
    InsideBottom,
}

internal readonly record struct OverlayLayout
{
    private const float ValueGap = 0.08f;
    private const float PairGap = 0.12f;
    private const float BottomInset = 0.09f;

    public float Left { get; private init; }
    public float Bottom { get; private init; }
    public float Width { get; private init; }
    public float Height { get; private init; }
    public float RowHeight { get; private init; }
    public float ValueWidth { get; private init; }
    public float PadX { get; private init; }
    public float PadY { get; private init; }
    public float GapY { get; private init; }
    public int GainRows { get; private init; }
    private int Columns { get; init; }
    private float PairWidth { get; init; }

    // Left and Bottom are frame fractions. Content dimensions are measured in the frame's local units.
    public static OverlayLayout Measure(
        float frameWidth,
        float frameHeight,
        OverlayPlacement placement,
        float scale,
        float? nameBottom,
        bool compact,
        int gains,
        int requirements,
        float valueWidthScale)
    {
        const float rowFraction = 0.125f;
        const float maxWidth = 0.9f;
        const float sidePadding = 0.035f;
        const float verticalPadding = 0.0175f;
        const float rowGap = 0.009f;
        var padX = sidePadding * frameWidth;
        var padY = verticalPadding * frameHeight;
        var gapY = rowGap * frameHeight;
        var desiredHeight = rowFraction * scale * frameHeight;
        var pairScale = valueWidthScale == 0 ? 1 : 1 + ValueGap + valueWidthScale;
        const float bottomMargin = 0.02f;
        const float maxInsideHeight = 0.75f;
        var maxHeight = placement switch
        {
            OverlayPlacement.AboveCard => 1,
            OverlayPlacement.InsideBottom => Math.Min(maxInsideHeight, (nameBottom ?? 1) - BottomInset),
            _ => (nameBottom ?? (1 - bottomMargin)) - bottomMargin,
        } * frameHeight;

        var fit = Fit(1);
        var columns = !compact && fit < desiredHeight && Fit(2) > fit ? 2 : 1;
        var rowHeight = Math.Clamp(Fit(columns), 0, desiredHeight);
        var rows = CountRows(columns);
        var width = RowScale(columns) * rowHeight + 2 * padX;
        var height = rows * rowHeight + (rows - 1) * gapY + 2 * padY;
        var heightFraction = height / frameHeight;
        const float aboveGap = 0.025f;
        var bottom = placement switch
        {
            OverlayPlacement.AboveCard => 1 + aboveGap,
            OverlayPlacement.InsideBottom => BottomInset,
            _ => nameBottom - heightFraction ?? Center(1, heightFraction),
        };

        return new OverlayLayout
        {
            Left = Center(1, width / frameWidth),
            Bottom = bottom,
            Width = width,
            Height = height,
            RowHeight = rowHeight,
            ValueWidth = valueWidthScale * rowHeight,
            PadX = padX,
            PadY = padY,
            GapY = gapY,
            GainRows = Rows(gains, columns),
            Columns = columns,
            PairWidth = pairScale * rowHeight,
        };

        float Fit(int count) => Math.Min(
            (maxHeight - 2 * padY - (CountRows(count) - 1) * gapY) / CountRows(count),
            (maxWidth * frameWidth - 2 * padX) / RowScale(count));

        float RowScale(int count) => count * pairScale + (count - 1) * PairGap;
        int CountRows(int count) => Rows(gains, count) + (requirements == 0 ? 0 : 1 + Rows(requirements, count));
        static int Rows(int entries, int count) => (entries + count - 1) / count;
    }

    public (int Row, float IconLeft, float ValueLeft) Position(int index, bool requirement)
    {
        var column = index % Columns;
        var row = index / Columns;
        var iconLeft = PadX + column * (PairWidth + PairGap * RowHeight);
        var valueLeft = iconLeft + (PairWidth - ValueWidth);

        return (requirement ? GainRows + 1 + row : row, iconLeft, valueLeft);
    }

    private static float Center(float extent, float content) => (extent - content) / 2;

    public static float AvoidCardBadge(
        float bottom,
        float height,
        float cardBottom,
        float cardTop,
        bool moveUp)
    {
        const float gap = 0.025f;
        if (bottom >= cardTop + gap || bottom + height <= cardBottom - gap) return bottom;

        return moveUp ? cardTop + gap : cardBottom - gap - height;
    }
}
