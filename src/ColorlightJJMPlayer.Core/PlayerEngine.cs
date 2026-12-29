using System.Diagnostics;

namespace ColorlightJJMPlayer.Core;

public sealed class PlayerEngine : IDisposable
{
    private readonly object _gate = new();
    private readonly object _sendGate = new();
    private IFrameLink? _link;
    private CancellationTokenSource? _stop;
    private Task? _loop;
    private VideoDecoder? _video;
    private CancellationTokenSource? _videoStop;
    private Task? _videoReader;
    private byte[] _frame = new byte[128 * 64 * 3];
    private DateTime _rateWindowStart = DateTime.UtcNow;
    private int _rateWindowFrames;
    private string? _mediaPath;
    private string _mediaKind = "";
    private string? _patternName;
    private bool _videoLoop = true;
    private byte[]? _imagePixels;
    private int _sourceWidth;
    private int _sourceHeight;
    private byte[]? _videoFrame;
    private int _videoWidth;
    private int _videoHeight;
    private PanelRect _layout = new(0, 0, 128, 64);
    private List<CardPlacement> _placements = [];
    private bool _mappingApplied;

    public bool Connected { get; private set; }
    public bool Simulating { get; private set; }
    public string Iface { get; private set; } = "";
    public int Width { get; private set; } = 128;
    public int Height { get; private set; } = 64;
    public int Brightness { get; private set; } = 180;
    public string ColorOrder { get; private set; } = "RGB";
    public int Fps { get; private set; } = 20;
    public PacketRepeat Repeat { get; private set; }
    public string FitMode { get; private set; } = "cover";
    public PanelRect MediaLayout
    {
        get { lock (_gate) return _layout; }
    }
    public bool CanEditLayout
    {
        get { lock (_gate) return _mediaKind is "image" or "video"; }
    }
    public string Source { get; private set; } = "Idle";
    public bool Sending { get; private set; }
    public int FramesSent { get; private set; }
    public int MeasuredFps { get; private set; }
    public int LastSendMs { get; private set; }
    public string LastError { get; private set; } = "";
    public IReadOnlyList<ReceiverInfo> Cards { get; private set; } = [];
    public IReadOnlyList<CardPlacement> Placements
    {
        get { lock (_gate) return _placements.ToArray(); }
    }
    public bool MappingApplied
    {
        get { lock (_gate) return _mappingApplied; }
    }
    public int LastProbePackets { get; private set; }

    public byte[] CopyFrame()
    {
        lock (_gate)
            return (byte[])_frame.Clone();
    }

    public IReadOnlyList<ReceiverInfo> Discover(string iface, bool simulate, int practiceCards = 1)
    {
        IFrameLink link;
        List<ReceiverInfo> cards;
        if (simulate)
        {
            link = new SimulatedLink();
            var count = Math.Clamp(practiceCards, 1, 16);
            cards = Enumerable.Range(0, count)
                .Select(index => new ReceiverInfo(index, 0x05, 10, 16, 128, 64, 0, 0))
                .ToList();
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
            _placements = WallMap.ArrangeRow(WallMap.FromCards(cards)).ToList();
            _mappingApplied = false;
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
                // Firmware 13 and newer, including this card's 17.72, expects
                // the brightness packet and the sync packet twice. Pixel rows
                // stay single: repeating those rows is what made this picture unsteady.
                Repeat = Protocol.RepeatForFirmware(cards.Max(card => card.FirmwareMajor));
            }

            Source = simulate ? "Practice card ready" : cards.Count > 0 ? "Card found" : "No card answered";
            if (!simulate && cards.Count == 0)
                LastError = FrameTransport.NoCardMessage(LastProbePackets, FrameTransport.DescribeLink(iface));
        }

