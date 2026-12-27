using System.Net;
using System.Runtime.InteropServices;
using LeyendsServer;
using MongoDB.Bson;
using MongoDB.Driver;

ServerOptions options;
MongoUserStore store;
try
{
    options = ServerOptions.Load(AppContext.BaseDirectory);
    store = new MongoUserStore(options.Mongo);
}
catch (InvalidOperationException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
catch (MongoConfigurationException)
{
    // El mensaje original incluye la cadena de conexión, que puede llevar la contraseña.
    Console.Error.WriteLine("Configuración inválida: Mongo:ConnectionString no es una cadena de conexión válida");
    return 1;
}

var hasher = new PasswordHasher();

if (args is ["create-user", var userName, var nick])
    return await CreateUser(userName, nick);
if (args.Length > 0)
{
    Console.Error.WriteLine("Uso: LeyendsServer                               arranca el servidor");
    Console.Error.WriteLine("     LeyendsServer create-user <usuario> <nick>  crea una cuenta (pide la contraseña)");
    return 1;
}

IGameServerLauncher launcher;
if (options.GameServer.ExecutablePath == "")
{
    launcher = new ManualGameServerLauncher();
    Log.Info("GameServer:ExecutablePath vacío: modo manual. Abre UnityGameServer a mano; se conectará al puerto " +
             options.GameServer.FirstPort);
}
else
{
    launcher = new ProcessGameServerLauncher(options.GameServer.ExecutablePath);
}

using var stop = new CancellationTokenSource();
using var onInterrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, RequestStop);
using var onTerminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, RequestStop);

try
{
    using var transport = new TcpTransport(IPAddress.Parse(options.Lobby.BindAddress), options.Lobby.Port,
        LobbyServer.MaxClientMessageBytes, withUdpSink: true);
    // Los servidores de partida corren en esta misma máquina: sus puertos no se exponen a la red.
    using var server = new LobbyServer(options, transport, store, hasher, launcher,
        port => new TcpTransport(IPAddress.Loopback, port, LobbyServer.MaxClientMessageBytes));

    new Thread(() => ReadCommands(server)) { IsBackground = true, Name = "consola" }.Start();
    Log.Info($"Servidor escuchando en {options.Lobby.BindAddress}:{options.Lobby.Port}, " +
             $"{options.Matchmaking.PlayersPerRoom} jugadores por sala");
    server.Run(stop.Token);
    Log.Info("Apagando");
    return 0;
}
catch (Exception ex)
{
    Log.Error("El servidor no pudo arrancar o se detuvo", ex);
    return 1;
}

void RequestStop(PosixSignalContext context)
{
    context.Cancel = true; // Apagado ordenado en vez de cortar el proceso.
    stop.Cancel();
}

void ReadCommands(LobbyServer server)
{
    // ReadLine devuelve null cuando no hay consola (servicio, contenedor, CI): se deja de leer y ya.
    while (Console.ReadLine() is { } line)
    {
        string command = line.Trim();
        if (command == Commands.Exit)
        {
            stop.Cancel();
            return;
        }
        server.Post(() => Commands.Execute(command, server));
    }
}

async Task<int> CreateUser(string userName, string nick)
{
    Console.Write("Contraseña: ");
    string password = ReadPassword();
    if (password.Length == 0)
    {
        Console.Error.WriteLine("La contraseña no puede estar vacía");
        return 1;
    }
    bool created = await store.TryCreate(new User
    {
        _id = ObjectId.GenerateNewId(),
        user_name = userName,
        user_pass_hash = hasher.Hash(password),
        user_legends_nick = nick,
        acc_aviable = true,
        user_friends = [],
    });
    Console.WriteLine(created ? "Cuenta creada" : "Ya existe una cuenta con ese usuario o ese nick");
    return created ? 0 : 1;
}

static string ReadPassword()
{
    if (Console.IsInputRedirected) return Console.ReadLine() ?? "";
    var password = new System.Text.StringBuilder();
    while (Console.ReadKey(intercept: true) is { Key: not ConsoleKey.Enter } key)
    {
        if (key.Key == ConsoleKey.Backspace)
        {
            if (password.Length > 0) password.Length--;
        }
        else if (key.KeyChar != '\0')
        {
            password.Append(key.KeyChar);
        }
    }
    Console.WriteLine();
    return password.ToString();
}
