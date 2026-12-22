using System.Diagnostics;
using StbImageSharp;

namespace ColorlightJJMPlayer.Core;

public static class PanelMedia
{
    public static bool FfmpegAvailable()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = "ffmpeg",
                Arguments = "-version",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            });
            process?.WaitForExit(3000);
            return process is { ExitCode: 0 };
        }
        catch
        {
            return false;
        }
    }

    public static byte[] FitImage(string path, int width, int height, string mode)
    {
        var image = LoadImage(path);
        return Fit(image.Data, image.Width, image.Height, width, height, mode);
    }

    public static (byte[] Data, int Width, int Height) LoadImage(string path)
    {
        using var stream = File.OpenRead(path);
        var image = ImageResult.FromStream(stream, ColorComponents.RedGreenBlue);
        return (image.Data, image.Width, image.Height);
    }

    public static byte[] Compose(byte[] source, int sourceWidth, int sourceHeight, int panelWidth, int panelHeight, PanelRect layout, string mode)
    {
        layout = PanelLayout.Clamp(layout, panelWidth, panelHeight);
        var fitted = Fit(source, sourceWidth, sourceHeight, layout.Width, layout.Height, mode);
        if (layout.Fills(panelWidth, panelHeight))
            return fitted;

        var canvas = new byte[panelWidth * panelHeight * 3];
        for (var y = 0; y < layout.Height; y++)
        {
            var destY = layout.Y + y;
            if (destY < 0 || destY >= panelHeight)
                continue;
            var destX = Math.Max(0, layout.X);
            var srcX = Math.Max(0, -layout.X);
            var copyWidth = Math.Min(layout.Width - srcX, panelWidth - destX);
            if (copyWidth <= 0)
                continue;
            Buffer.BlockCopy(fitted, (y * layout.Width + srcX) * 3, canvas, (destY * panelWidth + destX) * 3, copyWidth * 3);
        }

        return canvas;
    }

    public static (int Width, int Height) ProbeVideo(string path)
    {
        var probed = ReadProbe(path);
        if (probed.Width > 0 && probed.Height > 0)
            return LimitDecodeSize(probed.Width, probed.Height);

        throw new InvalidOperationException("Could not read the video size. Check that ffmpeg can open this file.");
    }

    public static (int Width, int Height) LimitDecodeSize(int width, int height, int maxSide = 1920)
    {
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        var longest = Math.Max(width, height);
        if (longest <= maxSide)
            return (width, height);

        var scale = maxSide / (double)longest;
        return (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
    }

    public static byte[] Fit(byte[] source, int sourceWidth, int sourceHeight, int width, int height, string mode)
    {
        if (mode == "stretch")
            return Resize(source, sourceWidth, sourceHeight, width, height);

        var scale = mode == "cover"
            ? Math.Max(width / (double)sourceWidth, height / (double)sourceHeight)
            : Math.Min(width / (double)sourceWidth, height / (double)sourceHeight);
        var newWidth = Math.Max(1, (int)Math.Round(sourceWidth * scale));
        var newHeight = Math.Max(1, (int)Math.Round(sourceHeight * scale));
        var resized = Resize(source, sourceWidth, sourceHeight, newWidth, newHeight);
        var canvas = new byte[width * height * 3];

        if (mode == "cover")
        {
            var left = Math.Max(0, (newWidth - width) / 2);
            var top = Math.Max(0, (newHeight - height) / 2);
            for (var y = 0; y < height; y++)
            {
                var srcY = Math.Min(newHeight - 1, top + y);
                Buffer.BlockCopy(resized, (srcY * newWidth + left) * 3, canvas, y * width * 3, Math.Min(width, newWidth - left) * 3);
            }
            return canvas;
        }

        var offsetX = (width - newWidth) / 2;
        var offsetY = (height - newHeight) / 2;
        for (var y = 0; y < newHeight; y++)
        {
            var destY = offsetY + y;
            if (destY < 0 || destY >= height)
                continue;
            var destX = Math.Max(0, offsetX);
            var srcX = Math.Max(0, -offsetX);
            var copyWidth = Math.Min(newWidth - srcX, width - destX);
            if (copyWidth <= 0)
                continue;
            Buffer.BlockCopy(resized, (y * newWidth + srcX) * 3, canvas, (destY * width + destX) * 3, copyWidth * 3);
        }

        return canvas;
    }

    private static byte[] Resize(byte[] source, int sourceWidth, int sourceHeight, int width, int height)
    {
        var output = new byte[width * height * 3];
        for (var y = 0; y < height; y++)
        {
            var srcY = Math.Min(sourceHeight - 1, y * sourceHeight / height);
            for (var x = 0; x < width; x++)
            {
                var srcX = Math.Min(sourceWidth - 1, x * sourceWidth / width);
                var src = (srcY * sourceWidth + srcX) * 3;
                var dst = (y * width + x) * 3;
                output[dst] = source[src];
                output[dst + 1] = source[src + 1];
                output[dst + 2] = source[src + 2];
            }
        }

        return output;
    }

    private static (int Width, int Height) ReadProbe(string path)
    {
        var fromProbe = RunCapture("ffprobe", $"-v error -select_streams v:0 -show_entries stream=width,height -of csv=p=0:s=x \"{path}\"");
        var parsed = ParseSize(fromProbe);
        if (parsed.Width > 0)
            return parsed;

        var fromFfmpeg = RunCapture("ffmpeg", $"-hide_banner -i \"{path}\"");
        return ParseSize(fromFfmpeg);
    }

    private static (int Width, int Height) ParseSize(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return (0, 0);

        foreach (var line in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = line.Trim();
            var parts = trimmed.Split('x');
            if (parts.Length == 2 && int.TryParse(parts[0], out var width) && int.TryParse(parts[1], out var height) && width > 0 && height > 0)
                return (width, height);

            var match = System.Text.RegularExpressions.Regex.Match(trimmed, @"(\d{2,5})x(\d{2,5})");
            if (match.Success)
                return (int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value));
        }

        return (0, 0);
    }

    private static string RunCapture(string fileName, string arguments)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            });
            if (process is null)
                return "";
            var output = process.StandardOutput.ReadToEnd();
            var error = process.StandardError.ReadToEnd();
            process.WaitForExit(5000);
            return string.IsNullOrWhiteSpace(output) ? error : output + "\n" + error;
        }
        catch
        {
            return "";
        }
    }
}

