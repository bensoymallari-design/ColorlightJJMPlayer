using System.Diagnostics;
using ColorlightJJMPlayer.Core;
using Xunit;

namespace ColorlightJJMPlayer.Tests;

public class ProtocolTests
{
    [Theory]
    [InlineData("Ethernet 10-QoS Packet Scheduler-0000")]
    [InlineData("Ethernet 10-WFP Native MAC Layer LightWeight Filter-0000")]
    [InlineData("Local Area Connection* 9")]
    [InlineData("Bluetooth Network Connection")]
    public void HidesWindowsFilterAdapters(string name)
    {
        Assert.True(FrameTransport.IsIgnoredAdapter(name));
    }

    [Theory]
    [InlineData("Ethernet 10")]
    [InlineData("Ethernet")]
    public void KeepsRealEthernetAdapters(string name)
    {
        Assert.False(FrameTransport.IsIgnoredAdapter(name));
    }

    [Fact]
    public void UnknownAdapterSpeedIsIgnored()
    {
        Assert.False(FrameTransport.KnownSpeed(-1));
        Assert.False(FrameTransport.KnownSpeed(4_294_967_295_000_000));
        Assert.True(FrameTransport.KnownSpeed(1_000_000_000));
    }

    [Fact]
    public void NoCardMessageNamesASlowLink()
    {
        var message = FrameTransport.NoCardMessage(0, new LinkStatus(true, true, 100_000_000, "Ethernet 2"));
        Assert.Contains("100 Mb/s", message);
        Assert.Contains("1.0 Gbps", message);
    }

    [Fact]
    public void NoCardMessageNamesADownAdapter()
    {
        var message = FrameTransport.NoCardMessage(0, new LinkStatus(true, false, 0, "Ethernet 2"));
        Assert.Contains("down", message);
        Assert.Contains("5A-75E", message);
    }

    [Fact]
    public void BrightnessFrameLayout()
    {
        var frame = Protocol.BrightnessFrame(40);
        Assert.Equal(77, frame.Length);
        Assert.Equal(Protocol.DstMac, frame[..6]);
        Assert.Equal(Protocol.SrcMac, frame[6..12]);
        Assert.Equal(0x0A, frame[12]);
        Assert.Equal(new byte[] { 40, 40, 40, 0xFF }, frame[13..17]);
    }

    [Fact]
    public void SyncFrameLayout()
    {
        var frame = Protocol.SyncFrame(200);
        Assert.Equal(112, frame.Length);
        Assert.Equal(0x01, frame[12]);
        Assert.Equal(0x07, frame[13]);
        Assert.Equal(200, frame[35]);
        Assert.Equal(0x05, frame[36]);
        Assert.Equal(new byte[] { 200, 200, 200 }, frame[38..41]);
    }

    [Fact]
    public void LayoutFramePlacesOneCardOnTheWall()
    {
        var frame = Protocol.LayoutFrame(1, 192, 512, 192, 0, 384, 512);
        Assert.Equal(112, frame.Length);
        Assert.Equal(Protocol.DstMac, frame[..6]);
        Assert.Equal(Protocol.SrcMac, frame[6..12]);
        Assert.Equal(0x02, frame[12]);
        Assert.Equal(0x00, frame[13]);
        Assert.Equal(new byte[] { 0x00, 0x01 }, frame[14..16]);
        Assert.Equal(new byte[] { 0x00, 192 }, frame[20..22]);
        Assert.Equal(new byte[] { 0x02, 0x00 }, frame[22..24]);
        Assert.Equal(new byte[] { 0x00, 192 }, frame[26..28]);
        Assert.Equal(new byte[] { 0x00, 0x00 }, frame[28..30]);
        Assert.Equal(new byte[] { 0x01, 0x80 }, frame[30..32]);
        Assert.Equal(new byte[] { 0x02, 0x00 }, frame[32..34]);
    }

    [Fact]
    public void WallSizeFollowsCardPositions()
    {
        var cards = WallMap.ArrangeRow(
        [
            new CardPlacement(0, 192, 512, 0, 0),
            new CardPlacement(1, 192, 512, 0, 0)
        ]);
        Assert.Equal(192, cards[1].X);
        Assert.Equal((384, 512), WallMap.Size(cards));

        var stacked = WallMap.ArrangeColumn(cards);
        Assert.Equal(512, stacked[1].Y);
        Assert.Equal((192, 1024), WallMap.Size(stacked));

        var moved = WallMap.Move(cards[1], 192, 64);
        Assert.Equal((384, 576), WallMap.Size([cards[0], moved]));
    }

