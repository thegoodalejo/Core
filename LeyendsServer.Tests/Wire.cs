using System.Net;
using System.Net.Sockets;

namespace LeyendsServer.Tests;

/// <summary>Extremo TCP simulado: habla el protocolo en bytes, igual que el cliente de Unity.</summary>
internal class Wire : IDisposable
{
    private readonly TcpClient tcp;
    private readonly NetworkStream stream;

    public Wire(TcpClient tcp, int readTimeoutMs = 15_000)
    {
        this.tcp = tcp;
        stream = tcp.GetStream();
        stream.ReadTimeout = readTimeoutMs;
    }

    public static Wire Connect(int port, int readTimeoutMs = 15_000)
    {
        var tcp = new TcpClient();
        tcp.Connect(IPAddress.Loopback, port);
        return new Wire(tcp, readTimeoutMs);
    }

    public void SendRaw(byte[] bytes) => stream.Write(bytes);

    public void Send(int id, Action<Packet>? fields = null)
    {
        var packet = new Packet(id);
        fields?.Invoke(packet);
        byte[] body = packet.ToArray();
        SendRaw([.. BitConverter.GetBytes(body.Length), .. body]);
    }

    /// <summary>Siguiente mensaje, o null si el otro extremo cerró.</summary>
    public Packet? Read()
    {
        try
        {
            byte[] header = new byte[4];
            if (stream.ReadAtLeast(header, 4, throwOnEndOfStream: false) < 4) return null;
            byte[] body = new byte[BitConverter.ToInt32(header)];
            stream.ReadExactly(body);
            return new Packet(body);
        }
        catch (IOException ex) when (ex.InnerException is SocketException { SocketErrorCode: not SocketError.TimedOut })
        {
            return null;
        }
        catch (ObjectDisposedException)
        {
            return null;
        }
    }

    public Packet ReadUntil(int id)
    {
        while (Read() is { } packet)
            if (packet.ReadInt() == id) return packet;
        throw new Xunit.Sdk.XunitException($"Conexión cerrada esperando el mensaje {id}");
    }

    public void Dispose() => tcp.Dispose();
}