public sealed class VideoDecoder : IDisposable
{
    private readonly Process _process;
    private readonly int _frameBytes;

    public int Width { get; }
    public int Height { get; }
    public int FramesPerSecond { get; }

    public VideoDecoder(string path, int fps, bool loop)
    {
        if (!PanelMedia.FfmpegAvailable())
            throw new InvalidOperationException("Video playback needs ffmpeg installed and available on the PATH.");

        var size = PanelMedia.ProbeVideo(path);
        Width = size.Width;
        Height = size.Height;
        FramesPerSecond = Math.Max(1, fps);
        _frameBytes = Width * Height * 3;
        var loopArg = loop ? "-stream_loop -1 " : "";
        _process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "ffmpeg",
                Arguments = $"-hide_banner -loglevel error {loopArg}-i \"{path}\" -an -vf \"scale={Width}:{Height},fps={FramesPerSecond}\" -f rawvideo -pix_fmt rgb24 -",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            }
        };
        _process.Start();
        _ = Task.Run(() =>
        {
            try { _process.StandardError.ReadToEnd(); }
            catch { /* The decoder is stopping. */ }
        });
    }

    public byte[]? Read()
    {
        var buffer = new byte[_frameBytes];
        var read = 0;
        var stream = _process.StandardOutput.BaseStream;
        while (read < _frameBytes)
        {
            var got = stream.Read(buffer, read, _frameBytes - read);
            if (got <= 0)
                return null;
            read += got;
        }
        return buffer;
    }

    public void Dispose()
    {
        try
        {
            if (!_process.HasExited)
                _process.Kill(entireProcessTree: true);
        }
        catch
        {
            // The decoder may already have exited.
        }
        _process.Dispose();
    }
}
