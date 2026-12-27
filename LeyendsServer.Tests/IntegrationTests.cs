using System.Net;
using System.Net.Sockets;

namespace LeyendsServer.Tests;

/// <summary>Servidor completo con TCP real, clientes simulados y servidor de partida simulado.</summary>
public class IntegrationTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    public void Login_grupo_cola_aceptar_y_entrar_a_sala(int players)
    {
        var store = new InMemoryUserStore();
        for (int i = 1; i <= players; i++) store.Add($"p{i}", "clave");
        PlayWholeFlow(players, store);
    }

    [Fact]
    public void El_mismo_recorrido_con_MongoDB_real_y_cuentas_en_texto_plano()
    {
        using var mongo = new MongoFixture();
        for (int i = 1; i <= 3; i++) mongo.InsertLegacyUser($"p{i}", "clave");
        PlayWholeFlow(3, mongo.Store);

        for (int i = 1; i <= 3; i++)
        {
            var raw = mongo.Raw($"p{i}");
            Assert.False(raw.Contains("user_pass"));
            Assert.StartsWith("pbkdf2-sha256$", raw["user_pass_hash"].AsString);
            Assert.Equal((int)Status.Offline, raw["acc_Status"].AsInt32);
        }
    }

    /// <summary>
    /// El primero invita a todos los demás salvo al último, que hace cola solo. Todos aceptan, entran en la sala con
    /// el token, terminan la partida y juegan otra.
    /// </summary>
    private static void PlayWholeFlow(int players, IUserStore store)
    {
        using var host = new Host(players, store);
        using var game = new SimulatedGameServer(host.Options.GameServer.FirstPort);
        var clients = Enumerable.Range(1, players).Select(i => new SimulatedClient(host.LobbyPort, $"p{i}")).ToList();
        var leader = clients[0];
        var solo = clients[^1];

        for (int round = 1; round <= 2; round++)
        {
            leader.Send(ClientPackets.groupRequest);
            leader.ReadUntil(ServerPackets.groupCreated);
            foreach (var member in clients.Skip(1).SkipLast(1))
            {
                if (round == 1)
                {
                    leader.Send(ClientPackets.searchFriend, p => p.Write(member.Name));
                    int requester = member.ReadUntil(ServerPackets.friendRequest).ReadInt();
                    Assert.Equal(leader.Slot, requester);
                    member.Send(ClientPackets.searchFriendResponse, p => p.Write(requester));
                    leader.ReadUntil(ServerPackets.friendList);
                }
                leader.Send(ClientPackets.inviteFriendToGroup, p => p.Write(member.Slot));
                int inviter = member.ReadUntil(ServerPackets.groupInvited).ReadInt();
                member.Send(ClientPackets.inviteFriendToGroupResponse, p => p.Write(inviter));
                leader.ReadUntil(ServerPackets.groupInvitedResponse);
            }
            leader.Send(ClientPackets.queueRequestForRandomMatch);
            solo.Send(ClientPackets.groupRequest);
            solo.Send(ClientPackets.queueRequestForRandomMatch);

            foreach (var client in clients)
            {
                client.ReadUntil(ServerPackets.queueUpdate);
                client.ReadUntil(ServerPackets.gameFound);
                client.Send(ClientPackets.gameCallResponse);
            }
            var arrivals = Task.Run(() => game.ReceivePlayers(players));
            foreach (var client in clients) client.JoinGame();
            Assert.Equal(clients.Select(c => c.Name).Order(), arrivals.GetAwaiter().GetResult().Order());
            foreach (var client in clients) client.LeaveGame();
        }

        foreach (var client in clients) client.Dispose();
        SpinWait.SpinUntil(() => !host.Server.Players.Any(), 5000);
        Assert.Empty(host.Server.Players);
    }

    private sealed class Host : IDisposable
    {
        private readonly CancellationTokenSource stop = new();
        private readonly TcpTransport transport = new(IPAddress.Loopback, 0, LobbyServer.MaxClientMessageBytes);
        private readonly Thread thread;

        public Host(int playersPerRoom, IUserStore store)
        {
            Options = new ServerOptions
            {
                Matchmaking = { PlayersPerRoom = playersPerRoom },
                GameServer = { MaxRooms = 1, FirstPort = FreeRoomPort() },
            };
            Server = new LobbyServer(Options, transport, store, new PasswordHasher(iterations: 1000),
                new ManualGameServerLauncher(), port => new TcpTransport(IPAddress.Loopback, port, 4096));
            thread = new Thread(() => Server.Run(stop.Token));
            thread.Start();
            Assert.True(SpinWait.SpinUntil(() => Server.RoomManager.Rooms[0].State == RoomState.Starting, 10_000));
        }

        public ServerOptions Options { get; }
        public LobbyServer Server { get; }
        public int LobbyPort => transport.Port;

        public void Dispose()
        {
            stop.Cancel();
            thread.Join();
            Server.Dispose();
        }

        /// <summary>Un puerto libre cuyo puerto + 10000 también lo esté.</summary>
        private static int FreeRoomPort()
        {
            while (true)
            {
                int port = Random.Shared.Next(20_000, 30_000);
                try
                {
                    new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true }.Probe();
                    new TcpListener(IPAddress.Loopback, port + GameServerOptions.PlayerPortOffset).Probe();
                    return port;
                }
                catch (SocketException) { }
            }
        }
    }

    private sealed class SimulatedClient : IDisposable
    {
        private readonly Wire lobby;
        private Wire? game;

        public SimulatedClient(int lobbyPort, string name)
        {
            Name = name;
            lobby = Wire.Connect(lobbyPort);
            var welcome = ReadUntil(ServerPackets.welcome);
            welcome.ReadString();
            Slot = welcome.ReadInt();
            Send(ClientPackets.welcomeReceived, p => p.Write(Slot).Write(name).Write("clave"));
            var auth = ReadUntil(ServerPackets.auth);
            auth.ReadString();
            Assert.Equal(name, auth.ReadString());
            Assert.True(auth.ReadBool());
            ReadUntil(ServerPackets.friendList);
        }

        public string Name { get; }
        public int Slot { get; }

        public void Send(ClientPackets id, Action<Packet>? fields = null) => lobby.Send((int)id, fields);
        public Packet ReadUntil(ServerPackets id) => lobby.ReadUntil((int)id);

        public void JoinGame()
        {
            var call = ReadUntil(ServerPackets.gameCall);
            int port = call.ReadInt() + GameServerOptions.PlayerPortOffset;
            string token = call.ReadString();
            game = Wire.Connect(port);
            var welcome = game.ReadUntil(1);
            welcome.ReadString();
            int id = welcome.ReadInt();
            game.Send(1, p => p.Write(id).Write(Name).Write(token));
        }

        public void LeaveGame()
        {
            game!.Dispose();
            Send(ClientPackets.groupDisolve); // Vuelta al menú: libera la sala y permite recibir invitaciones.
        }

        public void Dispose()
        {
            game?.Dispose();
            lobby.Dispose();
        }
    }

    /// <summary>Hace lo que UnityGameServer: se conecta a la sala, recibe token y aforo, y atiende en puerto + 10000.</summary>
    private sealed class SimulatedGameServer : IDisposable
    {
        private readonly Wire lobby;
        private readonly TcpListener listener;
        private readonly Thread greeter;
        private volatile string token = "";
        private volatile int maxPlayers;

        public SimulatedGameServer(int roomPort)
        {
            listener = new TcpListener(IPAddress.Loopback, roomPort + GameServerOptions.PlayerPortOffset);
            listener.Start();
            lobby = Wire.Connect(roomPort, Timeout.Infinite);
            greeter = new Thread(() =>
            {
                while (lobby.Read() is { } welcome) // Uno por partida.
                {
                    welcome.ReadInt();
                    token = welcome.ReadString();
                    welcome.ReadInt();
                    maxPlayers = welcome.ReadInt();
                    lobby.Send((int)FromGamePackets.welcomeReceived, p => p.Write("listo"));
                }
            }) { IsBackground = true };
            greeter.Start();
        }

        public List<string> ReceivePlayers(int count)
        {
            var joined = new List<string>();
            for (int id = 1; id <= count; id++)
            {
                var player = new Wire(listener.AcceptTcpClient());
                player.Send(1, p => p.Write("bienvenido").Write(id));
                var hello = player.ReadUntil(1);
                Assert.Equal(id, hello.ReadInt());
                joined.Add(hello.ReadString());
                Assert.Equal(token, hello.ReadString());
            }
            Assert.Equal(count, maxPlayers);
            return joined;
        }

        public void Dispose()
        {
            lobby.Dispose();
            listener.Stop();
        }
    }
}

file static class ListenerExtensions
{
    public static void Probe(this TcpListener listener)
    {
        listener.Start();
        listener.Stop();
    }
}
