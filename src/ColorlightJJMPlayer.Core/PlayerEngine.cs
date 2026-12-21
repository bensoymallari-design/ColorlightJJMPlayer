using System.Diagnostics;

namespace ColorlightJJMPlayer.Core;

public sealed class PlayerEngine : IDisposable
{
    private readonly object _gate = new();
    private IFrameLink? _link;
    private CancellationTokenSource? _stop;
    private Task? _loop;
    private VideoDecoder? _video;
    private byte[] _frame = new byte[128 * 64 * 3];
    private DateTime _rateWindowStart = DateTime.UtcNow;
    private int _rateWindowFrames;
    private string? _mediaPath;
    private string _mediaKind = "";
    private bool _videoLoop = true;

    public bool Connected { get; private set; }
    public bool Simulating { get; private set; }
    public string Iface { get; private set; } = "";
    public int Width { get; private set; } = 128;
    public int Height { get; private set; } = 64;
    public int Brightness { get; private set; } = 180;
    public string ColorOrder { get; private set; } = "RGB";
    public int Fps { get; private set; } = 20;
    public bool Duplicate { get; private set; } = true;
    public string FitMode { get; private set; } = "cover";
    public string Source { get; private set; } = "Idle";
    public bool Sending { get; private set; }
    public int FramesSent { get; private set; }
    public int MeasuredFps { get; private set; }
    public int LastSendMs { get; private set; }
    public string LastError { get; private set; } = "";
    public IReadOnlyList<ReceiverInfo> Cards { get; private set; } = [];
    public int LastProbePackets { get; private set; }

    public byte[] CopyFrame()
    {
        lock (_gate)
            return (byte[])_frame.Clone();
    }

    public IReadOnlyList<ReceiverInfo> Discover(string iface, bool simulate)
    {
        IFrameLink link;
        List<ReceiverInfo> cards;
        if (simulate)
        {
            link = new SimulatedLink();
            cards =
            [
                new ReceiverInfo(0, 0x05, 10, 16, 128, 64, 0, 0)
            ];
        }
        else
        {
            if (string.IsNullOrWhiteSpace(iface))
                throw new TransportException("Choose the Ethernet port that is cabled to the receiving card.");
            link = FrameTransport.Open(iface);
            try
            {
                cards = Probe(link);
            }
            catch
            {
                link.Dispose();
                throw;
            }
        }

        StopOutput();
        CloseLink();
        lock (_gate)
        {
            _link = link;
            Connected = true;
            Simulating = simulate;
            Iface = simulate ? "simulation" : iface;
            Cards = cards;
            LastError = "";
            FramesSent = 0;
            MeasuredFps = 0;
            LastSendMs = 0;
            _rateWindowFrames = 0;
            _rateWindowStart = DateTime.UtcNow;
            if (cards.Count > 0)
            {
                var width = cards.Max(card => card.Width);
                var height = cards.Max(card => card.Height);
                if (width is > 0 and <= 2048 && height is > 0 and <= 2048)
                    ResizeLocked(width, height);
                // Leave Repeat packets as the user set it. This 5A-75E holds a
                // steady picture only when those repeated packets are off.
            }

            Source = simulate ? "Practice card ready" : cards.Count > 0 ? "Card found" : "No card answered";
            if (!simulate && cards.Count == 0)
                LastError = FrameTransport.NoCardMessage(LastProbePackets, FrameTransport.DescribeLink(iface));
        }

        return cards;
    }

    public void Configure(int? width = null, int? height = null, int? brightness = null, string? colorOrder = null, int? fps = null, bool? duplicate = null)
    {
        var resized = false;
        lock (_gate)
        {
            if (width is not null || height is not null)
                resized = ResizeLocked(width ?? Width, height ?? Height);
            if (brightness is not null)
                Brightness = Math.Clamp(brightness.Value, 0, 255);
            if (colorOrder is not null)
            {
                var order = colorOrder.ToUpperInvariant();
                if (Array.IndexOf(Protocol.ColorOrders, order) < 0)
                    throw new ArgumentException("Unknown color order.");
                ColorOrder = order;
            }
            if (fps is not null)
                Fps = Math.Clamp(fps.Value, 1, 60);
            if (duplicate is not null)
                Duplicate = duplicate.Value;
        }

        if (resized)
            ReloadMedia();
    }

