namespace ColorlightJJMPlayer.Core;

public readonly record struct PanelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public int CenterX => X + Width / 2;
    public int CenterY => Y + Height / 2;

    public bool Fills(int panelWidth, int panelHeight) =>
        X == 0 && Y == 0 && Width == panelWidth && Height == panelHeight;
}

public readonly record struct GuideLine(bool Vertical, int Position);

public sealed record SnapResult(PanelRect Rect, IReadOnlyList<GuideLine> Guides);

public enum ResizeHandle
{
    None,
    Move,
    North,
    South,
    East,
    West,
    NorthEast,
    NorthWest,
    SouthEast,
    SouthWest
}

public static class PanelLayout
{
    public const int MinSize = 8;

    public static PanelRect Preset(string mode, int sourceWidth, int sourceHeight, int panelWidth, int panelHeight)
    {
        panelWidth = Math.Max(1, panelWidth);
        panelHeight = Math.Max(1, panelHeight);
        if (mode is "stretch" or "cover" || sourceWidth <= 0 || sourceHeight <= 0)
            return new PanelRect(0, 0, panelWidth, panelHeight);

        var scale = Math.Min(panelWidth / (double)sourceWidth, panelHeight / (double)sourceHeight);
        var width = Math.Clamp((int)Math.Round(sourceWidth * scale), 1, panelWidth);
        var height = Math.Clamp((int)Math.Round(sourceHeight * scale), 1, panelHeight);
        return new PanelRect((panelWidth - width) / 2, (panelHeight - height) / 2, width, height);
    }

    public static PanelRect Clamp(PanelRect rect, int panelWidth, int panelHeight)
    {
        panelWidth = Math.Max(1, panelWidth);
        panelHeight = Math.Max(1, panelHeight);
        var minWidth = Math.Min(MinSize, panelWidth);
        var minHeight = Math.Min(MinSize, panelHeight);
        var width = Math.Clamp(rect.Width, minWidth, panelWidth);
        var height = Math.Clamp(rect.Height, minHeight, panelHeight);
        var x = Math.Clamp(rect.X, 0, panelWidth - width);
        var y = Math.Clamp(rect.Y, 0, panelHeight - height);
        return new PanelRect(x, y, width, height);
    }

    public static PanelRect ScaleToPanel(PanelRect rect, int oldWidth, int oldHeight, int newWidth, int newHeight)
    {
        if (oldWidth <= 0 || oldHeight <= 0 || rect.Fills(oldWidth, oldHeight))
            return new PanelRect(0, 0, Math.Max(1, newWidth), Math.Max(1, newHeight));

        var x = (int)Math.Round(rect.X * newWidth / (double)oldWidth);
        var y = (int)Math.Round(rect.Y * newHeight / (double)oldHeight);
        var width = Math.Max(1, (int)Math.Round(rect.Width * newWidth / (double)oldWidth));
        var height = Math.Max(1, (int)Math.Round(rect.Height * newHeight / (double)oldHeight));
        return Clamp(new PanelRect(x, y, width, height), newWidth, newHeight);
    }

    public static SnapResult SnapMove(PanelRect rect, int panelWidth, int panelHeight, int threshold)
    {
        rect = Clamp(rect, panelWidth, panelHeight);
        var guides = new List<GuideLine>();
        var xTargets = new[] { 0, panelWidth / 2, panelWidth };
        var yTargets = new[] { 0, panelHeight / 2, panelHeight };

        var x = SnapAxis(rect.X, rect.Width, xTargets, threshold, out var xGuide);
        var y = SnapAxis(rect.Y, rect.Height, yTargets, threshold, out var yGuide);
        if (xGuide is int vertical)
            guides.Add(new GuideLine(true, vertical));
        if (yGuide is int horizontal)
            guides.Add(new GuideLine(false, horizontal));

        return new SnapResult(Clamp(new PanelRect(x, y, rect.Width, rect.Height), panelWidth, panelHeight), guides);
    }

