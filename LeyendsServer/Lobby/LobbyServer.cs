using System.Collections.Concurrent;
using MongoDB.Bson;

namespace LeyendsServer;

/// <summary>
/// Login, amigos, grupos, cola y salas.
///
/// Todo el estado vive en un solo hilo: la red y la base de datos no lo tocan, solo encolan trabajo con
/// <see cref="Post"/>. Por eso aquí no hay locks. <see cref="Run"/> vacía esa cola y llama a <see cref="Tick"/>.
/// </summary>
public sealed class LobbyServer : IDisposable
{
    /// <summary>Lo más grande que manda un cliente es usuario + contraseña.</summary>
    public const int MaxClientMessageBytes = 4096;

    private const int MaxCredentialLength = 256;
    private static readonly TimeSpan LoginTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(100);

    private readonly ServerOptions options;
    private readonly ITransport transport;
    private readonly IUserStore store;
    private readonly Authenticator authenticator;
    private readonly TimeProvider time;
    private readonly BlockingCollection<Action> inbox = [];
    private readonly Dictionary<ClientPackets, Action<PlayerSession, Packet>> handlers;

    private readonly PlayerSession?[] slots; // slots[0] no se usa: en el protocolo 0 significa "nadie".
    private readonly Dictionary<int, PlayerSession> byConnection = [];
    private readonly Dictionary<ObjectId, PlayerSession> online = [];
    private readonly List<Group> queue = [];
    private readonly List<Match> matches = [];
    private Task pendingWrites = Task.CompletedTask;

    public RoomManager RoomManager { get; }
    public IEnumerable<PlayerSession> Players => slots.OfType<PlayerSession>();
    public IReadOnlyList<Group> Queue => queue;

    public LobbyServer(ServerOptions options, ITransport transport, IUserStore store, PasswordHasher hasher,
        IGameServerLauncher launcher, Func<int, ITransport> openRoomTransport, TimeProvider? time = null)
    {
        this.options = options;
        this.transport = transport;
        this.store = store;
        this.time = time ?? TimeProvider.System;
        authenticator = new Authenticator(store, hasher);
        slots = new PlayerSession?[options.Lobby.MaxPlayers + 1];
        RoomManager = new RoomManager(options, launcher, openRoomTransport, Post);
        RoomManager.RoomLost += OnRoomLost;

        handlers = new()
        {
            [ClientPackets.queueRequestForRandomMatch] = (p, _) => JoinQueue(p),
            [ClientPackets.test] = (p, _) => SendError(p, ErrorCode.General),
            [ClientPackets.quitQueue] = (p, _) => QuitQueue(p),
            [ClientPackets.groupRequest] = (p, _) => CreateGroup(p),
            [ClientPackets.groupDisolve] = (p, _) => ReturnToMenu(p),
            [ClientPackets.inviteFriendToGroup] = InviteToGroup,
            [ClientPackets.inviteFriendToGroupResponse] = AcceptGroupInvite,
            [ClientPackets.searchFriend] = RequestFriendship,
            [ClientPackets.searchFriendResponse] = AcceptFriendship,
            [ClientPackets.gameCallResponse] = (p, _) => AcceptMatch(p),
        };

        transport.Connected += id => Post(() => OnConnected(id));
        transport.Received += (id, data) => Post(() => OnReceived(id, data));
        transport.Disconnected += id => Post(() => OnDisconnected(id));
    }

    #region Bucle

    /// <summary>Encola trabajo para el hilo del lobby. Se puede llamar desde cualquier hilo.</summary>
    public void Post(Action action) => inbox.Add(action);

    public void Run(CancellationToken stop)
    {
        store.ResetAllStatus().GetAwaiter().GetResult();
        transport.Start();
        var nextTick = time.GetTimestamp();
        while (!stop.IsCancellationRequested)
        {
            var elapsed = time.GetElapsedTime(nextTick);
            if (elapsed >= TimeSpan.Zero)
            {
                Guard(Tick);
                nextTick = time.GetTimestamp() + (long)(TickInterval.TotalSeconds * time.TimestampFrequency);
                continue;
            }
            if (inbox.TryTake(out var action, -elapsed)) Guard(action);
        }
    }

    /// <summary>Ejecuta lo que haya encolado, sin esperar.</summary>
    internal void Pump()
    {
        while (inbox.TryTake(out var action)) Guard(action);
    }

    internal void Tick()
    {
        var now = time.GetUtcNow();
        foreach (var player in Players.Where(p => !p.Authenticated && now - p.ConnectedAt > LoginTimeout).ToList())
            transport.Disconnect(player.ConnectionId);
        foreach (var match in matches.Where(m => now >= m.Deadline).ToList())
            CancelMatch(match, "no aceptaron a tiempo", dropWhoDidNotAccept: true);
        RoomManager.Tick(now);
        while (TryStartMatch(now)) { }
    }

