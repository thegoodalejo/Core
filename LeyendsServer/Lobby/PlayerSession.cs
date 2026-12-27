using MongoDB.Bson;

namespace LeyendsServer;

/// <summary>Un cliente conectado. Solo la toca el hilo del lobby.</summary>
public sealed class PlayerSession(int slot, int connectionId, DateTimeOffset connectedAt)
{
    /// <summary>Id público del jugador en el protocolo (1..MaxPlayers). Se reutiliza al desconectarse.</summary>
    public int Slot { get; } = slot;
    public int ConnectionId { get; } = connectionId;
    public DateTimeOffset ConnectedAt { get; } = connectedAt;

    public ObjectId UserId { get; set; }
    public string Nick { get; set; } = "";
    public bool Authenticating { get; set; }
    public bool Authenticated { get; set; }
    public Dictionary<ObjectId, string> Friends { get; } = [];

    /// <summary>Quién le ha invitado a su grupo y quién le ha pedido amistad. Sin esto, la respuesta no vale.</summary>
    public HashSet<PlayerSession> GroupInvites { get; } = [];
    public HashSet<PlayerSession> FriendRequests { get; } = [];

    public Group? Group { get; set; }

    /// <summary>Sala en la que está jugando, o null si está en el menú.</summary>
    public Room? Room { get; set; }

    public override string ToString() => Authenticated ? $"{Nick} [{Slot}]" : $"(sin sesión) [{Slot}]";
}
