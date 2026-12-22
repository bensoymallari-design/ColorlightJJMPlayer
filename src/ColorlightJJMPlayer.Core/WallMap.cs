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

    public static IReadOnlyList<CardPlacement> ArrangeColumn(IReadOnlyList<CardPlacement> cards)
    {
        var y = 0;
        var placed = new CardPlacement[cards.Count];
        for (var i = 0; i < cards.Count; i++)
        {
            var card = cards[i];
            placed[i] = card with { X = 0, Y = y };
            y += Math.Max(1, card.Height);
        }

        return placed;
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