    [Fact]
    public void SnakeConnectionWalksBackOnTheNextRow()
    {
        CardPlacement[] cards =
        [
            new(0, 128, 64, 0, 0),
            new(1, 128, 64, 0, 0),
            new(2, 128, 64, 0, 0),
            new(3, 128, 64, 0, 0)
        ];

        var snake = WallMap.Connect(cards, 2, "snake");
        Assert.Equal((0, 0), (snake[0].X, snake[0].Y));
        Assert.Equal((128, 0), (snake[1].X, snake[1].Y));
        Assert.Equal((128, 64), (snake[2].X, snake[2].Y));
        Assert.Equal((0, 64), (snake[3].X, snake[3].Y));

        var vertical = WallMap.Connect(cards, 2, "snake-vertical");
        Assert.Equal((0, 0), (vertical[0].X, vertical[0].Y));
        Assert.Equal((0, 64), (vertical[1].X, vertical[1].Y));
        Assert.Equal((128, 64), (vertical[2].X, vertical[2].Y));
        Assert.Equal((128, 0), (vertical[3].X, vertical[3].Y));

        var reverse = WallMap.Connect(cards, 2, "right-left");
        Assert.Equal((128, 0), (reverse[0].X, reverse[0].Y));
        Assert.Equal((0, 0), (reverse[1].X, reverse[1].Y));
    }

    [Fact]
    public void PracticeWallAppliesSnakePositions()
    {
        using var engine = new PlayerEngine();
        engine.Discover("", simulate: true, practiceCards: 4);
        engine.ArrangeCards("snake", 2);
        engine.ApplyCardMapping();
        Assert.Equal(256, engine.Width);
        Assert.Equal(128, engine.Height);
        Assert.Equal(128, engine.Placements[2].X);
        Assert.Equal(64, engine.Placements[2].Y);
        Assert.Equal(0, engine.Placements[3].X);
        engine.StopOutput();
    }

    [Fact]
    public void ApplyingCardPositionsSizesThePracticePanel()
    {
        using var engine = new PlayerEngine();
        engine.Discover("", simulate: true);
        engine.SetCardPosition(0, 8, 4);
        engine.ApplyCardMapping();
        Assert.True(engine.MappingApplied);
        Assert.Equal(136, engine.Width);
        Assert.Equal(68, engine.Height);
        engine.ArrangeCards("row");
        Assert.False(engine.MappingApplied);
        Assert.Equal(0, engine.Placements[0].X);
        engine.StopOutput();
    }

    [Fact]
    public void ResizeKeepsTheCurrentPattern()
    {
        using var engine = new PlayerEngine();
        engine.Discover("", simulate: true);
        engine.ShowPattern("red");
        engine.Configure(width: 136, height: 68);
        var frame = engine.CopyFrame();
        Assert.Equal(136 * 68 * 3, frame.Length);
        Assert.Equal(255, frame[0]);
        Assert.Equal(0, frame[1]);
        Assert.Equal(0, frame[2]);
        engine.StopOutput();
    }

    [Fact]
    public void DiscoverSetsCardIndex()
    {
        var frame = Protocol.DiscoverFrame(3);
        Assert.Equal(284, frame.Length);
        Assert.Equal(0x07, frame[12]);
        Assert.Equal(3, frame[16]);
    }

    [Fact]
    public void PixelRowSplitsAndOrdersColor()
    {
        var pixels = Enumerable.Repeat(new byte[] { 10, 20, 30 }, 500).SelectMany(value => value).ToArray();
        var frames = Protocol.PixelFrames(4, pixels, "BGR");
        Assert.Equal(2, frames.Count);
        Assert.Equal(0x55, frames[0][12]);
        Assert.Equal(new byte[] { 0, 4, 0, 0, 0x01, 0xF1, 0x08, 0x88 }, frames[0][13..21]);
        Assert.Equal(new byte[] { 30, 20, 10 }, frames[0][21..24]);
        Assert.Equal(new byte[] { 0, 3 }, frames[1][17..19]);
        Assert.Equal(60, frames[1].Length);
    }