    public static SnapResult SnapResize(PanelRect rect, ResizeHandle handle, int panelWidth, int panelHeight, int threshold)
    {
        rect = Clamp(rect, panelWidth, panelHeight);
        var guides = new List<GuideLine>();
        var left = rect.X;
        var top = rect.Y;
        var right = rect.Right;
        var bottom = rect.Bottom;
        var xTargets = new[] { 0, panelWidth / 2, panelWidth };
        var yTargets = new[] { 0, panelHeight / 2, panelHeight };

        if (MovesWest(handle) && TrySnapEdge(left, xTargets, threshold, out var snappedLeft))
        {
            left = snappedLeft;
            guides.Add(new GuideLine(true, snappedLeft));
        }
        if (MovesEast(handle) && TrySnapEdge(right, xTargets, threshold, out var snappedRight))
        {
            right = snappedRight;
            guides.Add(new GuideLine(true, snappedRight));
        }
        if (MovesNorth(handle) && TrySnapEdge(top, yTargets, threshold, out var snappedTop))
        {
            top = snappedTop;
            guides.Add(new GuideLine(false, snappedTop));
        }
        if (MovesSouth(handle) && TrySnapEdge(bottom, yTargets, threshold, out var snappedBottom))
        {
            bottom = snappedBottom;
            guides.Add(new GuideLine(false, snappedBottom));
        }

        var snapped = new PanelRect(left, top, Math.Max(1, right - left), Math.Max(1, bottom - top));
        return new SnapResult(Clamp(snapped, panelWidth, panelHeight), guides);
    }

    public static PanelRect Resize(PanelRect start, ResizeHandle handle, int pointerX, int pointerY, bool keepAspect, int panelWidth, int panelHeight)
    {
        var left = start.X;
        var top = start.Y;
        var right = start.Right;
        var bottom = start.Bottom;
        var aspect = start.Width / (double)Math.Max(1, start.Height);

        if (MovesWest(handle))
            left = pointerX;
        if (MovesEast(handle))
            right = pointerX;
        if (MovesNorth(handle))
            top = pointerY;
        if (MovesSouth(handle))
            bottom = pointerY;

        if (right < left)
            (left, right) = (right, left);
        if (bottom < top)
            (top, bottom) = (bottom, top);

        if (keepAspect && handle is not ResizeHandle.Move and not ResizeHandle.None)
        {
            var width = Math.Max(1, right - left);
            var height = Math.Max(1, bottom - top);
            if (handle is ResizeHandle.East or ResizeHandle.West)
            {
                height = Math.Max(1, (int)Math.Round(width / aspect));
                var center = start.Y + start.Height / 2;
                top = center - height / 2;
                bottom = top + height;
            }
            else if (handle is ResizeHandle.North or ResizeHandle.South)
            {
                width = Math.Max(1, (int)Math.Round(height * aspect));
                var center = start.X + start.Width / 2;
                left = center - width / 2;
                right = left + width;
            }
            else
            {
                if (Math.Abs(width - start.Width) >= Math.Abs(height - start.Height))
                    height = Math.Max(1, (int)Math.Round(width / aspect));
                else
                    width = Math.Max(1, (int)Math.Round(height * aspect));

                if (MovesWest(handle))
                    left = right - width;
                else
                    right = left + width;
                if (MovesNorth(handle))
                    top = bottom - height;
                else
                    bottom = top + height;
            }
        }

        return Clamp(new PanelRect(left, top, right - left, bottom - top), panelWidth, panelHeight);
    }

    public static bool MovesWest(ResizeHandle handle) =>
        handle is ResizeHandle.West or ResizeHandle.NorthWest or ResizeHandle.SouthWest;

    public static bool MovesEast(ResizeHandle handle) =>
        handle is ResizeHandle.East or ResizeHandle.NorthEast or ResizeHandle.SouthEast;

    public static bool MovesNorth(ResizeHandle handle) =>
        handle is ResizeHandle.North or ResizeHandle.NorthWest or ResizeHandle.NorthEast;

    public static bool MovesSouth(ResizeHandle handle) =>
        handle is ResizeHandle.South or ResizeHandle.SouthWest or ResizeHandle.SouthEast;

    private static int SnapAxis(int start, int size, int[] targets, int threshold, out int? guide)
    {
        guide = null;
        var best = threshold + 1;
        var snapped = start;
        foreach (var anchor in new[] { 0, size / 2, size })
        {
            var value = start + anchor;
            foreach (var target in targets)
            {
                var distance = Math.Abs(value - target);
                if (distance > threshold || distance > best)
                    continue;
                if (distance == best && guide is int existing && Prefer(existing, target))
                    continue;
                best = distance;
                snapped = start + (target - value);
                guide = target;
            }
        }

        return snapped;
    }

    private static bool TrySnapEdge(int value, int[] targets, int threshold, out int snapped)
    {
        snapped = value;
        var best = threshold + 1;
        var found = false;
        foreach (var target in targets)
        {
            var distance = Math.Abs(value - target);
            if (distance > threshold || distance > best)
                continue;
            best = distance;
            snapped = target;
            found = true;
        }

        return found;
    }

    private static bool Prefer(int current, int candidate) =>
        candidate != 0 && current == 0 ? false : Math.Abs(candidate) < Math.Abs(current);
}
