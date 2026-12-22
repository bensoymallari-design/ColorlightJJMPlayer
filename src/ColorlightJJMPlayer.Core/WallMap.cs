namespace ColorlightJJMPlayer.Core;

public sealed record CardPlacement(int Index, int Width, int Height, int X, int Y)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;

    public PanelRect Bounds => new(X, Y, Width, Height);
}

public static class WallMap
{
    public const int MaxSide = 2048;

    public static IReadOnlyList<CardPlacement> FromCards(IReadOnlyList<ReceiverInfo> cards) =>
        cards.Select(card => new CardPlacement(card.Index, card.Width, card.Height, 0, 0)).ToArray();

    public static IReadOnlyList<CardPlacement> ArrangeRow(IReadOnlyList<CardPlacement> cards)
    {
        var x = 0;
        var placed = new CardPlacement[cards.Count];
        for (var i = 0; i < cards.Count; i++)
        {
            var card = cards[i];
            placed[i] = card with { X = x, Y = 0 };
            x += Math.Max(1, card.Width);
        }

        return placed;
    }

    public static IReadOnlyList<CardPlacement> ArrangeColumn(IReadOnlyList<CardPlacement> cards) =>
        Connect(cards, 1, "top-bottom");

    public static IReadOnlyList<CardPlacement> Connect(IReadOnlyList<CardPlacement> cards, int columns, string pattern)
    {
        if (cards.Count == 0)
            return [];

        columns = Math.Clamp(columns, 1, cards.Count);
        var slots = new (int Row, int Col)[cards.Count];
        var rows = (cards.Count + columns - 1) / columns;

        for (var i = 0; i < cards.Count; i++)
            slots[i] = Slot(i, columns, rows, pattern);

        var columnWidth = new int[columns];
        var rowHeight = new int[rows];
        for (var i = 0; i < cards.Count; i++)
        {
            var (row, col) = slots[i];
            columnWidth[col] = Math.Max(columnWidth[col], Math.Max(1, cards[i].Width));
            rowHeight[row] = Math.Max(rowHeight[row], Math.Max(1, cards[i].Height));
        }

        var columnX = new int[columns];
        for (var col = 1; col < columns; col++)
            columnX[col] = columnX[col - 1] + columnWidth[col - 1];
        var rowY = new int[rows];
        for (var row = 1; row < rows; row++)
            rowY[row] = rowY[row - 1] + rowHeight[row - 1];

        var placed = new CardPlacement[cards.Count];
        for (var i = 0; i < cards.Count; i++)
        {
            var (row, col) = slots[i];
            placed[i] = cards[i] with { X = columnX[col], Y = rowY[row] };
        }

        return placed;
    }

    private static (int Row, int Col) Slot(int index, int columns, int rows, string pattern)
    {
        if (pattern is "top-bottom" or "bottom-top" or "snake-vertical")
        {
            var col = index / rows;
            var offset = index % rows;
            var reverse = pattern == "bottom-top" || (pattern == "snake-vertical" && col % 2 == 1);
            var row = reverse ? rows - 1 - offset : offset;
            if (row >= rows || col >= columns)
                return (Math.Min(row, rows - 1), Math.Min(col, columns - 1));
            return (row, col);
        }

        var rowIndex = index / columns;
        var columnOffset = index % columns;
        var reverseRow = pattern == "right-left" || (pattern == "snake" && rowIndex % 2 == 1);
        var column = reverseRow ? columns - 1 - columnOffset : columnOffset;
        return (rowIndex, column);
    }

    public static CardPlacement Move(CardPlacement card, int x, int y) =>
        card with { X = Math.Max(0, x), Y = Math.Max(0, y) };

    public static (int Width, int Height) Size(IReadOnlyList<CardPlacement> cards)
    {
        if (cards.Count == 0)
            return (0, 0);

        var width = cards.Max(card => card.Right);
        var height = cards.Max(card => card.Bottom);
        return (Math.Max(1, width), Math.Max(1, height));
    }

    public static void EnsureFits(IReadOnlyList<CardPlacement> cards)
    {
        var (width, height) = Size(cards);
        if (width > MaxSide || height > MaxSide)
            throw new ArgumentException($"The wall is {width}×{height}. This player sends up to {MaxSide}×{MaxSide}.");
    }
}