    public void SetFit(string mode)
    {
        var fit = NormalizeFit(mode);
        lock (_gate)
            FitMode = fit;
        ReloadMedia();
    }

    public void ShowPattern(string name)
    {
        lock (_gate)
        {
            CloseVideoLocked();
            _mediaPath = null;
            _mediaKind = "";
            _frame = Patterns.Render(name, Width, Height);
            Source = $"Pattern · {name}";
        }
        EnsureOutput();
    }

    public void ShowImage(string path, string mode)
    {
        int width, height;
        lock (_gate)
        {
            width = Width;
            height = Height;
        }
        var frame = PanelMedia.FitImage(path, width, height, mode);
        lock (_gate)
        {
            CloseVideoLocked();
            _mediaPath = path;
            _mediaKind = "image";
            FitMode = NormalizeFit(mode);
            _frame = frame;
            Source = "Image";
        }
        EnsureOutput();
    }

    public void ShowVideo(string path, bool loop, string mode)
    {
        lock (_gate)
        {
            CloseVideoLocked();
            _mediaPath = path;
            _mediaKind = "video";
            _videoLoop = loop;
            FitMode = NormalizeFit(mode);
            _video = new VideoDecoder(path, Width, Height, Fps, loop, mode);
            Source = "Video";
        }
        EnsureOutput();
    }

    public void Blank() => ShowPattern("black");

    public void StopOutput()
    {
        CancellationTokenSource? stop;
        Task? loop;
        lock (_gate)
        {
            stop = _stop;
            loop = _loop;
            _stop = null;
            _loop = null;
        }
        stop?.Cancel();
        try { loop?.Wait(TimeSpan.FromSeconds(2)); } catch { /* The output loop is stopping. */ }
        stop?.Dispose();
        lock (_gate)
        {
            CloseVideoLocked();
            Sending = false;
            if (Source != "Idle")
                Source = "Stopped";
        }
    }

    public void Disconnect()
    {
        StopOutput();
        CloseLink();
        lock (_gate)
        {
            Connected = false;
            Simulating = false;
            Iface = "";
            Cards = [];
            Source = "Idle";
            FramesSent = 0;
        }
    }

    public void Dispose() => Disconnect();

    private void EnsureOutput()
    {
        lock (_gate)
        {
            if (!Connected || _link is null)
                throw new TransportException("Discover a receiving card, or start practice mode, before sending pixels.");
            if (_loop is { IsCompleted: false })
            {
                Sending = true;
                return;
            }

            _stop = new CancellationTokenSource();
            var token = _stop.Token;
            Sending = true;
            LastError = "";
            _loop = Task.Run(() => Run(token), token);
        }
    }

