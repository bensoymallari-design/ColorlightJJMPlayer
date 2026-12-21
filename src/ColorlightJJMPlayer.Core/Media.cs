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
        using var stream = File.OpenRead(path);
        var image = ImageResult.FromStream(stream, ColorComponents.RedGreenBlue);
        return Fit(image.Data, image.Width, image.Height, width, height, mode);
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
}

public sealed class VideoDecoder : IDisposable
{
    private readonly Process _process;
    private readonly int _frameBytes;

    public VideoDecoder(string path, int width, int height, int fps, bool loop, string mode)
    {
        if (!PanelMedia.FfmpegAvailable())
            throw new InvalidOperationException("Video playback needs ffmpeg installed and available on the PATH.");

        _frameBytes = width * height * 3;
        var scale = mode switch
        {
            "stretch" => $"scale={width}:{height}",
            "cover" => $"scale={width}:{height}:force_original_aspect_ratio=increase,crop={width}:{height}",
            _ => $"scale={width}:{height}:force_original_aspect_ratio=decrease,pad={width}:{height}:(ow-iw)/2:(oh-ih)/2:black"
        };
        var loopArg = loop ? "-stream_loop -1 " : "";
        _process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "ffmpeg",
                Arguments = $"-hide_banner -loglevel error {loopArg}-i \"{path}\" -an -vf \"{scale},fps={fps}\" -f rawvideo -pix_fmt rgb24 -",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            }
        };
        _process.Start();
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