        return cards;
    }

    public void Configure(int? width = null, int? height = null, int? brightness = null, string? colorOrder = null, int? fps = null, PacketRepeat? repeat = null)
    {
        var resized = false;
        var restartVideo = false;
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
            {
                var nextFps = Math.Clamp(fps.Value, 1, 60);
                restartVideo = nextFps != Fps && _mediaKind == "video" && _mediaPath is not null;
                Fps = nextFps;
            }
            if (repeat is not null)
                Repeat = repeat.Value;
            if (restartVideo)
                RestartVideoLocked();
        }

        if (resized)
            RefitMedia();
    }

    public void SetFit(string mode)
    {
        var fit = NormalizeFit(mode);
        lock (_gate)
        {
            FitMode = fit;
            if (_mediaKind is "image" or "video")
                _layout = PanelLayout.Preset(fit, _sourceWidth, _sourceHeight, Width, Height);
        }
        ComposeMedia();
    }

    public void SetCardPosition(int index, int x, int y)
    {
        lock (_gate)
        {
            var slot = _placements.FindIndex(card => card.Index == index);
            if (slot < 0)
                throw new ArgumentException($"Card {index} is not in the discovered chain.");
            _placements[slot] = WallMap.Move(_placements[slot], x, y);
            _mappingApplied = false;
        }
    }

    public void ArrangeCards(string pattern) =>
        ArrangeCards(pattern, pattern == "column" ? 1 : Math.Max(1, Placements.Count));

    public void ArrangeCards(string pattern, int columns)
    {
        lock (_gate)
        {
            var route = pattern switch
            {
                "column" or "top-bottom" => "top-bottom",
                "row" or "left-right" => "left-right",
                "right-left" or "bottom-top" or "snake" or "snake-vertical" => pattern,
                _ => "left-right"
            };
            var across = pattern switch
            {
                "column" => 1,
                "row" => Math.Max(1, _placements.Count),
                _ => columns
            };
            _placements = WallMap.Connect(_placements, across, route).ToList();
            _mappingApplied = false;
        }
    }

    public void ApplyCardMapping()
    {
        List<CardPlacement> placements;
        IFrameLink link;
        bool simulating;
        lock (_gate)
        {
            if (!Connected || _link is null)
                throw new TransportException("Discover the receiving cards before setting their positions.");
            if (_placements.Count == 0)
                throw new TransportException("No receiving card answered, so there is nothing to place.");
            WallMap.EnsureFits(_placements);
            placements = [.. _placements];
            link = _link;
            simulating = Simulating;
        }

        var (wallWidth, wallHeight) = WallMap.Size(placements);
        if (!simulating)
        {
            lock (_sendGate)
            {
                foreach (var card in placements)
                    link.Send(Protocol.LayoutFrame(card.Index, card.Width, card.Height, card.X, card.Y, wallWidth, wallHeight));
            }
        }

        lock (_gate)
        {
            _mappingApplied = true;
            ResizeLocked(wallWidth, wallHeight);
            LastError = "";
        }
        RefitMedia();
    }

    public void SetMediaLayout(PanelRect layout)
    {
        lock (_gate)
        {
            if (_mediaKind is not "image" and not "video")
                return;
            _layout = PanelLayout.Clamp(layout, Width, Height);
        }
        ComposeMedia();
    }

    public void ShowPattern(string name)
    {
        lock (_gate)
        {
            CloseVideoLocked();
            ClearMediaLocked();
            _mediaPath = null;
            _mediaKind = "";
            _patternName = name;
            _layout = new PanelRect(0, 0, Width, Height);
            _frame = Patterns.Render(name, Width, Height);
            Source = $"Pattern · {name}";
        }
        EnsureOutput();
    }

    public void ShowImage(string path, string mode)
    {
        var image = PanelMedia.LoadImage(path);
        lock (_gate)
        {
            CloseVideoLocked();
            _mediaPath = path;
            _mediaKind = "image";
            _patternName = null;
            FitMode = NormalizeFit(mode);
            _imagePixels = image.Data;
            _sourceWidth = image.Width;
            _sourceHeight = image.Height;
            _layout = PanelLayout.Preset(FitMode, _sourceWidth, _sourceHeight, Width, Height);
            _frame = PanelMedia.Compose(_imagePixels, _sourceWidth, _sourceHeight, Width, Height, _layout, FitMode);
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
            _patternName = null;
            _videoLoop = loop;
            FitMode = NormalizeFit(mode);
            _imagePixels = null;
            _video = new VideoDecoder(path, Fps, loop);
            _videoWidth = _video.Width;
            _videoHeight = _video.Height;
            _sourceWidth = _videoWidth;
            _sourceHeight = _videoHeight;
            _videoFrame = null;
            _layout = PanelLayout.Preset(FitMode, _sourceWidth, _sourceHeight, Width, Height);
            // Keep the picture already on the panel until the first video frame is ready.
            // A black frame here is sent as soon as the output loop comes around, and the panel flashes.
            if (_frame.Length != Width * Height * 3)
                _frame = new byte[Width * Height * 3];
            Source = "Video";
            StartVideoReaderLocked();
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
            _placements = [];
            _mappingApplied = false;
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
            if (_mappingApplied)
                SendMappingLocked();
            _loop = Task.Run(() => Run(token), token);
        }
    }

    private void Run(CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        long nextTick = 0;
        while (!token.IsCancellationRequested)
        {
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
                nextTick = clock.ElapsedTicks;
                continue;
            }

            int fps;
            lock (_gate) fps = Fps;
            var interval = Math.Max(1, Stopwatch.Frequency / Math.Max(1, fps));
            nextTick += interval;
            var now = clock.ElapsedTicks;
            if (now > nextTick)
            {
                // The send fell behind. Start the next interval from now so frames do not bunch up.
                nextTick = now;
                continue;
            }

            var remainingMs = (nextTick - now) * 1000.0 / Stopwatch.Frequency;
            if (remainingMs >= 1)
                token.WaitHandle.WaitOne(TimeSpan.FromMilliseconds(remainingMs));
            while (!token.IsCancellationRequested && clock.ElapsedTicks < nextTick)
                Thread.SpinWait(20);
        }
    }

    private void Tick() => SendCurrent();

    private void StartVideoReaderLocked()
    {
        _videoStop = new CancellationTokenSource();
        var token = _videoStop.Token;
        var decoder = _video ?? throw new InvalidOperationException("Video decoder is missing.");
        _videoReader = Task.Run(() => ReadVideo(decoder, token));
    }

    private void ReadVideo(VideoDecoder decoder, CancellationToken token)
    {
        // ffmpeg writes decoded frames as fast as this process reads them.
        // Showing each frame as soon as it arrives races through the clip, so
        // the picture looks like it is on fast forward. Hold each frame for
        // one output interval and the clip keeps its normal duration.
        var clock = Stopwatch.StartNew();
        var shown = 0;
        var fps = Math.Max(1, decoder.FramesPerSecond);

        while (!token.IsCancellationRequested)
        {
            if (shown > 0 && !WaitForVideoFrame(clock, shown, fps, token))
                return;

            byte[]? next;
            try
            {
                next = decoder.Read();
            }
            catch (Exception ex)
            {
                lock (_gate)
                {
                    if (!token.IsCancellationRequested && _video == decoder)
                        LastError = ex.Message;
                }
                return;
            }

            lock (_gate)
            {
                if (token.IsCancellationRequested || _video != decoder)
                    return;
                if (next is null)
                {
                    CloseVideoLocked();
                    Source = "Video ended";
                    return;
                }

                _videoFrame = next;
                _frame = PanelMedia.Compose(next, _videoWidth, _videoHeight, Width, Height, _layout, FitMode);
            }

            shown++;
        }
    }

    private static bool WaitForVideoFrame(Stopwatch clock, int shown, int fps, CancellationToken token)
    {
        var due = shown * Stopwatch.Frequency / (double)fps;
        var now = clock.ElapsedTicks;
        if (now >= due)
            return !token.IsCancellationRequested;

        var remainingMs = (due - now) * 1000.0 / Stopwatch.Frequency;
        if (remainingMs >= 1)
            token.WaitHandle.WaitOne(TimeSpan.FromMilliseconds(remainingMs));
        return !token.IsCancellationRequested;
    }

    private void SendCurrent()
    {
        IFrameLink link;
        byte[] frame;
        int width, height, brightness;
        string order;
        PacketRepeat repeat;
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
            repeat = Repeat;
        }

        var packets = Protocol.BuildFrame(frame, width, height, brightness, order, repeat);
        var started = Stopwatch.GetTimestamp();
        lock (_sendGate)
        {
            link.SendBurst(packets.BeforeSync);

            // The card latches when sync arrives. A sync that follows the last row too
            // closely can land before that row is stored, and the panel then lights only part way.
            // A short pause after sync keeps the next frame from starting while that latch is still happening.
            WaitMicroseconds(2000);
            link.SendBurst(packets.Sync);
            WaitMicroseconds(1000);
        }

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

        var oldWidth = Width;
        var oldHeight = Height;
        Width = width;
        Height = height;
        if (_mediaKind is "image" or "video")
            _layout = PanelLayout.ScaleToPanel(_layout, oldWidth, oldHeight, Width, Height);
        else
            _layout = new PanelRect(0, 0, Width, Height);

        // Build the replacement before the output loop can send this size.
        // A blank buffer here is a black flash on the panel.
        if (_mediaKind == "image" && _imagePixels is not null)
            _frame = PanelMedia.Compose(_imagePixels, _sourceWidth, _sourceHeight, Width, Height, _layout, FitMode);
        else if (_mediaKind == "video" && _videoFrame is not null)
            _frame = PanelMedia.Compose(_videoFrame, _videoWidth, _videoHeight, Width, Height, _layout, FitMode);
        else if (_patternName is not null)
            _frame = Patterns.Render(_patternName, Width, Height);
        else
            _frame = new byte[Width * Height * 3];
        return true;
    }

    private void RefitMedia()
    {
        string kind;
        lock (_gate)
            kind = _mediaKind;
        if (kind is "image" or "video")
            ComposeMedia();
    }

    private void ComposeMedia()
    {
        lock (_gate)
        {
            if (_mediaKind == "image" && _imagePixels is not null)
                _frame = PanelMedia.Compose(_imagePixels, _sourceWidth, _sourceHeight, Width, Height, _layout, FitMode);
            else if (_mediaKind == "video" && _videoFrame is not null)
                _frame = PanelMedia.Compose(_videoFrame, _videoWidth, _videoHeight, Width, Height, _layout, FitMode);
        }
    }

    private void ClearMediaLocked()
    {
        _imagePixels = null;
        _videoFrame = null;
        _sourceWidth = 0;
        _sourceHeight = 0;
        _videoWidth = 0;
        _videoHeight = 0;
    }

    private static string NormalizeFit(string mode) => mode switch
    {
        "cover" => "cover",
        "stretch" => "stretch",
        _ => "contain"
    };

    private void RestartVideoLocked()
    {
        if (_mediaPath is null)
            return;

        CloseVideoLocked();
        _video = new VideoDecoder(_mediaPath, Fps, _videoLoop);
        _videoWidth = _video.Width;
        _videoHeight = _video.Height;
        _sourceWidth = _videoWidth;
        _sourceHeight = _videoHeight;
        StartVideoReaderLocked();
    }

    private void CloseVideoLocked()
    {
        _videoStop?.Cancel();
        _videoStop = null;
        _videoReader = null;
        _video?.Dispose();
        _video = null;
        _videoFrame = null;
    }

    private void SendMappingLocked()
    {
        if (_link is null || Simulating || _placements.Count == 0)
            return;

        var (wallWidth, wallHeight) = WallMap.Size(_placements);
        lock (_sendGate)
        {
            foreach (var card in _placements)
                _link.Send(Protocol.LayoutFrame(card.Index, card.Width, card.Height, card.X, card.Y, wallWidth, wallHeight));
        }
    }

    private void CloseLink()
    {
        lock (_sendGate)
        {
            _link?.Dispose();
            _link = null;
        }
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
