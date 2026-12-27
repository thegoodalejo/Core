using System.Reflection;
using System.Text.RegularExpressions;

namespace LeyendsServer.Tests;

/// <summary>
/// Los proyectos de Unity no se compilan aquí, pero sus números de mensaje se pueden comparar leyendo el código.
/// </summary>
public class ProtocolContractTests
{
    private const string LoginPackets = "GameClient/Assets/Scripts/LoginManager/LoginPackets.cs";
    private const string ClientPacket = "GameClient/Assets/Scripts/Game/Packet.cs";
    private const string GamePacket = "UnityGameServer/Assets/Scripts/Packet.cs";

    private static string ReadSource(string file)
    {
        string root = typeof(ProtocolContractTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a => a.Key == "RepoRoot").Value!;
        return File.ReadAllText(Path.Combine(root, file));
    }

    private static string[] ReadEnum(string file, string name)
    {
        var match = Regex.Match(ReadSource(file), $@"enum {name}\s*\{{([^}}]*)\}}");
        Assert.True(match.Success, $"No está el enum {name} en {file}");
        string[] members = match.Groups[1].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        // Solo el primero lleva número (= 1); así la posición basta para comparar.
        Assert.EndsWith("= 1", members[0]);
        Assert.All(members[1..], m => Assert.DoesNotContain("=", m));
        members[0] = members[0].Split('=')[0].Trim();
        return members;
    }

    [Fact]
    public void Cliente_y_LeyendsServer_numeran_igual()
    {
        // En Unity algunos mensajes se llaman distinto; lo que viaja es el número.
        var renamed = new Dictionary<string, string>
        {
            ["singleMemberLeave"] = nameof(ServerPackets.updateGroupStatus),
            ["gameRequest"] = nameof(ServerPackets.gameCall),
            ["getMap"] = nameof(ServerPackets.baseMap),
            ["trashRequest"] = nameof(ClientPackets.test),
            ["disolveGroupRequest"] = nameof(ClientPackets.groupDisolve),
            ["friendRequestResponse"] = nameof(ClientPackets.searchFriendResponse),
            ["gameResponse"] = nameof(ClientPackets.gameCallResponse),
        };
        string[] Unity(string name) => ReadEnum(LoginPackets, name).Select(m => renamed.GetValueOrDefault(m, m)).ToArray();

        Assert.Equal(Enum.GetNames<ServerPackets>(), Unity("LoginServerPackets"));
        Assert.Equal(Enum.GetNames<ClientPackets>(), Unity("LoginClientPackets"));
        Assert.Equal(Enum.GetNames<ErrorCode>(), Unity("ErrorCodes"));
    }

    [Fact]
    public void Cliente_y_servidor_de_partida_numeran_igual()
    {
        Assert.Equal(ReadEnum(GamePacket, "ToClientPackets"), ReadEnum(ClientPacket, "ServerPackets"));
        Assert.Equal(ReadEnum(GamePacket, "FromClientPackets"), ReadEnum(ClientPacket, "ClientPackets"));
    }

    [Theory]
    [InlineData(ClientPacket)]
    [InlineData(GamePacket)]
    public void Los_textos_de_Unity_van_en_UTF8_con_la_longitud_en_bytes(string file)
    {
        string source = ReadSource(file);

        Assert.DoesNotContain("Encoding.ASCII", source);
        Assert.Contains("Encoding.UTF8.GetString(readableBuffer, readPos, _length)", source);
        Assert.Matches(@"_bytes = Encoding\.UTF8\.GetBytes\(_value\);\s*Write\(_bytes\.Length\);", source);
    }

    [Fact]
    public void Servidor_de_partida_y_LeyendsServer_numeran_igual()
    {
        Assert.Equal(Enum.GetNames<ToGamePackets>().Length, ReadEnum(GamePacket, "FromServerPackets").Length);
        Assert.Equal(Enum.GetNames<FromGamePackets>(), ReadEnum(GamePacket, "ToServerPackets"));
    }
}
