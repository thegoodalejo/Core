using System.Net;
using Microsoft.Extensions.Configuration;

namespace LeyendsServer;

/// <summary>
/// Configuración del servidor. Orden de prioridad (gana el último): appsettings.json,
/// appsettings.Local.json (ignorado por git) y variables de entorno con prefijo CORE_
/// (por ejemplo CORE_Mongo__ConnectionString).
/// </summary>
public sealed class ServerOptions
{
    public const string EnvironmentPrefix = "CORE_";

    public LobbyOptions Lobby { get; set; } = new();
    public MatchmakingOptions Matchmaking { get; set; } = new();
    public GameServerOptions GameServer { get; set; } = new();
    public MongoOptions Mongo { get; set; } = new();

    public static ServerOptions Load(string basePath)
    {
        var options = new ServerOptions();
        new ConfigurationBuilder()
            .SetBasePath(basePath)
            .AddJsonFile("appsettings.json", optional: true)
            .AddJsonFile("appsettings.Local.json", optional: true)
            .AddEnvironmentVariables(EnvironmentPrefix)
            .Build()
            .Bind(options);
        options.Validate();
        return options;
    }

    public void Validate()
    {
        Check(IPAddress.TryParse(Lobby.BindAddress, out _), "Lobby:BindAddress no es una IP válida");
        Check(Lobby.Port is >= 0 and <= 65535, "Lobby:Port fuera de rango");
        Check(Lobby.MaxPlayers > 0, "Lobby:MaxPlayers debe ser mayor que 0");
        Check(Matchmaking.PlayersPerRoom > 0 && Matchmaking.PlayersPerRoom <= Lobby.MaxPlayers,
            "Matchmaking:PlayersPerRoom debe estar entre 1 y Lobby:MaxPlayers");
        Check(Matchmaking.AcceptSeconds > 0, "Matchmaking:AcceptSeconds debe ser mayor que 0");
        Check(GameServer.MaxRooms > 0, "GameServer:MaxRooms debe ser mayor que 0");
        Check(GameServer.StartTimeoutSeconds > 0, "GameServer:StartTimeoutSeconds debe ser mayor que 0");
        // El servidor de partida atiende a los jugadores en (puerto de sala + 10000).
        Check(GameServer.FirstPort > 0 &&
              GameServer.FirstPort + GameServer.MaxRooms - 1 + GameServerOptions.PlayerPortOffset <= 65535,
            "GameServer:FirstPort fuera de rango (los jugadores entran por el puerto de sala + 10000)");
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException("Configuración inválida: " + message);
    }
}

public sealed class LobbyOptions
{
    public string BindAddress { get; set; } = "0.0.0.0";
    public int Port { get; set; } = 26940;
    public int MaxPlayers { get; set; } = 50;
}

public sealed class MatchmakingOptions
{
    public int PlayersPerRoom { get; set; } = 2;
    public int AcceptSeconds { get; set; } = 10;
}

public sealed class GameServerOptions
{
    /// <summary>Lo que suma UnityGameServer al puerto de sala para atender a los jugadores.</summary>
    public const int PlayerPortOffset = 10000;

    /// <summary>Ruta del ejecutable de UnityGameServer. Vacío = modo manual: se lanza a mano (p. ej. desde el editor).</summary>
    public string ExecutablePath { get; set; } = "";
    public int FirstPort { get; set; } = 4501;
    public int MaxRooms { get; set; } = 10;
    public int StartTimeoutSeconds { get; set; } = 60;
}

public sealed class MongoOptions
{
    public string ConnectionString { get; set; } = "mongodb://127.0.0.1:27017";
    public string Database { get; set; } = "LeyendsDb";
    public string UsersCollection { get; set; } = "Users";
}
