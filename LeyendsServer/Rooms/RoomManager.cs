using System.Security.Cryptography;

namespace LeyendsServer;

/// <summary>
/// Mantiene siempre una sala con servidor de partida listo y recicla las que terminan.
/// Todos sus métodos se llaman desde el hilo del lobby.
/// </summary>
public sealed class RoomManager : IDisposable
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(10);

    private readonly int playersPerRoom;
    private readonly TimeSpan startTimeout;
    private readonly IGameServerLauncher launcher;
    private readonly Func<int, ITransport> openTransport;
    private readonly Action<Action> post;
    private DateTimeOffset nextLaunch = DateTimeOffset.MinValue;

    public IReadOnlyList<Room> Rooms { get; }

    /// <summary>La sala perdió su servidor de partida. Room.Players y el estado anterior aún están intactos.</summary>
    public event Action<Room>? RoomLost;

    /// <param name="openTransport">Crea el transporte que escucha en un puerto de sala.</param>
    /// <param name="post">Encola trabajo en el hilo del lobby.</param>
    public RoomManager(ServerOptions options, IGameServerLauncher launcher, Func<int, ITransport> openTransport, Action<Action> post)
    {
        playersPerRoom = options.Matchmaking.PlayersPerRoom;
        startTimeout = TimeSpan.FromSeconds(options.GameServer.StartTimeoutSeconds);
        this.launcher = launcher;
        this.openTransport = openTransport;
        this.post = post;
        Rooms = Enumerable.Range(0, options.GameServer.MaxRooms)
            .Select(i => new Room(i + 1, options.GameServer.FirstPort + i)).ToList();
    }

    public void Tick(DateTimeOffset now)
    {
        foreach (var room in Rooms.Where(r => r.State == RoomState.Starting && r.Process != null).ToList())
        {
            if (room.Process!.HasExited) Fail(room, now, "el servidor de partida se cerró antes de conectarse");
            else if (now - room.StartedAt > startTimeout) Fail(room, now, "el servidor de partida no se conectó a tiempo");
        }

        if (now < nextLaunch) return;
        // A mano se escucha en todos los puertos: no se sabe a cuál se conectará el que abra el dueño.
        // Con lanzador basta con tener una sala de reserva.
        if (launcher.Manual)
            foreach (var room in Rooms.Where(r => r.State == RoomState.Free)) Open(room, now);
        else if (!Rooms.Any(r => r.State is RoomState.Starting or RoomState.Ready) &&
                 Rooms.FirstOrDefault(r => r.State == RoomState.Free) is { } free)
            Open(free, now);
    }

    public Room? FindReady() => Rooms.FirstOrDefault(r => r.State == RoomState.Ready);

    /// <summary>Los jugadores se han ido: la sala vuelve a quedar disponible.</summary>
    public void Finish(Room room)
    {
        Log.Info($"Sala {room.Id}: partida terminada");
        if (launcher.Manual) Greet(room); // El proceso es del dueño: se reutiliza con un token nuevo.
        else Close(room);
    }

    public void Dispose()
    {
        foreach (var room in Rooms) Close(room);
    }

    private void Open(Room room, DateTimeOffset now)
    {
        try
        {
            var transport = openTransport(room.Port);
            room.Transport = transport;
            transport.Connected += id => post(() => OnConnected(room, transport, id));
            transport.Received += (id, data) => post(() => OnReceived(room, transport, id, data));
            transport.Disconnected += id => post(() => OnDisconnected(room, transport, id));
            transport.Start(); // Primero escuchar y después lanzar: el servidor de partida solo intenta conectarse una vez.
            room.StartedAt = now;
            room.State = RoomState.Starting;
            if (!launcher.Manual) room.Process = launcher.Launch(room.Port, playersPerRoom);
            Log.Info($"Sala {room.Id}: esperando servidor de partida en el puerto {room.Port}");
        }
        catch (Exception ex)
        {
            Log.Error($"Sala {room.Id}: no se pudo abrir (se reintenta en {RetryDelay.TotalSeconds:0} s)", ex);
            Close(room);
            nextLaunch = now + RetryDelay;
        }
    }

    private void Fail(Room room, DateTimeOffset now, string reason)
    {
        Log.Info($"Sala {room.Id}: {reason}; se reintenta en {RetryDelay.TotalSeconds:0} s");
        Close(room);
        nextLaunch = now + RetryDelay;
    }

    private static void Close(Room room)
    {
        room.Process?.Dispose();
        room.Process = null;
        room.Transport?.Dispose();
        room.Transport = null;
        room.ConnectionId = null;
        room.Token = "";
        room.Players.Clear();
        room.State = RoomState.Free;
    }

    // En los tres manejadores: si el transporte ya no es el de la sala, es un evento atrasado de una partida anterior.

    private void OnConnected(Room room, ITransport transport, int id)
    {
        if (room.Transport != transport) return;
        if (room.ConnectionId != null)
        {
            transport.Disconnect(id); // La sala ya tiene su servidor de partida.
            return;
        }
        room.ConnectionId = id;
        Greet(room);
    }

    /// <summary>Entrega al servidor de partida los datos de la próxima partida; cuando conteste, la sala estará lista.</summary>
    private void Greet(Room room)
    {
        room.Players.Clear();
        room.State = RoomState.Starting;
        room.Token = RandomNumberGenerator.GetHexString(32, lowercase: true);
        room.Transport!.Send(room.ConnectionId!.Value, Messages.RoomWelcome(room.Token, room.Id, playersPerRoom));
    }

    private static void OnReceived(Room room, ITransport transport, int id, byte[] data)
    {
        if (room.Transport != transport || room.ConnectionId != id) return;
        var packet = new Packet(data);
        if (packet.ReadInt() != (int)FromGamePackets.welcomeReceived || room.State != RoomState.Starting) return;
        room.State = RoomState.Ready;
        Log.Info($"Sala {room.Id}: servidor de partida listo");
    }

    private void OnDisconnected(Room room, ITransport transport, int id)
    {
        if (room.Transport != transport || room.ConnectionId != id) return;
        Log.Info($"Sala {room.Id}: servidor de partida desconectado");
        RoomLost?.Invoke(room);
        Close(room);
    }
}
