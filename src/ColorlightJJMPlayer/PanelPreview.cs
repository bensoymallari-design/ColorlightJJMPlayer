using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using ColorlightJJMPlayer.Core;

namespace ColorlightJJMPlayer;

public sealed class PanelPreview : Control
{
    private const double HandleSize = 8;
    private static readonly IBrush PanelBrush = new SolidColorBrush(Color.Parse("#0C1016"));
    private static readonly IBrush HandleBrush = new SolidColorBrush(Color.Parse("#F0B429"));
    private static readonly IPen SelectionPen = new Pen(new SolidColorBrush(Color.Parse("#F0B429")), 1.5);
    private static readonly IPen GuidePen = new Pen(new SolidColorBrush(Color.Parse("#5CE1FF")), 1);
    private static readonly IPen CenterPen = new Pen(new SolidColorBrush(Color.Parse("#3A5168")), 1, dashStyle: DashStyle.Dash);
    private static readonly IPen CardPen = new Pen(new SolidColorBrush(Color.Parse("#7DCEA0")), 1);
    private static readonly IPen ChainPen = new Pen(new SolidColorBrush(Color.Parse("#F0B429")), 2);
    private static readonly IBrush CardLabelBrush = new SolidColorBrush(Color.Parse("#D5F5E3"));
    private static readonly IBrush ChainStartBrush = new SolidColorBrush(Color.Parse("#F0B429"));

    private WriteableBitmap? _frame;
    private PanelRect _layout = new(0, 0, 128, 64);
    private IReadOnlyList<CardPlacement> _cards = [];
    private IReadOnlyList<GuideLine> _guides = [];
    private ResizeHandle _handle = ResizeHandle.None;
    private PanelRect _dragStart;
    private Point _pointerStart;
    private bool _dragging;

    public int PanelWidth { get; set; } = 128;
    public int PanelHeight { get; set; } = 64;
    public bool Interactive { get; set; }
    public bool SnapEnabled { get; set; } = true;
    public IReadOnlyList<CardPlacement> Cards
    {
        get => _cards;
        set
        {
            _cards = value;
            InvalidateVisual();
        }
    }
    public event Action<PanelRect>? LayoutChanged;

    public PanelRect Layout
    {
        get => _layout;
        set
        {
            _layout = value;
            InvalidateVisual();
        }
    }

    public WriteableBitmap? Frame
    {
        get => _frame;
        set
        {
            _frame = value;
            InvalidateVisual();
        }
    }

    public PanelPreview()
    {
        ClipToBounds = false;
        Focusable = true;
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
    }