    /// <summary>Un fallo al atender a un cliente no puede parar el servidor.</summary>
    private static void Guard(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Log.Error("Fallo procesando un evento", ex);
        }
    }

    public void Dispose()
    {
        transport.Dispose();
        RoomManager.Dispose();
        try
        {
            pendingWrites.Wait(TimeSpan.FromSeconds(5));
            store.ResetAllStatus().Wait(TimeSpan.FromSeconds(5));
        }
        catch (Exception ex)
        {
            Log.Error("No se pudo guardar el estado al apagar", ex);
        }
    }

    #endregion

    #region Conexión y login

    private void OnConnected(int connectionId)
    {
        int slot = Array.FindIndex(slots, 1, s => s == null);
        if (slot < 0)
        {
            Log.Info("Conexión rechazada: servidor lleno");
            transport.Disconnect(connectionId);
            return;
        }
        var player = new PlayerSession(slot, connectionId, time.GetUtcNow());
        slots[slot] = player;
        byConnection[connectionId] = player;
        Send(player, Messages.Welcome(slot));
    }

    private void OnReceived(int connectionId, byte[] data)
    {
        if (!byConnection.TryGetValue(connectionId, out var player)) return;
        try
        {
            var packet = new Packet(data);
            var id = (ClientPackets)packet.ReadInt();
            if (id == ClientPackets.welcomeReceived) Login(player, packet);
            else if (!player.Authenticated) throw new PacketException($"mensaje {id} sin haber iniciado sesión");
            else if (handlers.TryGetValue(id, out var handler)) handler(player, packet);
            else throw new PacketException($"id de mensaje desconocido {(int)id}");
        }
        catch (PacketException ex)
        {
            // Un cliente legítimo nunca llega aquí.
            Log.Info($"{player} desconectado por paquete inválido: {ex.Message}");
            transport.Disconnect(connectionId);
        }
    }

    private void Login(PlayerSession player, Packet packet)
    {
        int claimedSlot = packet.ReadInt();
        string userName = packet.ReadString();
        string password = packet.ReadString();
        // La identidad es la conexión; el id que manda el cliente solo se comprueba.
        if (claimedSlot != player.Slot) throw new PacketException($"dice ser el slot {claimedSlot}");
        if (player.Authenticated || player.Authenticating) throw new PacketException("inicio de sesión repetido");
        if (userName.Length > MaxCredentialLength || password.Length > MaxCredentialLength)
            throw new PacketException("credenciales demasiado largas");

        player.Authenticating = true;
        _ = Task.Run(async () =>
        {
            User? user = null;
            IReadOnlyList<User> friends = [];
            try
            {
                user = await authenticator.Authenticate(userName, password);
                if (user != null) friends = await store.FindMany(user.user_friends ?? []);
            }
            catch (Exception ex)
            {
                user = null;
                Log.Error("Fallo consultando la cuenta", ex);
            }
            Post(() => FinishLogin(player, user, friends));
        });
    }

    private void FinishLogin(PlayerSession player, User? user, IReadOnlyList<User> friends)
    {
        player.Authenticating = false;
        if (slots[player.Slot] != player) return; // Se fue mientras se comprobaba la contraseña.
        if (user == null || online.ContainsKey(user._id))
        {
            Log.Info($"{player} inicio de sesión rechazado: {(user == null ? "credenciales" : "la cuenta ya está conectada")}");
            Send(player, Messages.AuthFailed());
            transport.Disconnect(player.ConnectionId);
            return;
        }

        player.Authenticated = true;
        player.UserId = user._id;
        player.Nick = user.user_legends_nick ?? user.user_name;
        foreach (var friend in friends) player.Friends[friend._id] = friend.user_legends_nick ?? friend.user_name;
        online[user._id] = player;
        SaveStatus(player, Status.Online);
        Log.Info($"{player} conectado");

        Send(player, Messages.AuthOk(player));
        SendFriendList(player);
        SendToFriends(player, Messages.FriendStatus(player, true));
    }

    private void OnDisconnected(int connectionId)
    {
        if (!byConnection.Remove(connectionId, out var player)) return;
        slots[player.Slot] = null;
        foreach (var other in Players)
        {
            other.GroupInvites.Remove(player);
            other.FriendRequests.Remove(player);
        }
        if (!player.Authenticated) return;

        Log.Info($"{player} desconectado");
        online.Remove(player.UserId);
        SaveStatus(player, Status.Offline);
        SendToFriends(player, Messages.FriendStatus(player, false));
        LeaveGroup(player);
        LeaveRoom(player);
    }

    #endregion

    #region Amigos

    private void RequestFriendship(PlayerSession player, Packet packet)
    {
        string nick = packet.ReadString();
        var target = online.Values.FirstOrDefault(p => p.Nick == nick);
        if (target == null || target == player || target.Room != null)
        {
            SendError(player, ErrorCode.PlayerNotFound);
            return;
        }
        if (player.Friends.ContainsKey(target.UserId))
        {
            SendFriendList(player);
            return;
        }
        if (target.FriendRequests.Add(player)) Send(target, Messages.FriendRequest(player));
    }

    private void AcceptFriendship(PlayerSession player, Packet packet)
    {
        // Solo vale responder a quien realmente la pidió: si no, cualquiera se haría amigo de cualquiera.
        var other = FindPlayer(packet.ReadInt());
        if (other == null || !player.FriendRequests.Remove(other))
        {
            SendError(player, ErrorCode.PlayerNotFound);
            return;
        }
        player.Friends[other.UserId] = other.Nick;
        other.Friends[player.UserId] = player.Nick;
        var (a, b) = (player.UserId, other.UserId);
        Write(() => store.AddFriendship(a, b));
        SendFriendList(player);
        SendFriendList(other);
    }

    #endregion

    #region Grupos

    private void CreateGroup(PlayerSession player)
    {
        LeaveRoom(player); // Si pide grupo es que ya volvió al menú.
        if (player.Group != null)
        {
            SendError(player, ErrorCode.PlayerInGroup);
            return;
        }
        player.Group = new Group(player);
        Send(player, Messages.GroupCreated());
    }

    /// <summary>El cliente lo manda al dejar el grupo y al volver de una partida: queda libre para otra invitación.</summary>
    private void ReturnToMenu(PlayerSession player)
    {
        LeaveGroup(player);
        LeaveRoom(player);
    }

    private void LeaveGroup(PlayerSession player)
    {
        if (player.Group is not { } group) return;
        QuitQueue(player);
        if (group.Leader == player)
        {
            foreach (var member in group.Members) member.Group = null;
            foreach (var other in Players) other.GroupInvites.Remove(player);
            SendTo(group.Members, Messages.GroupDissolved());
            return;
        }
        group.Members.Remove(player);
        player.Group = null;
        var left = Messages.MemberLeft(player, group);
        Send(player, left);
        SendTo(group.Members, left);
    }

    private void InviteToGroup(PlayerSession player, Packet packet)
    {
        var target = FindPlayer(packet.ReadInt());
        if (player.Group?.Leader != player) SendError(player, ErrorCode.NoGroup);
        else if (player.Group.Queued) SendError(player, ErrorCode.PlayerInQueue);
        else if (target == null || target == player || !player.Friends.ContainsKey(target.UserId))
            SendError(player, ErrorCode.PlayerNotFound);
        else if (target.Group != null || target.Room != null) SendError(player, ErrorCode.PlayerInGroup);
        else
        {
            target.GroupInvites.Add(player);
            Send(target, Messages.GroupInvited(player));
        }
    }

    private void AcceptGroupInvite(PlayerSession player, Packet packet)
    {
        var leader = FindPlayer(packet.ReadInt());
        if (leader?.Group == null || leader.Group.Leader != leader || !player.GroupInvites.Contains(leader))
        {
            SendError(player, ErrorCode.GroupDisolved);
            return;
        }
        if (leader.Group.Queued)
        {
            SendError(player, ErrorCode.PlayerInQueue);
            return;
        }
        player.GroupInvites.Remove(leader);
        LeaveRoom(player);
        LeaveGroup(player); // Pudo crear o entrar en otro grupo después de la invitación.
        player.Group = leader.Group;
        leader.Group.Members.Add(player);
        SendTo(leader.Group.Members, Messages.MemberJoined(player, leader.Group));
    }

    #endregion

    #region Cola y partidas

    private void JoinQueue(PlayerSession player)
    {
        if (player.Group is not { } group || group.Leader != player)
        {
            SendError(player, ErrorCode.NoGroup);
            return;
        }
        if (group.Queued) return;
        int size = options.Matchmaking.PlayersPerRoom;
        if (group.Members.Count > size)
        {
            // queueCanceled reactiva el botón de cola en el cliente y muestra el motivo.
            SendTo(group.Members, Messages.QueueCanceled($"El grupo es de {group.Members.Count} y la sala de {size}"));
            return;
        }
        group.Queued = true;
        queue.Add(group);
        SendTo(group.Members, Messages.QueueAccepted());
    }

    private void QuitQueue(PlayerSession player)
    {
        if (player.Group is not { Queued: true } group) return;
        var match = group.Match;
        RemoveFromQueue(group, $"{player.Nick} cancel Queue");
        if (match != null) CancelMatch(match, $"{player} salió", dropWhoDidNotAccept: false);
    }

    private void RemoveFromQueue(Group group, string reason)
    {
        queue.Remove(group);
        group.Queued = false;
        group.Match?.Groups.Remove(group);
        group.Match = null;
        SendTo(group.Members, Messages.QueueCanceled(reason));
    }

    private bool TryStartMatch(DateTimeOffset now)
    {
        if (RoomManager.FindReady() is not { } room) return false;
        var groups = Matchmaker.Pick(queue.Where(g => g.Match == null).ToList(), options.Matchmaking.PlayersPerRoom);
        if (groups == null) return false;

        var match = new Match(room, groups, now.AddSeconds(options.Matchmaking.AcceptSeconds));
        room.State = RoomState.Calling;
        matches.Add(match);
        foreach (var group in groups) group.Match = match;
        SendTo(match.Players, Messages.GameFound());
        Log.Info($"Sala {room.Id}: partida encontrada para {string.Join(", ", match.Players)}");
        return true;
    }

    private void AcceptMatch(PlayerSession player)
    {
        if (player.Group?.Match is not { } match) return;
        match.Accepted.Add(player);
        if (match.Complete) StartGame(match);
    }

    private void StartGame(Match match)
    {
        var room = match.Room;
        var players = match.Players.ToList();
        matches.Remove(match);
        foreach (var group in match.Groups) queue.Remove(group);
        room.State = RoomState.Playing;
        foreach (var player in players)
        {
            player.Group = null; // El grupo se deshace al entrar en partida.
            player.Room = room;
            room.Players.Add(player);
        }
        SendTo(players, Messages.GameCall(room.Port, room.Token));
        Log.Info($"Sala {room.Id}: partida iniciada con {string.Join(", ", players)}");
    }

    /// <summary>Anula la partida y devuelve a la cola, en su mismo puesto, a los grupos que sigan en ella.</summary>
    private void CancelMatch(Match match, string reason, bool dropWhoDidNotAccept)
    {
        Log.Info($"Sala {match.Room.Id}: partida anulada, {reason}");
        matches.Remove(match);
        if (match.Room.State == RoomState.Calling) match.Room.State = RoomState.Ready;
        if (dropWhoDidNotAccept)
            foreach (var group in match.Groups.Where(g => !g.Members.All(match.Accepted.Contains)).ToList())
                RemoveFromQueue(group, "Partida no aceptada");
        foreach (var group in match.Groups)
        {
            group.Match = null;
            SendTo(group.Members, Messages.QueueAccepted());
        }
    }

    private void LeaveRoom(PlayerSession player)
    {
        if (player.Room is not { } room) return;
        player.Room = null;
        room.Players.Remove(player);
        if (room.Players.Count == 0) RoomManager.Finish(room);
    }

    private void OnRoomLost(Room room)
    {
        if (matches.FirstOrDefault(m => m.Room == room) is { } match)
            CancelMatch(match, "se perdió el servidor de partida", dropWhoDidNotAccept: false);
        foreach (var player in room.Players) player.Room = null;
    }

    #endregion

    #region Envío y almacenamiento

    private PlayerSession? FindPlayer(int slot) =>
        slot > 0 && slot < slots.Length && slots[slot] is { Authenticated: true } player ? player : null;

    private void Send(PlayerSession player, byte[] message) => transport.Send(player.ConnectionId, message);

    private void SendTo(IEnumerable<PlayerSession> players, byte[] message)
    {
        foreach (var player in players) Send(player, message);
    }

    private void SendError(PlayerSession player, ErrorCode code) => Send(player, Messages.Error(code));

    private void SendFriendList(PlayerSession player) =>
        Send(player, Messages.FriendList(player.Friends
            .Select(f => (f.Key, online.TryGetValue(f.Key, out var friend) ? friend.Slot : 0, f.Value)).ToList()));

    private void SendToFriends(PlayerSession player, byte[] message) =>
        SendTo(online.Values.Where(p => player.Friends.ContainsKey(p.UserId)), message);

    private void SaveStatus(PlayerSession player, Status status)
    {
        var (id, slot) = (player.UserId, status == Status.Offline ? 0 : player.Slot);
        Write(() => store.SetStatus(id, status, slot));
    }

    /// <summary>Escrituras en segundo plano y en orden: un "desconectado" no puede adelantar a un "conectado".</summary>
    private void Write(Func<Task> write)
    {
        pendingWrites = Next(pendingWrites);

        async Task Next(Task previous)
        {
            await previous.ConfigureAwait(false);
            try
            {
                await Task.Run(write);
            }
            catch (Exception ex)
            {
                Log.Error("Fallo guardando en la base de datos", ex);
            }
        }
    }

    #endregion
}
