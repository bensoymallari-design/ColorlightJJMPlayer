namespace ColorlightJJMPlayer.Core;

public sealed record ReceiverInfo(
    int Index,
    int Model,
    int FirmwareMajor,
    int FirmwareMinor,
    int Width,
    int Height,
    uint Packets,
    uint UptimeMs)
{
    public string Firmware => $"{FirmwareMajor}.{FirmwareMinor}";

    public string Label
    {
        get
        {
            var family = Model == 0x05 ? "5A" : $"0x{Model:X2}";
            return $"Card {Index} · {family} · firmware {Firmware} · {Width}×{Height}";
        }
    }
}

public sealed record FramePackets(IReadOnlyList<byte[]> BeforeSync, IReadOnlyList<byte[]> Sync);

/// <summary>
/// Firmware 13 and newer expects the brightness packet and the sync packet twice.
/// Repeating every pixel row as well is a separate choice. This 5A card holds
/// the picture with those rows sent once.
/// </summary>
public enum PacketRepeat
{
    Off,
    Sync,
    All
}

public static class Protocol
{
    public static readonly byte[] DstMac = [0x11, 0x22, 0x33, 0x44, 0x55, 0x66];
    public static readonly byte[] SrcMac = [0x22, 0x22, 0x33, 0x44, 0x55, 0x66];
    public static readonly string[] ColorOrders = ["RGB", "BGR", "GRB", "RBG", "GBR", "BRG"];

    public const byte TypeSync = 0x01;
    public const byte TypeLayout = 0x02;
    public const byte TypeDiscover = 0x07;
    public const byte TypeResponse = 0x08;
    public const byte TypeBrightness = 0x0A;
    public const byte TypePixel = 0x55;
    public const int MaxPixelsPerPacket = 497;
    public const int MinFrameSize = 60;

    public static byte[] BrightnessFrame(int level)
    {
        var value = ClampByte(level);
        var frame = Blank(77, TypeBrightness);
        frame[13] = value;
        frame[14] = value;
        frame[15] = value;
        frame[16] = 0xFF;
        return frame;
    }

    public static byte[] SyncFrame(int level)
    {
        var value = ClampByte(level);
        var frame = Blank(112, TypeSync);
        frame[13] = 0x07;
        frame[35] = value;
        frame[36] = 0x05;
        frame[38] = value;
        frame[39] = value;
        frame[40] = value;
        return frame;
    }

    public static byte[] DiscoverFrame(int cardIndex)
    {
        var frame = Blank(284, TypeDiscover);
        frame[16] = (byte)(cardIndex & 0xFF);
        return frame;
    }

    /// <summary>
    /// Tells one receiving card its size and where that card sits on the wall.
    /// Every card hears the same pixel rows and keeps only its own rectangle.
    /// </summary>
    public static byte[] LayoutFrame(int cardIndex, int width, int height, int x, int y, int wallWidth, int wallHeight)
    {
        var frame = Blank(112, TypeLayout);
        WriteUInt16(frame, 14, cardIndex);
        WriteUInt16(frame, 20, width);
        WriteUInt16(frame, 22, height);
        WriteUInt16(frame, 26, x);
        WriteUInt16(frame, 28, y);
        WriteUInt16(frame, 30, wallWidth);
        WriteUInt16(frame, 32, wallHeight);
        return frame;
    }

    /// <summary>
    /// Packets for one picture. Rows go out first. The card latches on the sync
    /// packets, so those stay separate and are sent only after the rows have left.
    /// </summary>
    public static FramePackets BuildFrame(ReadOnlySpan<byte> rgb, int width, int height, int brightness, string colorOrder, PacketRepeat repeat)
    {
        if (width < 1 || height < 1 || rgb.Length < width * height * 3)
            throw new ArgumentException("Frame pixels do not match the panel size.");

        var rowRepeats = repeat == PacketRepeat.All ? 2 : 1;
        var latchRepeats = repeat == PacketRepeat.Off ? 1 : 2;
        var beforeSync = new List<byte[]>();
        var bright = BrightnessFrame(brightness);
        for (var i = 0; i < latchRepeats; i++)
            beforeSync.Add(bright);

        var rowBytes = width * 3;
        for (var row = 0; row < height; row++)
        {
            foreach (var packet in PixelFrames(row, rgb.Slice(row * rowBytes, rowBytes), colorOrder))
            {
                for (var i = 0; i < rowRepeats; i++)
                    beforeSync.Add(packet);
            }
        }

        var sync = SyncFrame(brightness);
        var syncPackets = new List<byte[]>(latchRepeats);
        for (var i = 0; i < latchRepeats; i++)
            syncPackets.Add(sync);
        return new FramePackets(beforeSync, syncPackets);
    }

