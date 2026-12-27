using MongoDB.Bson;
using MongoDB.Driver;

namespace LeyendsServer.Tests;

/// <summary>
/// Base de datos desechable en un MongoDB real. Se activa con la variable CORE_TEST_MONGO (cadena de conexión);
/// sin ella, estas pruebas se omiten.
/// </summary>
internal sealed class MongoFixture : IDisposable
{
    private readonly IMongoClient client;
    private readonly string database = "core_test_" + Guid.NewGuid().ToString("N");

    public MongoFixture()
    {
        string? connection = Environment.GetEnvironmentVariable("CORE_TEST_MONGO");
        Assert.SkipWhen(string.IsNullOrEmpty(connection), "Define CORE_TEST_MONGO para probar con un MongoDB real");
        client = new MongoClient(connection);
        Store = new MongoUserStore(new MongoOptions { ConnectionString = connection!, Database = database });
    }

    public MongoUserStore Store { get; }

    private IMongoCollection<BsonDocument> Users => client.GetDatabase(database).GetCollection<BsonDocument>("Users");

    /// <summary>Documento como los que ya existen: contraseña en texto plano y campos que el código no conoce.</summary>
    public void InsertLegacyUser(string name, string password) => Users.InsertOne(new BsonDocument
    {
        ["user_name"] = name, ["user_pass"] = password, ["user_legends_nick"] = name, ["acc_aviable"] = true,
        ["acc_Status"] = 1, ["server_slot"] = 7, ["user_friends"] = BsonNull.Value, ["campo_desconocido"] = 1,
    });

    public BsonDocument Raw(string name) => Users.Find(new BsonDocument("user_name", name)).Single();

    public void Dispose() => client?.DropDatabase(database);
}

public class MongoUserStoreTests
{
    [Fact]
    public async Task Guarda_amistades_sin_duplicar_y_estado()
    {
        using var mongo = new MongoFixture();
        mongo.InsertLegacyUser("ana", "a");
        mongo.InsertLegacyUser("bea", "b");
        var ana = (await mongo.Store.FindByUserName("ana"))!;
        var bea = (await mongo.Store.FindByUserName("bea"))!;

        await mongo.Store.AddFriendship(ana._id, bea._id);
        await mongo.Store.AddFriendship(bea._id, ana._id);
        await mongo.Store.SetStatus(ana._id, Status.Online, 3);

        ana = (await mongo.Store.FindByUserName("ana"))!;
        Assert.Equal([bea._id], ana.user_friends);
        Assert.Equal((1, 3), (ana.acc_Status, ana.server_slot));
        Assert.Equal("bea", Assert.Single(await mongo.Store.FindMany(ana.user_friends!)).user_name);

        await mongo.Store.ResetAllStatus();
        Assert.Equal(0, mongo.Raw("ana")["acc_Status"].AsInt32);
        Assert.Equal(0, mongo.Raw("bea")["server_slot"].AsInt32);
    }

    [Fact]
    public async Task Migrar_la_contrasena_conserva_el_resto_de_la_cuenta()
    {
        using var mongo = new MongoFixture();
        mongo.InsertLegacyUser("ana", "clave");
        var before = mongo.Raw("ana");
        var auth = new Authenticator(mongo.Store, new PasswordHasher(iterations: 10));

        Assert.Null(await auth.Authenticate("ana", "mal"));
        Assert.Equal(before, mongo.Raw("ana"));

        // Dos inicios de sesión a la vez no pueden pisarse.
        Assert.All(await Task.WhenAll(auth.Authenticate("ana", "clave"), auth.Authenticate("ana", "clave")), Assert.NotNull);
        var after = mongo.Raw("ana");
        Assert.False(after.Contains("user_pass"));
        after.Remove("user_pass_hash");
        before.Remove("user_pass");
        Assert.Equal(before, after);
        Assert.NotNull(await auth.Authenticate("ana", "clave"));
    }

    [Fact]
    public async Task No_crea_dos_cuentas_con_el_mismo_usuario_o_nick()
    {
        using var mongo = new MongoFixture();
        static User New(string name, string nick) =>
            new() { _id = ObjectId.GenerateNewId(), user_name = name, user_legends_nick = nick };

        Assert.True(await mongo.Store.TryCreate(New("ana", "Ana")));
        Assert.False(await mongo.Store.TryCreate(New("ana", "Otra")));
        Assert.False(await mongo.Store.TryCreate(New("otra", "Ana")));
    }
}
