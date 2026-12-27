namespace LeyendsServer.Tests;

/// <summary>Lobby completo con red, base de datos, reloj y servidores de partida simulados, sin hilos propios.</summary>
internal sealed class LobbyHarness
{
    private readonly Dictionary<int, FakeTransport> roomTransports = [];

    public ServerOptions Options { get; }
    public FakeTransport Transport { get; } = new();
    public InMemoryUserStore Store { get; } = new();
    public FakeTime Time { get; } = new();
    public FakeLauncher Launcher { get; } = new();
    public LobbyServer Server { get; }

    public LobbyHarness(int playersPerRoom = 2, int maxPlayers = 50, int maxRooms = 3, bool manual = false)
    {
        Options = new ServerOptions
        {
            Lobby = { MaxPlayers = maxPlayers },
            Matchmaking = { PlayersPerRoom = playersPerRoom },
            GameServer = { MaxRooms = maxRooms },
        };
        Options.Validate();
        Server = new LobbyServer(Options, Transport, Store, new PasswordHasher(iterations: 1),
            manual ? new ManualGameServerLauncher() : Launcher,
            port => roomTransports[port] = new FakeTransport(), Time);
        Step();
    }

    public Room Room(int id) => Server.RoomManager.Rooms[id - 1];
    public FakeTransport RoomTransport(int id) => roomTransports[Room(id).Port];

    /// <summary>Procesa lo pendiente y da un tick.</summary>
    public void Step()
    {
        Server.Pump();
        Server.Tick();
        Server.Pump();
    }

    public void Advance(double seconds)
    {
        Time.Advance(seconds);
        Step();
    }

    public TestClient Connect()
    {
        int id = Transport.Connect();
        Server.Pump();
        return new TestClient(this, id);
    }

    /// <summary>Crea la cuenta si hace falta y entra con ella.</summary>
    public TestClient Login(string name, string password = "clave")
    {
        if (Store.FindByUserName(name).Result == null) Store.Add(name, password);
        var client = Connect();
        client.SendLogin(name, password);
        client.WaitFor(ServerPackets.auth);
        Assert.True(client.Session.Authenticated);
        client.WaitFor(ServerPackets.friendList);
        return client;
    }

    public void Befriend(TestClient a, TestClient b)
    {
        a.Send(ClientPackets.searchFriend, p => p.Write(b.Name));
        b.Send(ClientPackets.searchFriendResponse, p => p.Write(a.Slot));
        Assert.Contains(b.Session.UserId, a.Session.Friends.Keys);
    }

    /// <summary>Grupo con el primero de líder.</summary>
    public void MakeGroup(params TestClient[] members)
    {
        var leader = members[0];
        leader.Send(ClientPackets.groupRequest);
        foreach (var member in members[1..])
        {
            if (!leader.Session.Friends.ContainsKey(member.Session.UserId)) Befriend(leader, member);
            leader.Send(ClientPackets.inviteFriendToGroup, p => p.Write(member.Slot));
            member.Send(ClientPackets.inviteFriendToGroupResponse, p => p.Write(leader.Slot));
        }
        Assert.All(members, m => Assert.Equal(leader.Session, m.Session.Group?.Leader));
    }

    public TestClient LoginInQueue(string name)
    {
        var client = Login(name);
        MakeGroup(client);
        client.Send(ClientPackets.queueRequestForRandomMatch);
        return client;
    }

    /// <summary>El servidor de partida de la sala se conecta y contesta al saludo.</summary>
    public (int ConnectionId, Packet Welcome) GameServerReady(int roomId)
    {
        var transport = RoomTransport(roomId);
        int id = transport.Connect();
        Step();
        var welcome = new Packet(transport.Sent[id].Single());
        Assert.Equal((int)ToGamePackets.welcome, welcome.ReadInt());
        ReplyWelcome(roomId, id);
        return (id, welcome);
    }

    public void ReplyWelcome(int roomId, int connectionId)
    {
        RoomTransport(roomId).Receive(connectionId, new Packet((int)FromGamePackets.welcomeReceived).Write("ok").ToArray());
        Step();
    }
}

internal sealed class TestClient
{
    private readonly LobbyHarness harness;
    private int read;

    public TestClient(LobbyHarness harness, int connectionId)
    {
        this.harness = harness;
        ConnectionId = connectionId;
        // Se guarda ahora: al desconectarse, el servidor deja de tenerla.
        Session = harness.Server.Players.FirstOrDefault(p => p.ConnectionId == connectionId)!;
    }

    public int ConnectionId { get; }
    public PlayerSession Session { get; }
    public int Slot => Session.Slot;
    public string Name => Session.Nick;
    public bool IsConnected => harness.Transport.Open.Contains(ConnectionId);

    public void Send(ClientPackets id, Action<Packet>? fields = null)
    {
        var packet = new Packet((int)id);
        fields?.Invoke(packet);
        SendRaw(packet.ToArray());
    }

    public void SendRaw(byte[] message)
    {
        harness.Transport.Receive(ConnectionId, message);
        harness.Step();
    }

    public void SendLogin(string name, string password, int? slot = null) =>
        Send(ClientPackets.welcomeReceived, p => p.Write(slot ?? Slot).Write(name).Write(password));

    public void Drop()
    {
        harness.Transport.Disconnect(ConnectionId);
        harness.Step();
    }

    /// <summary>Mensajes recibidos desde la última llamada.</summary>
    public List<ServerPackets> NewMessages()
    {
        var all = harness.Transport.Sent[ConnectionId];
        var ids = all.Skip(read).Select(m => (ServerPackets)new Packet(m).ReadInt()).ToList();
        read = all.Count;
        return ids;
    }

    /// <summary>Último mensaje de ese tipo, con el id ya leído.</summary>
    public Packet Last(ServerPackets id) =>
        TryLast(id) ?? throw new Xunit.Sdk.XunitException($"{Name} no recibió {id}");

    public ErrorCode LastError() => (ErrorCode)Last(ServerPackets.test).ReadInt();

    /// <summary>El login pasa por otro hilo (hash y base de datos): aquí sí hay que esperar.</summary>
    public Packet WaitFor(ServerPackets id)
    {
        Assert.True(SpinWait.SpinUntil(() =>
        {
            harness.Server.Pump();
            return TryLast(id) != null;
        }, TimeSpan.FromSeconds(10)), $"No llegó {id}");
        return Last(id);
    }

    private Packet? TryLast(ServerPackets id)
    {
        foreach (byte[] message in Enumerable.Reverse(harness.Transport.Sent[ConnectionId]))
        {
            var packet = new Packet(message);
            if (packet.ReadInt() == (int)id) return packet;
        }
        return null;
    }
}