    private void Run(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            var started = DateTime.UtcNow;
            try
            {
                Tick();
                lock (_gate)
                {
                    if (LastError.Length > 0)
                        LastError = "";
                }
            }
            catch (Exception ex)
            {
                // A pulled cable makes the next sends fail. Keep the loop alive so
                // plugging the cable back in resumes the picture without another Discover.
                lock (_gate)
                    LastError = ex.Message;
                token.WaitHandle.WaitOne(50);
                continue;
            }

            int fps;
            lock (_gate) fps = Fps;
            var delay = TimeSpan.FromSeconds(1.0 / fps) - (DateTime.UtcNow - started);
            if (delay > TimeSpan.Zero)
                token.WaitHandle.WaitOne(delay);
        }
    }

    private void Tick()
    {
        VideoDecoder? video;
        lock (_gate) video = _video;
        if (video is not null)
        {
            var next = video.Read();
            lock (_gate)
            {
                if (next is null)
                {
                    CloseVideoLocked();
                    Source = "Video ended";
                }
                else
                {
                    _frame = next;
                }
            }
        }
        SendCurrent();
    }

    private void SendCurrent()
    {
        IFrameLink link;
        byte[] frame;
        int width, height, brightness;
        string order;
        bool duplicate;
        lock (_gate)
        {
            if (_link is null)
                throw new TransportException("The Ethernet link is closed.");
            link = _link;
            frame = _frame;
            width = Width;
            height = Height;
            brightness = Brightness;
            order = ColorOrder;
            duplicate = Duplicate;
        }

        var packets = Protocol.BuildFrame(frame, width, height, brightness, order, duplicate);
        var started = Stopwatch.GetTimestamp();
        link.SendBurst(packets.BeforeSync);

        // The card latches when sync arrives. A sync that follows the last row too
        // closely can land before that row is stored, and the panel then lights only part way.
        WaitMicroseconds(1000);
        link.SendBurst(packets.Sync);

        var elapsedMs = (int)Math.Round(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        lock (_gate)
        {
            FramesSent++;
            LastSendMs = elapsedMs;
            _rateWindowFrames++;
            var window = DateTime.UtcNow - _rateWindowStart;
            if (window >= TimeSpan.FromSeconds(1))
            {
                MeasuredFps = (int)Math.Round(_rateWindowFrames / window.TotalSeconds);
                _rateWindowFrames = 0;
                _rateWindowStart = DateTime.UtcNow;
            }
        }
    }

    private static void WaitMicroseconds(int microseconds)
    {
        var until = Stopwatch.GetTimestamp() + microseconds * Stopwatch.Frequency / 1_000_000;
        while (Stopwatch.GetTimestamp() < until)
            Thread.SpinWait(20);
    }

    private bool ResizeLocked(int width, int height)
    {
        width = Math.Clamp(width, 1, 2048);
        height = Math.Clamp(height, 1, 2048);
        if (width == Width && height == Height && _frame.Length == width * height * 3)
            return false;

        Width = width;
        Height = height;
        _frame = new byte[Width * Height * 3];
        return true;
    }

    private void ReloadMedia()
    {
        string? path;
        string kind;
        string fit;
        bool loop;
        bool connected;
        lock (_gate)
        {
            path = _mediaPath;
            kind = _mediaKind;
            fit = FitMode;
            loop = _videoLoop;
            connected = Connected;
        }

        if (!connected || path is null)
            return;
        if (kind == "image")
            ShowImage(path, fit);
        else if (kind == "video")
            ShowVideo(path, loop, fit);
    }

    private static string NormalizeFit(string mode) => mode switch
    {
        "cover" => "cover",
        "stretch" => "stretch",
        _ => "contain"
    };

    private void CloseVideoLocked()
    {
        _video?.Dispose();
        _video = null;
    }

    private void CloseLink()
    {
        _link?.Dispose();
        _link = null;
    }

    private List<ReceiverInfo> Probe(IFrameLink link)
    {
        LastProbePackets = 0;
        var cards = new List<ReceiverInfo>();
        for (var index = 0; index < 16; index++)
        {
            var found = Ask(link, index, index == 0 ? 3 : 1);
            if (found is null)
                break;
            cards.Add(found);
        }
        return cards;
    }

    private ReceiverInfo? Ask(IFrameLink link, int index, int attempts)
    {
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            link.Send(Protocol.DiscoverFrame(index));
            var deadline = DateTime.UtcNow.AddMilliseconds(400);
            while (DateTime.UtcNow < deadline)
            {
                var packet = link.Receive(deadline - DateTime.UtcNow);
                if (packet is null)
                    continue;
                LastProbePackets++;
                var parsed = Protocol.ParseResponse(packet, index);
                if (parsed is not null)
                    return parsed;
            }
        }
        return null;
    }
}
