using MongoDB.Bson;

namespace LeyendsServer.Tests;

/// <summary>Transporte sin red: la prueba decide qué entra y mira qué sale.</summary>
internal sealed class FakeTransport : ITransport
{
    private int lastId;

    public event Action<int>? Connected;
    public event Action<int, byte[]>? Received;
    public event Action<int>? Disconnected;

    public Dictionary<int, List<byte[]>> Sent { get; } = [];
    public HashSet<int> Open { get; } = [];
    public bool Disposed { get; private set; }

    public void Start() { }

    public int Connect()
    {
        int id = ++lastId;
        Open.Add(id);
        Sent[id] = [];
        Connected?.Invoke(id);
        return id;
    }

    public void Receive(int id, byte[] message) => Received?.Invoke(id, message);

    public void Send(int connectionId, byte[] message)
    {
        if (Open.Contains(connectionId)) Sent[connectionId].Add(message);
    }

    public void Disconnect(int connectionId)
    {
        if (Open.Remove(connectionId)) Disconnected?.Invoke(connectionId);
    }

    public void Dispose()
    {
        Disposed = true;
        foreach (int id in Open.ToList()) Disconnect(id);
    }
}

internal sealed class FakeTime : TimeProvider
{
    private DateTimeOffset now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => now;
    public void Advance(double seconds) => now = now.AddSeconds(seconds);
}

internal sealed class FakeLauncher : IGameServerLauncher
{
    public bool Manual => false;
    public bool Broken { get; set; }
    public List<FakeProcess> Launched { get; } = [];

    public IGameServerProcess Launch(int roomPort, int maxPlayers)
    {
        if (Broken) throw new FileNotFoundException("no está el ejecutable");
        Launched.Add(new FakeProcess(roomPort, maxPlayers));
        return Launched[^1];
    }
}

internal sealed class FakeProcess(int port, int maxPlayers) : IGameServerProcess
{
    public int Port => port;
    public int MaxPlayers => maxPlayers;
    public bool HasExited { get; set; }
    public void Dispose() => HasExited = true;
}

internal sealed class InMemoryUserStore : IUserStore
{
    private readonly Dictionary<ObjectId, User> users = [];

    public bool Broken { get; set; }

    public User Add(string name, string? plainPassword = null, string? hash = null, bool available = true)
    {
        var user = new User
        {
            _id = ObjectId.GenerateNewId(), user_name = name, user_legends_nick = name, user_pass = plainPassword,
            user_pass_hash = hash, acc_aviable = available,
        };
        lock (users) users[user._id] = user;
        return user;
    }

    public Task<User?> FindByUserName(string userName) =>
        Locked(() => users.Values.FirstOrDefault(u => u.user_name == userName));

    public Task<IReadOnlyList<User>> FindMany(IReadOnlyCollection<ObjectId> ids) =>
        Locked<IReadOnlyList<User>>(() => users.Values.Where(u => ids.Contains(u._id)).ToList());

    public Task ReplacePlainPassword(ObjectId id, string plainPassword, string passwordHash) => Locked(() =>
    {
        if (users[id].user_pass != plainPassword) return false;
        users[id].user_pass_hash = passwordHash;
        users[id].user_pass = null;
        return true;
    });

    public Task SetStatus(ObjectId id, Status status, int slot) => Locked(() =>
    {
        users[id].acc_Status = (int)status;
        users[id].server_slot = slot;
        return true;
    });

    public Task ResetAllStatus() => Locked(() =>
    {
        foreach (var user in users.Values) user.acc_Status = user.server_slot = 0;
        return true;
    });

    public Task AddFriendship(ObjectId a, ObjectId b) => Locked(() =>
    {
        users[a].user_friends = [.. (users[a].user_friends ?? []).Union([b])];
        users[b].user_friends = [.. (users[b].user_friends ?? []).Union([a])];
        return true;
    });

    public Task<bool> TryCreate(User user) => Locked(() => users.TryAdd(user._id, user));

    private Task<T> Locked<T>(Func<T> action)
    {
        if (Broken) return Task.FromException<T>(new TimeoutException("base de datos caída"));
        lock (users) return Task.FromResult(action());
    }
}