    [Fact]
    public void LandscapeImageCoversATallPanel()
    {
        var source = new byte[640 * 360 * 3];
        for (var i = 0; i < source.Length; i += 3)
        {
            source[i] = 200;
            source[i + 1] = 40;
            source[i + 2] = 10;
        }

        var contain = PanelMedia.Fit(source, 640, 360, 192, 512, "contain");
        Assert.Equal(192 * 512 * 3, contain.Length);
        Assert.Equal(0, contain[0]);
        var middle = ((256 * 192) + 96) * 3;
        Assert.Equal(200, contain[middle]);

        var cover = PanelMedia.Fit(source, 640, 360, 192, 512, "cover");
        Assert.Equal(200, cover[0]);
        Assert.Equal(200, cover[cover.Length - 3]);

        var stretch = PanelMedia.Fit(source, 640, 360, 192, 512, "stretch");
        Assert.Equal(200, stretch[0]);
        Assert.Equal(200, stretch[stretch.Length - 3]);
    }

    [Fact]
    public void ContainPresetCentersAWidePictureOnATallPanel()
    {
        var layout = PanelLayout.Preset("contain", 640, 360, 192, 512);
        Assert.Equal(192, layout.Width);
        Assert.Equal(108, layout.Height);
        Assert.Equal(0, layout.X);
        Assert.Equal(202, layout.Y);
    }

    [Fact]
    public void MoveSnapsToThePanelEdgeAndCenter()
    {
        var nearLeft = PanelLayout.SnapMove(new PanelRect(3, 20, 40, 20), 128, 64, 4);
        Assert.Equal(0, nearLeft.Rect.X);
        Assert.Contains(nearLeft.Guides, guide => guide.Vertical && guide.Position == 0);

        var nearCenter = PanelLayout.SnapMove(new PanelRect(42, 22, 40, 20), 128, 64, 4);
        Assert.Equal(44, nearCenter.Rect.X);
        Assert.Contains(nearCenter.Guides, guide => guide.Vertical && guide.Position == 64);
    }

    [Fact]
    public void ResizeSnapsTheMovingEdgeToThePanel()
    {
        var snapped = PanelLayout.SnapResize(new PanelRect(10, 8, 114, 40), ResizeHandle.East, 128, 64, 5);
        Assert.Equal(128, snapped.Rect.Right);
        Assert.Contains(snapped.Guides, guide => guide.Vertical && guide.Position == 128);
    }

    [Fact]
    public void ComposePlacesThePictureInsideTheLayoutBox()
    {
        var source = new byte[8 * 8 * 3];
        for (var i = 0; i < source.Length; i += 3)
        {
            source[i] = 20;
            source[i + 1] = 180;
            source[i + 2] = 40;
        }

        var frame = PanelMedia.Compose(source, 8, 8, 32, 16, new PanelRect(4, 2, 8, 6), "stretch");
        Assert.Equal(0, frame[0]);
        var inside = ((2 * 32) + 4) * 3;
        Assert.Equal(20, frame[inside]);
        Assert.Equal(180, frame[inside + 1]);
        var outside = ((2 * 32) + 12) * 3;
        Assert.Equal(0, frame[outside]);
    }

