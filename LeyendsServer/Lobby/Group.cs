namespace LeyendsServer;

/// <summary>Jugadores que entran juntos a la cola. Se identifica por su líder.</summary>
public sealed class Group(PlayerSession leader)
{
    public PlayerSession Leader { get; } = leader;
    public List<PlayerSession> Members { get; } = [leader];

    public bool Queued { get; set; }

    /// <summary>Partida que está esperando que acepten, o null.</summary>
    public Match? Match { get; set; }
}

/// <summary>Partida encontrada, pendiente de que todos acepten.</summary>
public sealed class Match(Room room, List<Group> groups, DateTimeOffset deadline)
{
    public Room Room { get; } = room;
    public List<Group> Groups { get; } = groups;
    public DateTimeOffset Deadline { get; } = deadline;
    public HashSet<PlayerSession> Accepted { get; } = [];

    public IEnumerable<PlayerSession> Players => Groups.SelectMany(g => g.Members);
    public bool Complete => Players.All(Accepted.Contains);
}
