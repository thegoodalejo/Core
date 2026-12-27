using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;

namespace LeyendsServer;

/// <summary>Transporte actual: TCP con cada mensaje precedido por su longitud (int32 little-endian).</summary>
public sealed class TcpTransport : ITransport
{
    private const int HeaderSize = 4;
    private const int MaxQueuedMessages = 1024;
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(2);

    private readonly TcpListener listener;
    private readonly UdpClient? udpSink;
    private readonly int maxMessageBytes;
    private readonly CancellationTokenSource stop = new();
    private readonly ConcurrentDictionary<int, Connection> connections = new();
    private int lastId;

    public event Action<int>? Connected;
    public event Action<int, byte[]>? Received;
    public event Action<int>? Disconnected;

    /// <param name="maxMessageBytes">Tamaño máximo de un mensaje recibido; si se supera, se corta la conexión.</param>
    /// <param name="withUdpSink">
    /// Abre también el puerto UDP y descarta lo que llegue. El cliente manda un datagrama al entrar y, si el puerto
    /// está cerrado, Windows le devuelve un error que lo desconecta del lobby. Se puede quitar cuando el cliente
    /// deje de abrir UDP contra el lobby.
    /// </param>
    public TcpTransport(IPAddress address, int port, int maxMessageBytes, bool withUdpSink = false)
    {
        this.maxMessageBytes = maxMessageBytes;
        listener = new TcpListener(address, port);
        if (withUdpSink) udpSink = new UdpClient(new IPEndPoint(address, port));
    }

    /// <summary>Puerto real; útil cuando se pidió el 0.</summary>
    public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

    public void Start()
    {
        listener.Start();
        _ = AcceptLoop();
        if (udpSink != null) _ = DrainUdp(udpSink);
    }

    public void Send(int connectionId, byte[] message)
    {
        if (!connections.TryGetValue(connectionId, out var connection) || connection.Closing) return;
        byte[] frame = new byte[HeaderSize + message.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, message.Length);
        message.CopyTo(frame, HeaderSize);
        // Cola llena: el otro extremo no lee. Se corta en vez de acumular memoria sin fin.
        if (!connection.Outgoing.Writer.TryWrite(frame)) connection.Abort();
    }

    public void Disconnect(int connectionId)
    {
        if (!connections.TryGetValue(connectionId, out var connection)) return;
        connection.Closing = true;
        connection.Outgoing.Writer.TryComplete();
    }

    public void Dispose()
    {
        if (stop.IsCancellationRequested) return;
        stop.Cancel();
        listener.Stop();
        udpSink?.Dispose();
        foreach (var connection in connections.Values) connection.Abort();
    }

    private async Task AcceptLoop()
    {
        while (!stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(stop.Token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
            {
                return;
            }
            catch (SocketException ex)
            {
                if (stop.IsCancellationRequested) return;
                Log.Error("Error aceptando conexión", ex);
                await Task.Delay(100);
                continue;
            }
            _ = RunConnection(client);
        }
    }

    private async Task RunConnection(TcpClient client)
    {
        int id = Interlocked.Increment(ref lastId);
        using var connection = new Connection(client);
        connections[id] = connection;
        Connected?.Invoke(id);
        try
        {
            client.NoDelay = true;
            client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
            client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 30);
            var stream = client.GetStream();
            var reading = ReadLoop(id, stream, connection.Closed);
            var writing = WriteLoop(connection, stream);
            if (await Task.WhenAny(reading, writing) == reading)
            {
                connection.Outgoing.Writer.TryComplete();
                await Task.WhenAny(writing, Task.Delay(CloseTimeout));
            }
            connection.Abort();
            await Task.WhenAll(reading, writing);
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException
                                       or InvalidOperationException or InvalidDataException)
        {
            if (ex is InvalidDataException) Log.Info($"Conexión {id} cortada: {ex.Message}");
        }
        finally
        {
            connections.TryRemove(id, out _);
            Disconnected?.Invoke(id);
        }
    }

    private async Task ReadLoop(int id, NetworkStream stream, CancellationToken closed)
    {
        byte[] header = new byte[HeaderSize];
        while (true)
        {
            // ReadAtLeast/ReadExactly esperan a tener la cabecera y el cuerpo enteros, lleguen como lleguen los trozos.
            int read = await stream.ReadAtLeastAsync(header, HeaderSize, throwOnEndOfStream: false, closed);
            if (read < HeaderSize) return;
            int length = BinaryPrimitives.ReadInt32LittleEndian(header);
            if (length <= 0 || length > maxMessageBytes)
                throw new InvalidDataException($"longitud de mensaje inválida ({length})");
            byte[] message = new byte[length];
            await stream.ReadExactlyAsync(message, closed);
            Received?.Invoke(id, message);
        }
    }

    private static async Task WriteLoop(Connection connection, NetworkStream stream)
    {
        await foreach (byte[] frame in connection.Outgoing.Reader.ReadAllAsync(connection.Closed))
            await stream.WriteAsync(frame, connection.Closed);
    }

    private static async Task DrainUdp(UdpClient udp)
    {
        while (true)
        {
            try
            {
                await udp.ReceiveAsync();
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (SocketException)
            {
                if (udp.Client == null) return;
            }
        }
    }

    private sealed class Connection(TcpClient client) : IDisposable
    {
        private readonly CancellationTokenSource closed = new();

        public CancellationToken Closed => closed.Token;

        public volatile bool Closing;

        public Channel<byte[]> Outgoing { get; } = Channel.CreateBounded<byte[]>(
            new BoundedChannelOptions(MaxQueuedMessages) { SingleReader = true });

        public void Abort()
        {
            closed.Cancel();
            client.Close();
        }

        // No se libera "closed": Abort puede llegar desde otro hilo justo al terminar.
        public void Dispose() => client.Dispose();
    }
}
