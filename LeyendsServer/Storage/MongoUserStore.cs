using MongoDB.Bson;
using MongoDB.Driver;

namespace LeyendsServer;

/// <summary>Cuentas en MongoDB. Un único MongoClient para todo el proceso: es seguro entre hilos y ya trae su pool.</summary>
public sealed class MongoUserStore : IUserStore
{
    private readonly IMongoCollection<User> users;

    public MongoUserStore(MongoOptions options)
    {
        var settings = MongoClientSettings.FromConnectionString(options.ConnectionString);
        settings.ServerSelectionTimeout = TimeSpan.FromSeconds(5);
        users = new MongoClient(settings).GetDatabase(options.Database).GetCollection<User>(options.UsersCollection);
    }

    public async Task<User?> FindByUserName(string userName) =>
        await users.Find(u => u.user_name == userName).FirstOrDefaultAsync();

    public async Task<IReadOnlyList<User>> FindMany(IReadOnlyCollection<ObjectId> ids) =>
        ids.Count == 0 ? [] : await users.Find(Builders<User>.Filter.In(u => u._id, ids)).ToListAsync();

    public Task ReplacePlainPassword(ObjectId id, string plainPassword, string passwordHash) =>
        users.UpdateOneAsync(
            u => u._id == id && u.user_pass == plainPassword,
            Builders<User>.Update.Set(u => u.user_pass_hash, passwordHash).Unset(u => u.user_pass));

    public Task SetStatus(ObjectId id, Status status, int slot) =>
        users.UpdateOneAsync(u => u._id == id, StatusUpdate(status, slot));

    public Task ResetAllStatus() =>
        users.UpdateManyAsync(FilterDefinition<User>.Empty, StatusUpdate(Status.Offline, 0));

    public async Task AddFriendship(ObjectId a, ObjectId b)
    {
        await AddFriend(a, b);
        await AddFriend(b, a);
    }

    public async Task<bool> TryCreate(User user)
    {
        if (await users.Find(u => u.user_name == user.user_name || u.user_legends_nick == user.user_legends_nick).AnyAsync())
            return false;
        await users.InsertOneAsync(user);
        return true;
    }

    private static UpdateDefinition<User> StatusUpdate(Status status, int slot) =>
        Builders<User>.Update.Set(u => u.acc_Status, (int)status).Set(u => u.server_slot, slot);

    private async Task AddFriend(ObjectId user, ObjectId friend)
    {
        // $addToSet falla si el campo existe con valor null (cuentas creadas a mano).
        await users.UpdateOneAsync(u => u._id == user && u.user_friends == null,
            Builders<User>.Update.Set(u => u.user_friends, []));
        await users.UpdateOneAsync(u => u._id == user, Builders<User>.Update.AddToSet(u => u.user_friends, friend));
    }
}
