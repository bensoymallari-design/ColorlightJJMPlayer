namespace ColorlightJJMPlayer.Core;

public static class Patterns
{
    public static readonly string[] Names =
        ["black", "white", "red", "green", "blue", "bars", "grid", "gradient", "checker"];

    public static byte[] Render(string name, int width, int height) => name switch
    {
        "black" => Solid(width, height, 0, 0, 0),
        "white" => Solid(width, height, 255, 255, 255),
        "red" => Solid(width, height, 255, 0, 0),
        "green" => Solid(width, height, 0, 255, 0),
        "blue" => Solid(width, height, 0, 0, 255),
        "bars" => Bars(width, height),
        "grid" => Grid(width, height),
        "gradient" => Gradient(width, height),
        "checker" => Checker(width, height),
        _ => throw new ArgumentException($"Unknown pattern: {name}")
    };

    public static byte[] Solid(int width, int height, byte r, byte g, byte b)
    {
        var frame = new byte[width * height * 3];
        for (var i = 0; i < frame.Length; i += 3)
        {
            frame[i] = r;
            frame[i + 1] = g;
            frame[i + 2] = b;
        }

        return frame;
    }

    private static byte[] Bars(int width, int height)
    {
        (byte R, byte G, byte B)[] colors =
        [
            (255, 255, 255), (255, 255, 0), (0, 255, 255), (0, 255, 0),
            (255, 0, 255), (255, 0, 0), (0, 0, 255), (0, 0, 0)
        ];
        var frame = new byte[width * height * 3];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var color = colors[Math.Min(colors.Length - 1, x * colors.Length / Math.Max(1, width))];
                var i = (y * width + x) * 3;
                frame[i] = color.R;
                frame[i + 1] = color.G;
                frame[i + 2] = color.B;
            }
        }

        return frame;
    }

    private static byte[] Grid(int width, int height)
    {
        var frame = new byte[width * height * 3];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var on = x % 16 == 0 || y % 16 == 0 || x == width - 1 || y == height - 1;
                (byte R, byte G, byte B) color = x == 0 || y == 0
                    ? ((byte)255, (byte)180, (byte)40)
                    : on ? ((byte)40, (byte)90, (byte)140) : ((byte)8, (byte)10, (byte)14);
                var i = (y * width + x) * 3;
                frame[i] = color.R;
                frame[i + 1] = color.G;
                frame[i + 2] = color.B;
            }
        }

        return frame;
    }

    private static byte[] Gradient(int width, int height)
    {
        var frame = new byte[width * height * 3];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = (y * width + x) * 3;
                frame[i] = (byte)(255 * x / Math.Max(1, width - 1));
                frame[i + 1] = (byte)(255 * y / Math.Max(1, height - 1));
                frame[i + 2] = 128;
            }
        }

        return frame;
    }

    private static byte[] Checker(int width, int height)
    {
        var frame = new byte[width * height * 3];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var on = ((x / 8) + (y / 8)) % 2 == 0;
                var value = on ? (byte)230 : (byte)20;
                var i = (y * width + x) * 3;
                frame[i] = value;
                frame[i + 1] = value;
                frame[i + 2] = value;
            }
        }

        return frame;
    }
}
