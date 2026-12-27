namespace LeyendsServer;

/// <summary>Comandos de consola del servidor en marcha. Se ejecutan en el hilo del lobby.</summary>
internal static class Commands
{
    public const string Exit = "-exit";

    public static void Execute(string command, LobbyServer server)
    {
        switch (command)
        {
            case "":
                break;
            case "-Players":
                Print(server.Players.Where(p => p.Authenticated).Select(p =>
                    $"{p}{(p.Group == null ? "" : $" grupo de {p.Group.Leader.Nick}")}{(p.Room == null ? "" : $" en sala {p.Room.Id}")}"));
                break;
            case "-Games":
                Print(server.RoomManager.Rooms.Where(r => r.State != RoomState.Free));
                break;
            case "-listQueues":
                Print(server.Queue.Select(Describe));
                break;
            case "-listGroups":
                Print(server.Players.Select(p => p.Group).OfType<Group>().Distinct().Select(Describe));
                break;
            default:
                Console.WriteLine("Comandos: -Players -Games -listGroups -listQueues -exit");
                break;
        }
    }

    private static string Describe(Group group) =>
        $"{string.Join(", ", group.Members)}{(group.Queued ? " (en cola)" : "")}{(group.Match == null ? "" : " (aceptando partida)")}";

    private static void Print(IEnumerable<object> lines)
    {
        var all = lines.ToList();
        foreach (var line in all) Console.WriteLine($"  {line}");
        Console.WriteLine($"Total: {all.Count}");
    }
}
