using MongoDB.Bson;

namespace LeyendsServer;

/// <summary>Construye los mensajes que salen del servidor. Es la referencia del orden de los campos.</summary>
internal static class Messages
{
    // ---- LeyendsServer -> cliente ----

    public static byte[] Welcome(int slot) =>
        New(ServerPackets.welcome).Write("Welcome to Auth Server").Write(slot).ToArray();

    public static byte[] Error(ErrorCode code) =>
        New(ServerPackets.test).Write((int)code).ToArray();

    public static byte[] AuthOk(PlayerSession player) =>
        New(ServerPackets.auth).Write(player.UserId.ToString()).Write(player.Nick).Write(true).ToArray();

    public static byte[] AuthFailed() =>
        New(ServerPackets.auth).Write(ObjectId.Empty.ToString()).Write("Null").Write(false).ToArray();

    public static byte[] QueueAccepted() =>
        New(ServerPackets.queueUpdate).ToArray();

    public static byte[] GameFound() =>
        New(ServerPackets.gameFound).Write("Game finded").ToArray();

    public static byte[] GroupCreated() =>
        New(ServerPackets.groupCreated).ToArray();

    public static byte[] GroupDissolved() =>
        New(ServerPackets.groupDisolved).Write((int)ErrorCode.GroupDisolved).ToArray();

    /// <param name="friends">Id de cuenta, slot (0 = desconectado) y nick.</param>
    public static byte[] FriendList(IReadOnlyCollection<(ObjectId Id, int Slot, string Nick)> friends)
    {
        var packet = New(ServerPackets.friendList).Write(friends.Count);
        foreach (var (id, slot, nick) in friends) packet.Write(id.ToString()).Write(slot).Write(nick);
        return packet.ToArray();
    }

    public static byte[] GroupInvited(PlayerSession from) =>
        New(ServerPackets.groupInvited).Write(from.Slot).Write($"{from.Nick} grouop request").ToArray();

    public static byte[] MemberJoined(PlayerSession who, Group group) =>
        Members(New(ServerPackets.groupInvitedResponse).Write(who.Slot), group).ToArray();

    public static byte[] FriendStatus(PlayerSession who, bool online) =>
        New(ServerPackets.updateFriendStatus).Write(who.UserId.ToString()).Write(who.Slot).Write(online).ToArray();

    public static byte[] MemberLeft(PlayerSession who, Group group) =>
        Members(New(ServerPackets.updateGroupStatus).Write(who.Slot), group).ToArray();

    public static byte[] QueueCanceled(string reason) =>
        New(ServerPackets.queueCanceled).Write(reason).ToArray();

    public static byte[] FriendRequest(PlayerSession from) =>
        New(ServerPackets.friendRequest).Write(from.Slot).Write($"{from.Nick} friend request").ToArray();

    /// <param name="roomPort">El cliente se conecta a este puerto + 10000.</param>
    /// <param name="token">Lo presenta el cliente al servidor de partida. Un cliente antiguo ignora este campo.</param>
    public static byte[] GameCall(int roomPort, string token) =>
        New(ServerPackets.gameCall).Write(roomPort).Write(token).ToArray();

    // ---- LeyendsServer -> servidor de partida ----

    /// <param name="maxPlayers">Un servidor de partida antiguo ignora este campo.</param>
    public static byte[] RoomWelcome(string token, int roomId, int maxPlayers) =>
        new Packet((int)ToGamePackets.welcome).Write(token).Write(roomId).Write(maxPlayers).ToArray();

    private static Packet New(ServerPackets id) => new((int)id);

    private static Packet Members(Packet packet, Group group)
    {
        packet.Write(group.Members.Count);
        foreach (var member in group.Members) packet.Write(member.Slot).Write(member.Nick);
        return packet;
    }
}
