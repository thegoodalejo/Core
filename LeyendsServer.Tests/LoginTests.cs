namespace LeyendsServer.Tests;

public class LoginTests
{
    private readonly LobbyHarness lobby = new(maxPlayers: 3);

    [Fact]
    public void Entra_y_recibe_su_perfil_y_su_lista_de_amigos()
    {
        var ana = lobby.Login("ana");

        Assert.Equal([ServerPackets.welcome, ServerPackets.auth, ServerPackets.friendList], ana.NewMessages());
        var auth = ana.Last(ServerPackets.auth);
        Assert.Equal(ana.Session.UserId.ToString(), auth.ReadString());
        Assert.Equal("ana", auth.ReadString());
        Assert.True(auth.ReadBool());
    }

    [Fact]
    public void Credenciales_malas_responden_que_no_y_cierran()
    {
        lobby.Store.Add("ana", "clave");
        var client = lobby.Connect();
        client.SendLogin("ana", "mal");

        var auth = client.WaitFor(ServerPackets.auth);
        auth.ReadString();
        auth.ReadString();
        Assert.False(auth.ReadBool());
        Assert.False(client.IsConnected);
    }

    [Fact]
    public void Con_la_base_de_datos_caida_rechaza_el_login_y_el_servidor_sigue()
    {
        lobby.Store.Add("ana", "clave");
        lobby.Store.Broken = true;
        var client = lobby.Connect();
        client.SendLogin("ana", "clave");
        client.WaitFor(ServerPackets.auth);
        Assert.False(client.Session.Authenticated);

        lobby.Store.Broken = false;
        lobby.Login("ana");
    }

    [Fact]
    public void Una_cuenta_no_puede_estar_conectada_dos_veces()
    {
        var first = lobby.Login("ana");
        var second = lobby.Connect();
        second.SendLogin("ana", "clave");
        second.WaitFor(ServerPackets.auth);
        lobby.Step();

        Assert.False(second.IsConnected);
        Assert.True(first.IsConnected);

        first.Drop();
        lobby.Login("ana");
    }

    [Fact]
    public void Hacerse_pasar_por_otro_slot_desconecta()
    {
        lobby.Store.Add("ana", "clave");
        var client = lobby.Connect();
        client.SendLogin("ana", "clave", slot: client.Slot + 1);

        Assert.False(client.IsConnected);
    }

    // Los tres primeros casos tumbaban el proceso del servidor original.
    [Theory]
    [InlineData(99)]
    [InlineData((int)ClientPackets.inviteFriendToGroup)]
    [InlineData((int)ClientPackets.queueRequestForRandomMatch)]
    [InlineData((int)ClientPackets.quitQueue)]
    [InlineData((int)ClientPackets.gameCallResponse)]
    public void Sin_iniciar_sesion_cualquier_mensaje_desconecta_y_no_tumba_nada(int id)
    {
        var intruder = lobby.Connect();
        intruder.SendRaw(new Packet(id).Write(12345).ToArray());

        Assert.False(intruder.IsConnected);
        lobby.Login("ana");
    }

    [Fact]
    public void Con_sesion_un_paquete_invalido_solo_desconecta_a_quien_lo_manda()
    {
        var bea = lobby.Login("bea");
        foreach (byte[] bad in new byte[][]
                 {
                     [], [1, 2], new Packet(99).ToArray(), new Packet(-1).ToArray(),
                     new Packet((int)ClientPackets.searchFriend).Write(int.MaxValue).ToArray(),
                     new Packet((int)ClientPackets.inviteFriendToGroup).ToArray(),
                 })
        {
            var ana = lobby.Login("ana");
            ana.SendRaw(bad);
            Assert.False(ana.IsConnected);
        }
        Assert.True(bea.IsConnected);
    }

    [Fact]
    public void Servidor_lleno_rechaza_y_libera_el_hueco_al_salir_alguien()
    {
        var a = lobby.Login("a");
        lobby.Login("b");
        lobby.Login("c"); // El tercero de tres entra.
        int fourth = lobby.Transport.Connect();
        lobby.Step();
        Assert.DoesNotContain(fourth, lobby.Transport.Open);

        a.Drop();
        Assert.Equal(1, lobby.Login("d").Slot);
    }

    [Fact]
    public void Quien_conecta_y_no_inicia_sesion_no_ocupa_el_hueco_para_siempre()
    {
        var idle = lobby.Connect();
        var ana = lobby.Login("ana");
        lobby.Advance(31);

        Assert.False(idle.IsConnected);
        Assert.True(ana.IsConnected);
    }

    [Fact]
    public void Irse_mientras_se_comprueba_la_contrasena_no_deja_la_cuenta_conectada()
    {
        lobby.Store.Add("ana", "clave");
        var client = lobby.Connect();
        lobby.Transport.Receive(client.ConnectionId, new Packet((int)ClientPackets.welcomeReceived)
            .Write(client.Slot).Write("ana").Write("clave").ToArray());
        client.Drop();

        lobby.Login("ana");
        Assert.Single(lobby.Server.Players);
    }
}