    [Fact]
    public void MovingAnImageUpdatesThePanelFrame()
    {
        var path = Path.Combine(Path.GetTempPath(), $"panel-layout-{Guid.NewGuid():N}.bmp");
        WriteSolidBmp(path, 16, 16, 30, 160, 220);
        try
        {
            using var engine = new PlayerEngine();
            engine.Discover("", simulate: true);
            engine.ShowImage(path, "stretch");
            engine.SetMediaLayout(new PanelRect(8, 4, 20, 12));
            var frame = engine.CopyFrame();
            Assert.Equal(new PanelRect(8, 4, 20, 12), engine.MediaLayout);
            Assert.Equal(0, frame[0]);
            var inside = ((4 * engine.Width) + 8) * 3;
            Assert.Equal(30, frame[inside]);
            Assert.Equal(160, frame[inside + 1]);
            Assert.Equal(220, frame[inside + 2]);
            engine.StopOutput();
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ResizeKeepsTheImageOnThePanel()
    {
        var path = Path.Combine(Path.GetTempPath(), $"panel-resize-{Guid.NewGuid():N}.bmp");
        WriteSolidBmp(path, 16, 16, 30, 160, 220);
        try
        {
            using var engine = new PlayerEngine();
            engine.Discover("", simulate: true);
            engine.ShowImage(path, "stretch");
            engine.Configure(width: 64, height: 32);
            var frame = engine.CopyFrame();
            Assert.Equal(64 * 32 * 3, frame.Length);
            Assert.Equal(30, frame[0]);
            Assert.Equal(160, frame[1]);
            Assert.Equal(220, frame[2]);
            engine.StopOutput();
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void LoopingVideoKeepsSendingLitFrames()
    {
        if (!PanelMedia.FfmpegAvailable())
            return;

        var path = Path.Combine(Path.GetTempPath(), $"panel-video-{Guid.NewGuid():N}.mp4");
        using (var ffmpeg = Process.Start(new ProcessStartInfo
        {
            FileName = "ffmpeg",
            Arguments = $"-y -f lavfi -i color=c=0x1E78D2:s=64x32:rate=10 -t 1 -pix_fmt yuv420p \"{path}\"",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        }))
        {
            ffmpeg!.WaitForExit(10000);
            Assert.Equal(0, ffmpeg.ExitCode);
        }

        try
        {
            using var engine = new PlayerEngine();
            engine.Discover("", simulate: true);
            engine.Configure(fps: 20, repeat: PacketRepeat.Off);
            engine.ShowPattern("red");
            engine.ShowVideo(path, loop: true, mode: "stretch");
            Thread.Sleep(700);
            Assert.Equal("Video", engine.Source);
            Assert.True(engine.FramesSent > 5);
            var frame = engine.CopyFrame();
            Assert.Contains(frame, value => value != 0);
            engine.StopOutput();
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void RefreshCanBeSetToSixty()
    {
        using var engine = new PlayerEngine();
        engine.Configure(fps: 60);
        Assert.Equal(60, engine.Fps);
        engine.Configure(fps: 90);
        Assert.Equal(60, engine.Fps);
    }

    [Fact]
    public void ChangingRefreshRestartsAnOpenVideo()
    {
        if (!PanelMedia.FfmpegAvailable())
            return;

        var path = Path.Combine(Path.GetTempPath(), $"panel-video-60-{Guid.NewGuid():N}.mp4");
        using (var ffmpeg = Process.Start(new ProcessStartInfo
        {
            FileName = "ffmpeg",
            Arguments = $"-y -f lavfi -i color=c=red:s=64x32:rate=60 -t 2 -pix_fmt yuv420p \"{path}\"",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        }))
        {
            ffmpeg!.WaitForExit(10000);
            Assert.Equal(0, ffmpeg.ExitCode);
        }

        try
        {
            using var engine = new PlayerEngine();
            engine.Discover("", simulate: true);
            engine.Configure(fps: 20);
            engine.ShowVideo(path, loop: true, mode: "stretch");
            var readyBy = DateTime.UtcNow.AddSeconds(2);
            while (engine.Source != "Video" && DateTime.UtcNow < readyBy)
                Thread.Sleep(20);
            engine.Configure(fps: 60);
            Thread.Sleep(400);
            Assert.Equal(60, engine.Fps);
            Assert.Equal("Video", engine.Source);
            Assert.Contains(engine.CopyFrame(), value => value != 0);
            engine.StopOutput();
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void VideoKeepsItsNormalDuration()
    {
        if (!PanelMedia.FfmpegAvailable())
            return;

        var path = Path.Combine(Path.GetTempPath(), $"panel-video-speed-{Guid.NewGuid():N}.mp4");
        using (var ffmpeg = Process.Start(new ProcessStartInfo
        {
            FileName = "ffmpeg",
            Arguments = $"-y -f lavfi -i color=c=red:s=64x32:rate=10:d=1 -f lavfi -i color=c=blue:s=64x32:rate=10:d=1 -filter_complex concat=n=2:v=1:a=0 -pix_fmt yuv420p \"{path}\"",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        }))
        {
            ffmpeg!.WaitForExit(10000);
            Assert.Equal(0, ffmpeg.ExitCode);
        }

        try
        {
            using var engine = new PlayerEngine();
            engine.Discover("", simulate: true);
            engine.Configure(fps: 10, repeat: PacketRepeat.Off);
            engine.ShowVideo(path, loop: false, mode: "stretch");

            var readyBy = DateTime.UtcNow.AddSeconds(2);
            while (engine.CopyFrame().All(value => value == 0) && DateTime.UtcNow < readyBy)
                Thread.Sleep(20);

            Thread.Sleep(400);
            Assert.Equal("Video", engine.Source);
            var early = engine.CopyFrame();
            Assert.True(early[0] > early[2], "The first second of the clip should still be red.");

            Thread.Sleep(1000);
            Assert.Equal("Video", engine.Source);
            var later = engine.CopyFrame();
            Assert.True(later[2] > later[0], "The second second of the clip should be blue.");

            Thread.Sleep(1200);
            Assert.Equal("Video ended", engine.Source);
            engine.StopOutput();
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void SameSizeConfigureKeepsTheCurrentPicture()
    {
        using var engine = new PlayerEngine();
        engine.Discover("", simulate: true);
        engine.ShowPattern("red");
        var before = engine.CopyFrame();
        engine.Configure(width: engine.Width, height: engine.Height, brightness: 90);
        Assert.Equal(before, engine.CopyFrame());
        engine.StopOutput();
    }

    [Fact]
    public void FrameRepeatsRowsAndKeepsSyncLast()
    {
        var pixels = new byte[4 * 2 * 3];
        var plain = Protocol.BuildFrame(pixels, 4, 2, 40, "RGB", PacketRepeat.Off);
        Assert.Equal(3, plain.BeforeSync.Count);
        Assert.Single(plain.Sync);
        Assert.Equal(0x0A, plain.BeforeSync[0][12]);
        Assert.Equal(0x55, plain.BeforeSync[1][12]);
        Assert.Equal(0, plain.BeforeSync[1][14]);
        Assert.Equal(1, plain.BeforeSync[2][14]);
        Assert.Equal(0x01, plain.Sync[0][12]);

        var latched = Protocol.BuildFrame(pixels, 4, 2, 40, "RGB", PacketRepeat.Sync);
        Assert.Equal(4, latched.BeforeSync.Count);
        Assert.Equal(2, latched.Sync.Count);
        Assert.Equal(0x0A, latched.BeforeSync[0][12]);
        Assert.Equal(latched.BeforeSync[0], latched.BeforeSync[1]);
        Assert.Equal(0x55, latched.BeforeSync[2][12]);
        Assert.Equal(0x55, latched.BeforeSync[3][12]);
        Assert.Equal(latched.Sync[0], latched.Sync[1]);

        var repeated = Protocol.BuildFrame(pixels, 4, 2, 40, "RGB", PacketRepeat.All);
        Assert.Equal(6, repeated.BeforeSync.Count);
        Assert.Equal(2, repeated.Sync.Count);
        Assert.Equal(repeated.BeforeSync[2], repeated.BeforeSync[3]);
        Assert.Equal(repeated.Sync[0], repeated.Sync[1]);
    }

    [Fact]
    public void NewerFirmwareRepeatsSyncWithoutRepeatingRows()
    {
        Assert.Equal(PacketRepeat.Off, Protocol.RepeatForFirmware(10));
        Assert.Equal(PacketRepeat.Sync, Protocol.RepeatForFirmware(13));
        Assert.Equal(PacketRepeat.Sync, Protocol.RepeatForFirmware(17));

        using var engine = new PlayerEngine();
        engine.Discover("", simulate: true);
        Assert.Equal(PacketRepeat.Off, engine.Repeat);
    }

    [Fact]
    public void ParseDiscoveryResponse()
    {
        var frame = new byte[1070];
        Array.Fill(frame, (byte)0xFF, 0, 6);
        Protocol.DstMac.CopyTo(frame, 6);
        frame[12] = 0x08;
        frame[13] = 0x05;
        frame[15] = 10;
        frame[16] = 16;
        frame[13 + 22] = 128;
        frame[13 + 24] = 64;
        frame[13 + 85] = 2;
        var info = Protocol.ParseResponse(frame, 0);
        Assert.NotNull(info);
        Assert.Equal(2, info.Index);
        Assert.Equal(128, info.Width);
        Assert.Equal(64, info.Height);
        Assert.Equal("10.16", info.Firmware);
    }

    private static void WriteSolidBmp(string path, int width, int height, byte r, byte g, byte b)
    {
        var stride = (width * 3 + 3) & ~3;
        var pixels = stride * height;
        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream);
        writer.Write((byte)'B');
        writer.Write((byte)'M');
        writer.Write(54 + pixels);
        writer.Write(0);
        writer.Write(54);
        writer.Write(40);
        writer.Write(width);
        writer.Write(height);
        writer.Write((short)1);
        writer.Write((short)24);
        writer.Write(0);
        writer.Write(pixels);
        writer.Write(0);
        writer.Write(0);
        writer.Write(0);
        writer.Write(0);
        var row = new byte[stride];
        for (var x = 0; x < width; x++)
        {
            row[x * 3] = b;
            row[x * 3 + 1] = g;
            row[x * 3 + 2] = r;
        }
        for (var y = 0; y < height; y++)
            writer.Write(row);
    }
}
