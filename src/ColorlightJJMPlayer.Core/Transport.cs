using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace ColorlightJJMPlayer.Core;

public sealed class TransportException : Exception
{
    public TransportException(string message) : base(message) { }
    public TransportException(string message, Exception inner) : base(message, inner) { }
}

public sealed record InterfaceInfo(string Name, string Label, bool Up, bool Wired);

public interface IFrameLink : IDisposable
{
    void Send(byte[] frame);
    byte[]? Receive(TimeSpan timeout);
}

public static class FrameTransport
{
    public static string PrivilegeHint()
    {
        if (OperatingSystem.IsWindows())
            return "Windows needs Npcap from https://npcap.com with WinPcap compatibility enabled. Start this app as Administrator.";
        if (OperatingSystem.IsLinux())
            return "Linux needs permission to send raw Ethernet frames. Start the app with sudo.";
        if (OperatingSystem.IsMacOS())
            return "macOS needs access to /dev/bpf. Start the app with sudo.";
        return "This operating system cannot open a raw Ethernet socket.";
    }

    public static IReadOnlyList<InterfaceInfo> ListInterfaces()
    {
        var found = new List<InterfaceInfo>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                continue;
            var name = OperatingSystem.IsWindows()
                ? (nic.Id.StartsWith("\\Device\\NPF_", StringComparison.OrdinalIgnoreCase) ? nic.Id : "\\Device\\NPF_" + nic.Id)
                : nic.Name;
            if (name.StartsWith("docker", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("veth", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("br-", StringComparison.OrdinalIgnoreCase))
                continue;

            var wired = nic.NetworkInterfaceType is NetworkInterfaceType.Ethernet
                or NetworkInterfaceType.GigabitEthernet
                or NetworkInterfaceType.FastEthernetT
                or NetworkInterfaceType.FastEthernetFx;
            var up = nic.OperationalStatus == OperationalStatus.Up;
            var kind = wired ? "Ethernet" : nic.NetworkInterfaceType.ToString();
            var label = OperatingSystem.IsWindows()
                ? $"{nic.Name} · {kind} · {(up ? "up" : "down")}"
                : $"{nic.Name} · {kind} · {(up ? "up" : "down")}";
            found.Add(new InterfaceInfo(name, label, up, wired));
        }

        return found
            .OrderByDescending(item => item.Wired)
            .ThenByDescending(item => item.Up)
            .ThenBy(item => item.Label)
            .ToList();
    }

    public static IFrameLink Open(string iface)
    {
        if (OperatingSystem.IsLinux())
            return new LinuxLink(iface);
        if (OperatingSystem.IsWindows())
            return new WindowsLink(iface);
        if (OperatingSystem.IsMacOS())
            return new MacLink(iface);
        throw new TransportException(PrivilegeHint());
    }
}

internal sealed class SimulatedLink : IFrameLink
{
    public void Send(byte[] frame) { }
    public byte[]? Receive(TimeSpan timeout)
    {
        Thread.Sleep(TimeSpan.FromMilliseconds(Math.Min(10, timeout.TotalMilliseconds)));
        return null;
    }
    public void Dispose() { }
}

internal sealed class LinuxLink : IFrameLink
{
    private readonly int _fd;

    public LinuxLink(string iface)
    {
        _fd = Libc.socket(Libc.AfPacket, Libc.SockRaw, Libc.Htons(Libc.EthPAll));
        if (_fd < 0)
            throw new TransportException(FrameTransport.PrivilegeHint());

        var index = Libc.if_nametoindex(iface);
        if (index == 0)
        {
            Dispose();
            throw new TransportException($"Could not find Ethernet port {iface}.");
        }

        var address = new SockAddrLl
        {
            Family = Libc.AfPacket,
            Protocol = Libc.Htons(Libc.EthPAll),
            IfIndex = (int)index
        };
        if (Libc.bind(_fd, ref address, Marshal.SizeOf<SockAddrLl>()) < 0)
        {
            Dispose();
            throw new TransportException($"Could not open {iface}. {FrameTransport.PrivilegeHint()}");
        }
    }

    public void Send(byte[] frame)
    {
        if (Libc.send(_fd, frame, frame.Length, 0) < 0)
            throw new TransportException("Failed to send an Ethernet frame.");
    }

    public byte[]? Receive(TimeSpan timeout)
    {
        var poll = new PollFd { Fd = _fd, Events = Libc.PollIn };
        var ready = Libc.poll(ref poll, 1, (int)Math.Max(1, timeout.TotalMilliseconds));
        if (ready <= 0)
            return null;
        var buffer = new byte[2048];
        var read = Libc.recv(_fd, buffer, buffer.Length, 0);
        if (read <= 0)
            return null;
        var frame = new byte[(int)read];
        Buffer.BlockCopy(buffer, 0, frame, 0, frame.Length);
        return frame;
    }

    public void Dispose()
    {
        if (_fd >= 0)
            Libc.close(_fd);
    }
}

internal sealed class MacLink : IFrameLink
{
    private const uint BiocSetIf = 0x8020426C;
    private const uint BiocHdrCmplt = 0x80044275;
    private const uint BiocImmediate = 0x80044270;
    private readonly int _fd;

    public MacLink(string iface)
    {
        var fd = -1;
        for (var i = 0; i < 256; i++)
        {
            fd = Libc.open($"/dev/bpf{i}", Libc.ORdwr);
            if (fd >= 0)
                break;
        }
        if (fd < 0)
            throw new TransportException(FrameTransport.PrivilegeHint());
        _fd = fd;

        var ifreq = new byte[32];
        var name = System.Text.Encoding.ASCII.GetBytes(iface);
        Array.Copy(name, ifreq, Math.Min(15, name.Length));
        if (Libc.ioctlPtr(_fd, BiocSetIf, ifreq) < 0)
        {
            Dispose();
            throw new TransportException($"Could not bind BPF to {iface}.");
        }
        var one = 1;
        Libc.ioctlInt(_fd, BiocHdrCmplt, ref one);
        Libc.ioctlInt(_fd, BiocImmediate, ref one);
    }