    public static PacketRepeat RepeatForFirmware(int firmwareMajor) =>
        firmwareMajor >= 13 ? PacketRepeat.Sync : PacketRepeat.Off;

    public static List<byte[]> PixelFrames(int row, ReadOnlySpan<byte> pixels, string colorOrder)
    {
        if (pixels.Length % 3 != 0)
            throw new ArgumentException("Pixel row must be RGB triples.");

        var ordered = ReorderRow(pixels, colorOrder);
        var width = ordered.Length / 3;
        var frames = new List<byte[]>();
        var offset = 0;
        while (offset < width)
        {
            var count = Math.Min(MaxPixelsPerPacket, width - offset);
            var frame = Blank(21 + count * 3, TypePixel);
            frame[13] = (byte)((row >> 8) & 0xFF);
            frame[14] = (byte)(row & 0xFF);
            frame[15] = (byte)((offset >> 8) & 0xFF);
            frame[16] = (byte)(offset & 0xFF);
            frame[17] = (byte)((count >> 8) & 0xFF);
            frame[18] = (byte)(count & 0xFF);
            frame[19] = 0x08;
            frame[20] = 0x88;
            ordered.AsSpan(offset * 3, count * 3).CopyTo(frame.AsSpan(21));
            frames.Add(frame);
            offset += count;
        }

        return frames;
    }

    public static ReceiverInfo? ParseResponse(ReadOnlySpan<byte> frame, int fallbackIndex)
    {
        if (frame.Length < 13 + 50)
            return null;
        if (!frame.Slice(6, 6).SequenceEqual(DstMac) || frame[12] != TypeResponse)
            return null;

        var data = frame[13..];
        var width = (data[21] << 8) | data[22];
        var height = (data[23] << 8) | data[24];
        var index = data.Length > 85 ? data[85] : fallbackIndex;
        uint packets = data.Length >= 42 ? ReadUInt32(data, 38) : 0;
        uint uptime = data.Length >= 50 ? ReadUInt32(data, 46) : 0;
        return new ReceiverInfo(index, data[0], data[2], data[3], width, height, packets, uptime);
    }

    public static byte[] ReorderRow(ReadOnlySpan<byte> pixels, string colorOrder)
    {
        var order = colorOrder.ToUpperInvariant();
        if (Array.IndexOf(ColorOrders, order) < 0)
            throw new ArgumentException($"Unsupported color order: {colorOrder}");
        if (order == "RGB")
            return pixels.ToArray();

        var map = order.Select(ch => ch switch { 'R' => 0, 'G' => 1, 'B' => 2, _ => 0 }).ToArray();
        var output = new byte[pixels.Length];
        for (var i = 0; i < pixels.Length; i += 3)
        {
            output[i] = pixels[i + map[0]];
            output[i + 1] = pixels[i + map[1]];
            output[i + 2] = pixels[i + map[2]];
        }

        return output;
    }

    private static byte[] Blank(int size, byte packetType)
    {
        var frame = new byte[Math.Max(size, MinFrameSize)];
        DstMac.CopyTo(frame, 0);
        SrcMac.CopyTo(frame, 6);
        frame[12] = packetType;
        return frame;
    }

    private static byte ClampByte(int value) => (byte)Math.Clamp(value, 0, 255);

    private static uint ReadUInt32(ReadOnlySpan<byte> data, int offset) =>
        (uint)((data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3]);

    private static void WriteUInt16(byte[] frame, int offset, int value)
    {
        var clamped = Math.Clamp(value, 0, 65535);
        frame[offset] = (byte)((clamped >> 8) & 0xFF);
        frame[offset + 1] = (byte)(clamped & 0xFF);
    }
}
