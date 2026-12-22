using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using ColorlightJJMPlayer.Core;

namespace ColorlightJJMPlayer;

public sealed class CardMapView : Control
{
    private static readonly IBrush BackBrush = new SolidColorBrush(Color.Parse("#0C1016"));
    private static readonly IBrush BoxBrush = new SolidColorBrush(Color.Parse("#1C2836"));
    private static readonly IBrush LabelBrush = new SolidColorBrush(Color.Parse("#E7EEF7"));
    private static readonly IPen BoxPen = new Pen(new SolidColorBrush(Color.Parse("#7DCEA0")), 1.5);
    private static readonly IPen LinePen = new Pen(new SolidColorBrush(Color.Parse("#F0B429")), 2);
    private static readonly IBrush StartBrush = new SolidColorBrush(Color.Parse("#F0B429"));

    private IReadOnlyList<CardPlacement> _cards = [];

    public IReadOnlyList<CardPlacement> Cards
    {
        get => _cards;
        set
        {
            _cards = value;
            InvalidateVisual();
        }
    }

    public CardMapView()
    {
        MinHeight = 160;
        ClipToBounds = true;
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(BackBrush, new Rect(Bounds.Size));
        if (_cards.Count == 0 || Bounds.Width < 8 || Bounds.Height < 8)
            return;

        var (wallWidth, wallHeight) = WallMap.Size(_cards);
        var pad = 10;
        var scale = Math.Min((Bounds.Width - pad * 2) / wallWidth, (Bounds.Height - pad * 2) / wallHeight);
        var originX = (Bounds.Width - wallWidth * scale) / 2;
        var originY = (Bounds.Height - wallHeight * scale) / 2;

        foreach (var card in _cards)
        {
            var box = new Rect(originX + card.X * scale, originY + card.Y * scale, Math.Max(2, card.Width * scale), Math.Max(2, card.Height * scale));
            context.FillRectangle(BoxBrush, box);
            context.DrawRectangle(null, BoxPen, box);
            var label = new FormattedText(
                card.Index.ToString(),
                System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                Typeface.Default,
                12,
                LabelBrush);
            context.DrawText(label, new Point(box.X + 4, box.Y + 3));
        }

        var ordered = _cards.OrderBy(card => card.Index).ToArray();
        for (var i = 1; i < ordered.Length; i++)
            context.DrawLine(LinePen, Center(ordered[i - 1], originX, originY, scale), Center(ordered[i], originX, originY, scale));

        if (ordered.Length > 0)
        {
            var start = Center(ordered[0], originX, originY, scale);
            context.DrawEllipse(StartBrush, null, start, 4, 4);
        }
    }

    private static Point Center(CardPlacement card, double originX, double originY, double scale) =>
        new(originX + (card.X + card.Width / 2.0) * scale, originY + (card.Y + card.Height / 2.0) * scale);
}
