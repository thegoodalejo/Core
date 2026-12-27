namespace LeyendsServer.Tests;

public sealed class ServerOptionsTests : IDisposable
{
    private const string PortVariable = "CORE_Lobby__Port";
    private readonly DirectoryInfo dir = Directory.CreateTempSubdirectory("core-options");

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(PortVariable, null);
        dir.Delete(recursive: true);
    }

    private void Write(string file, string json) => File.WriteAllText(Path.Combine(dir.FullName, file), json);

    [Fact]
    public void Las_variables_de_entorno_ganan_a_los_archivos_y_el_local_al_general()
    {
        Write("appsettings.json", """{ "Lobby": { "Port": 1, "MaxPlayers": 5 }, "Mongo": { "Database": "a" } }""");
        Write("appsettings.Local.json", """{ "Lobby": { "Port": 2 }, "Mongo": { "Database": "b" } }""");
        Environment.SetEnvironmentVariable(PortVariable, "3");

        var options = ServerOptions.Load(dir.FullName);

        Assert.Equal((3, 5, "b"), (options.Lobby.Port, options.Lobby.MaxPlayers, options.Mongo.Database));
    }

    [Theory]
    [InlineData("""{ "Matchmaking": { "PlayersPerRoom": 0 } }""")]
    [InlineData("""{ "Matchmaking": { "PlayersPerRoom": 51 } }""")]
    [InlineData("""{ "GameServer": { "FirstPort": 60000 } }""")]
    [InlineData("""{ "Lobby": { "Port": "texto" } }""")]
    public void Una_configuracion_imposible_se_rechaza_al_arrancar(string json)
    {
        Write("appsettings.json", json);

        Assert.Throws<InvalidOperationException>(() => ServerOptions.Load(dir.FullName));
    }
}
