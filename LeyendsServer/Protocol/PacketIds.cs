namespace LeyendsServer;

// Estos números son el protocolo. Deben coincidir con:
//  - GameClient/Assets/Scripts/LoginManager/LoginPackets.cs (cliente <-> LeyendsServer)
//  - UnityGameServer/Assets/Scripts/Packet.cs               (partida <-> LeyendsServer)
// ProtocolContractTests lo comprueba.

/// <summary>LeyendsServer -> cliente.</summary>
public enum ServerPackets
{
    welcome = 1,
    test,
    auth,
    queueUpdate,
    gameFound,
    groupCreated,
    groupDisolved,
    friendList,
    groupInvited,
    groupInvitedResponse,
    updateFriendStatus,
    updateGroupStatus,
    queueCanceled,
    friendRequest,
    gameCall,
    baseMap,
}

/// <summary>Cliente -> LeyendsServer.</summary>
public enum ClientPackets
{
    welcomeReceived = 1,
    queueRequestForRandomMatch,
    test,
    quitQueue,
    groupRequest,
    groupDisolve,
    inviteFriendToGroup,
    inviteFriendToGroupResponse,
    searchFriend,
    searchFriendResponse,
    gameCallResponse,
}

/// <summary>Servidor de partida -> LeyendsServer.</summary>
public enum FromGamePackets
{
    welcomeReceived = 1,
}

/// <summary>LeyendsServer -> servidor de partida.</summary>
public enum ToGamePackets
{
    welcome = 1,
    baseMap,
}

/// <summary>Códigos que el cliente traduce a texto. No añadir sin añadirlo también en UIPrincipalPanel.</summary>
public enum ErrorCode
{
    General = 1,
    NoGroup,
    GroupDisolved,
    PlayerInGroup,
    PlayerInQueue,
    PlayerNotFound,
}