    public void Send(byte[] frame)
    {
        if (Libc.write(_fd, frame, frame.Length) < 0)
            throw new TransportException("Failed to send an Ethernet frame.");
    }

    public byte[]? Receive(TimeSpan timeout)
    {
        var poll = new PollFd { Fd = _fd, Events = Libc.PollIn };
        if (Libc.poll(ref poll, 1, (int)Math.Max(1, timeout.TotalMilliseconds)) <= 0)
            return null;
        var blob = new byte[4096];
        var read = Libc.read(_fd, blob, blob.Length);
        if (read < 18)
            return null;
        var caplen = BitConverter.ToInt32(blob, 8);
        var hdrlen = BitConverter.ToUInt16(blob, 16);
        if (hdrlen + caplen > read)
            return null;
        var frame = new byte[caplen];
        Buffer.BlockCopy(blob, hdrlen, frame, 0, caplen);
        return frame;
    }

    public void Dispose()
    {
        if (_fd >= 0)
            Libc.close(_fd);
    }
}

internal sealed class WindowsLink : IFrameLink
{
    private readonly IntPtr _handle;

    public WindowsLink(string iface)
    {
        try
        {
            var error = new byte[256];
            _handle = Npcap.pcap_open_live(iface, 2048, 1, 50, error);
            if (_handle == IntPtr.Zero)
            {
                var detail = System.Text.Encoding.ASCII.GetString(error).TrimEnd('\0');
                throw new TransportException($"Could not open the Ethernet port. {detail} {FrameTransport.PrivilegeHint()}");
            }
        }
        catch (DllNotFoundException ex)
        {
            throw new TransportException(FrameTransport.PrivilegeHint(), ex);
        }
    }

    public void Send(byte[] frame)
    {
        if (Npcap.pcap_sendpacket(_handle, frame, frame.Length) != 0)
            throw new TransportException("Npcap failed to send a frame.");
    }

    public byte[]? Receive(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var result = Npcap.pcap_next_ex(_handle, out var header, out var data);
            if (result == 1 && header != IntPtr.Zero && data != IntPtr.Zero)
            {
                var capture = Marshal.PtrToStructure<PcapPkthdr>(header);
                var frame = new byte[capture.CapLen];
                Marshal.Copy(data, frame, 0, frame.Length);
                return frame;
            }
            if (result < 0)
                return null;
            Thread.Sleep(5);
        }
        return null;
    }

    public void Dispose()
    {
        if (_handle != IntPtr.Zero)
            Npcap.pcap_close(_handle);
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct SockAddrLl
{
    public ushort Family;
    public ushort Protocol;
    public int IfIndex;
    public ushort Hatype;
    public byte PktType;
    public byte Halen;
    public ulong Addr;
}

[StructLayout(LayoutKind.Sequential)]
internal struct PollFd
{
    public int Fd;
    public short Events;
    public short Revents;
}

[StructLayout(LayoutKind.Sequential)]
internal struct TimeVal
{
    public long Seconds;
    public long Microseconds;
}

[StructLayout(LayoutKind.Sequential)]
internal struct PcapPkthdr
{
    public TimeVal Timestamp;
    public uint CapLen;
    public uint Len;
}

internal static class Libc
{
    public const int AfPacket = 17;
    public const int SockRaw = 3;
    public const int EthPAll = 0x0003;
    public const short PollIn = 0x0001;
    public const int ORdwr = 2;

    public static ushort Htons(int value) => (ushort)(((value & 0xFF) << 8) | ((value >> 8) & 0xFF));

    [DllImport("libc", SetLastError = true)]
    public static extern int socket(int domain, int type, int protocol);

    [DllImport("libc", SetLastError = true)]
    public static extern uint if_nametoindex(string name);

    [DllImport("libc", SetLastError = true)]
    public static extern int bind(int sockfd, ref SockAddrLl addr, int addrlen);

    [DllImport("libc", SetLastError = true)]
    public static extern nint send(int sockfd, byte[] buf, int len, int flags);

    [DllImport("libc", SetLastError = true)]
    public static extern nint recv(int sockfd, byte[] buf, int len, int flags);

    [DllImport("libc", SetLastError = true)]
    public static extern int poll(ref PollFd fds, uint nfds, int timeout);

    [DllImport("libc", SetLastError = true)]
    public static extern int close(int fd);

    [DllImport("libc", SetLastError = true)]
    public static extern int open(string path, int flags);

    [DllImport("libc", SetLastError = true)]
    public static extern nint read(int fd, byte[] buf, int count);

    [DllImport("libc", SetLastError = true)]
    public static extern nint write(int fd, byte[] buf, int count);

    [DllImport("libc", SetLastError = true, EntryPoint = "ioctl")]
    public static extern int ioctlPtr(int fd, uint request, byte[] arg);

    [DllImport("libc", SetLastError = true, EntryPoint = "ioctl")]
    public static extern int ioctlInt(int fd, uint request, ref int arg);
}

internal static class Npcap
{
    [DllImport("wpcap.dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    public static extern IntPtr pcap_open_live(string device, int snaplen, int promisc, int toMs, byte[] errbuf);

    [DllImport("wpcap.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern int pcap_sendpacket(IntPtr handle, byte[] buf, int size);

    [DllImport("wpcap.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern int pcap_next_ex(IntPtr handle, out IntPtr header, out IntPtr data);

    [DllImport("wpcap.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern void pcap_close(IntPtr handle);
}
