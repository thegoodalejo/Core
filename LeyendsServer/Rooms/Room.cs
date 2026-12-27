namespace LeyendsServer;

public enum RoomState
{
    /// <summary>Sin servidor de partida.</summary>
    Free,
    /// <summary>Puerto abierto, esperando a que el servidor de partida se conecte.</summary>
    Starting,
    /// <summary>Servidor de partida conectado y sin jugadores.</summary>
    Ready,
    /// <summary>Reservada mientras los jugadores aceptan.</summary>
    Calling,
    /// <summary>Partida en curso.</summary>
    Playing,
}

/// <summary>Una sala: un puerto y el servidor de partida que la atiende. Solo la toca el hilo del lobby.</summary>
public sealed class Room(int id, int port)
{
    public int Id { get; } = id;
    public int Port { get; } = port;
    public RoomState State { get; set; }

    /// <summary>Secreto de la partida: lo reciben el servidor de partida y los jugadores convocados.</summary>
    public string Token { get; set; } = "";
    public HashSet<PlayerSession> Players { get; } = [];

    internal ITransport? Transport { get; set; }
    internal int? ConnectionId { get; set; }
    internal IGameServerProcess? Process { get; set; }
    internal DateTimeOffset StartedAt { get; set; }

    public override string ToString() => $"Sala {Id} puerto {Port} {State} jugadores {Players.Count}";
}