    public override void Render(DrawingContext context)
    {
        var dest = PanelBounds();
        context.FillRectangle(PanelBrush, new Rect(Bounds.Size));
        if (_frame is not null && dest.Width > 0 && dest.Height > 0)
            context.DrawImage(_frame, new Rect(_frame.Size), dest);

        if (_cards.Count > 1 && dest.Width > 0 && dest.Height > 0)
        {
            foreach (var card in _cards)
            {
                var cardBox = ToScreen(card.Bounds, dest);
                context.DrawRectangle(null, CardPen, cardBox);
                var label = new FormattedText(
                    $"Card {card.Index}",
                    System.Globalization.CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight,
                    Typeface.Default,
                    11,
                    CardLabelBrush);
                context.DrawText(label, new Point(cardBox.X + 4, cardBox.Y + 3));
            }

            var ordered = _cards.OrderBy(card => card.Index).ToArray();
            for (var i = 1; i < ordered.Length; i++)
                context.DrawLine(ChainPen, CardCenter(ordered[i - 1], dest), CardCenter(ordered[i], dest));
            if (ordered.Length > 0)
                context.DrawEllipse(ChainStartBrush, null, CardCenter(ordered[0], dest), 4, 4);
        }

        if (!Interactive)
            return;

        if (_dragging)
        {
            DrawGuide(context, dest, new GuideLine(true, PanelWidth / 2), CenterPen);
            DrawGuide(context, dest, new GuideLine(false, PanelHeight / 2), CenterPen);
            foreach (var guide in _guides)
                DrawGuide(context, dest, guide, GuidePen);
        }

        var box = ToScreen(_layout, dest);
        context.DrawRectangle(null, SelectionPen, box);
        foreach (var handle in HandlePoints(box))
            context.FillRectangle(HandleBrush, HandleRect(handle.Point));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!Interactive || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        var point = e.GetPosition(this);
        _handle = HitTest(point);
        if (_handle == ResizeHandle.None)
            return;

        _dragging = true;
        _dragStart = _layout;
        _pointerStart = point;
        _guides = [];
        e.Pointer.Capture(this);
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = e.GetPosition(this);
        if (!_dragging)
        {
            Cursor = CursorFor(Interactive ? HitTest(point) : ResizeHandle.None);
            return;
        }

        ApplyPointer(point, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_dragging)
            return;

        ApplyPointer(e.GetPosition(this), e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        _dragging = false;
        _handle = ResizeHandle.None;
        _guides = [];
        e.Pointer.Capture(null);
        InvalidateVisual();
    }

    private void ApplyPointer(Point point, bool keepAspect)
    {
        var dest = PanelBounds();
        if (dest.Width <= 0 || dest.Height <= 0)
            return;

        var panel = ToPanel(point, dest);
        var threshold = SnapEnabled ? Math.Max(2, (int)Math.Round(8 * PanelWidth / dest.Width)) : 0;
        PanelRect next;
        IReadOnlyList<GuideLine> guides = [];

        if (_handle == ResizeHandle.Move)
        {
            var startPanel = ToPanel(_pointerStart, dest);
            next = PanelLayout.Clamp(new PanelRect(
                _dragStart.X + panel.X - startPanel.X,
                _dragStart.Y + panel.Y - startPanel.Y,
                _dragStart.Width,
                _dragStart.Height), PanelWidth, PanelHeight);
            if (SnapEnabled)
            {
                var snapped = PanelLayout.SnapMove(next, PanelWidth, PanelHeight, threshold);
                next = snapped.Rect;
                guides = snapped.Guides;
            }
        }
        else
        {
            next = PanelLayout.Resize(_dragStart, _handle, panel.X, panel.Y, keepAspect, PanelWidth, PanelHeight);
            if (SnapEnabled)
            {
                var snapped = PanelLayout.SnapResize(next, _handle, PanelWidth, PanelHeight, threshold);
                next = snapped.Rect;
                guides = snapped.Guides;
            }
        }

        _guides = guides;
        if (next != _layout)
        {
            _layout = next;
            LayoutChanged?.Invoke(next);
        }

        InvalidateVisual();
    }

    private ResizeHandle HitTest(Point point)
    {
        if (!Interactive)
            return ResizeHandle.None;

        var dest = PanelBounds();
        var box = ToScreen(_layout, dest);
        foreach (var handle in HandlePoints(box))
        {
            if (HandleRect(handle.Point).Inflate(3).Contains(point))
                return handle.Handle;
        }

        return box.Contains(point) ? ResizeHandle.Move : ResizeHandle.None;
    }

    private Rect PanelBounds()
    {
        if (PanelWidth <= 0 || PanelHeight <= 0 || Bounds.Width <= 0 || Bounds.Height <= 0)
            return default;

        var scale = Math.Min(Bounds.Width / PanelWidth, Bounds.Height / PanelHeight);
        var width = PanelWidth * scale;
        var height = PanelHeight * scale;
        return new Rect((Bounds.Width - width) / 2, (Bounds.Height - height) / 2, width, height);
    }

    private Point CardCenter(CardPlacement card, Rect dest)
    {
        var box = ToScreen(card.Bounds, dest);
        return new Point(box.X + box.Width / 2, box.Y + box.Height / 2);
    }

    private Rect ToScreen(PanelRect layout, Rect dest)
    {
        var scaleX = dest.Width / Math.Max(1, PanelWidth);
        var scaleY = dest.Height / Math.Max(1, PanelHeight);
        return new Rect(dest.X + layout.X * scaleX, dest.Y + layout.Y * scaleY, layout.Width * scaleX, layout.Height * scaleY);
    }

    private (int X, int Y) ToPanel(Point point, Rect dest)
    {
        var x = (int)Math.Round((point.X - dest.X) * PanelWidth / Math.Max(1, dest.Width));
        var y = (int)Math.Round((point.Y - dest.Y) * PanelHeight / Math.Max(1, dest.Height));
        return (x, y);
    }

    private void DrawGuide(DrawingContext context, Rect dest, GuideLine guide, IPen pen)
    {
        if (guide.Vertical)
        {
            var x = dest.X + guide.Position * dest.Width / PanelWidth;
            context.DrawLine(pen, new Point(x, dest.Y), new Point(x, dest.Bottom));
        }
        else
        {
            var y = dest.Y + guide.Position * dest.Height / PanelHeight;
            context.DrawLine(pen, new Point(dest.X, y), new Point(dest.Right, y));
        }
    }

    private IEnumerable<(ResizeHandle Handle, Point Point)> HandlePoints(Rect box)
    {
        yield return (ResizeHandle.NorthWest, box.TopLeft);
        yield return (ResizeHandle.North, new Point(box.Center.X, box.Top));
        yield return (ResizeHandle.NorthEast, box.TopRight);
        yield return (ResizeHandle.West, new Point(box.Left, box.Center.Y));
        yield return (ResizeHandle.East, new Point(box.Right, box.Center.Y));
        yield return (ResizeHandle.SouthWest, box.BottomLeft);
        yield return (ResizeHandle.South, new Point(box.Center.X, box.Bottom));
        yield return (ResizeHandle.SouthEast, box.BottomRight);
    }

    private static Rect HandleRect(Point center) =>
        new(center.X - HandleSize / 2, center.Y - HandleSize / 2, HandleSize, HandleSize);

    private static Cursor CursorFor(ResizeHandle handle) => handle switch
    {
        ResizeHandle.Move => new Cursor(StandardCursorType.SizeAll),
        ResizeHandle.North or ResizeHandle.South => new Cursor(StandardCursorType.SizeNorthSouth),
        ResizeHandle.East or ResizeHandle.West => new Cursor(StandardCursorType.SizeWestEast),
        ResizeHandle.NorthWest or ResizeHandle.SouthEast => new Cursor(StandardCursorType.TopLeftCorner),
        ResizeHandle.NorthEast or ResizeHandle.SouthWest => new Cursor(StandardCursorType.TopRightCorner),
        _ => Cursor.Default
    };
}
