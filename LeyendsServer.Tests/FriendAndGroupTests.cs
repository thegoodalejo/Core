namespace LeyendsServer.Tests;

public class FriendAndGroupTests
{
    private readonly LobbyHarness lobby = new(playersPerRoom: 3);

    [Fact]
    public async Task La_amistad_se_pide_se_acepta_y_se_guarda_en_los_dos()
    {
        var ana = lobby.Login("ana");
        var bea = lobby.Login("bea");
        lobby.Befriend(ana, bea);

        var list = ana.Last(ServerPackets.friendList);
        Assert.Equal(1, list.ReadInt());
        Assert.Equal(bea.Session.UserId.ToString(), list.ReadString());
        Assert.Equal(bea.Slot, list.ReadInt());
        Assert.Equal("bea", list.ReadString());

        bea.Drop();
        var status = ana.Last(ServerPackets.updateFriendStatus);
        Assert.Equal(bea.Session.UserId.ToString(), status.ReadString());
        status.ReadInt();
        Assert.False(status.ReadBool());
        Assert.Equal(0, status.UnreadLength); // El original añadía aquí la lista de amigos de bea.

        // Al volver a entrar, la amistad sale del almacén.
        var stored = await lobby.Store.FindByUserName("bea");
        Assert.True(SpinWait.SpinUntil(() => stored!.user_friends?.Count == 1, 5000));
        bea = lobby.Login("bea");
        Assert.Contains(ana.Session.UserId, bea.Session.Friends.Keys);
        Assert.Contains(ServerPackets.updateFriendStatus, ana.NewMessages());
    }

    [Fact]
    public void No_se_puede_aceptar_una_amistad_que_nadie_pidio()
    {
        var ana = lobby.Login("ana");
        var bea = lobby.Login("bea");
        bea.Send(ClientPackets.searchFriendResponse, p => p.Write(ana.Slot));

        Assert.Equal(ErrorCode.PlayerNotFound, bea.LastError());
        Assert.Empty(ana.Session.Friends);
    }

    [Theory]
    [InlineData("nadie")]
    [InlineData("ana")]
    public void Buscar_a_alguien_que_no_esta_o_a_uno_mismo_avisa(string nick)
    {
        var ana = lobby.Login("ana");
        ana.Send(ClientPackets.searchFriend, p => p.Write(nick));

        Assert.Equal(ErrorCode.PlayerNotFound, ana.LastError());
    }

    [Fact]
    public void Invitar_y_aceptar_manda_los_miembros_a_todo_el_grupo()
    {
        var (ana, bea, caro) = (lobby.Login("ana"), lobby.Login("bea"), lobby.Login("caro"));
        lobby.MakeGroup(ana, bea, caro);

        foreach (var client in new[] { ana, bea, caro })
        {
            var joined = client.Last(ServerPackets.groupInvitedResponse);
            Assert.Equal(caro.Slot, joined.ReadInt());
            Assert.Equal(3, joined.ReadInt());
            Assert.Equal((ana.Slot, "ana"), (joined.ReadInt(), joined.ReadString()));
            Assert.Equal((bea.Slot, "bea"), (joined.ReadInt(), joined.ReadString()));
            Assert.Equal((caro.Slot, "caro"), (joined.ReadInt(), joined.ReadString()));
        }
    }

    [Fact]
    public void No_se_entra_a_un_grupo_sin_invitacion()
    {
        var ana = lobby.Login("ana");
        var bea = lobby.Login("bea");
        lobby.MakeGroup(ana);
        bea.Send(ClientPackets.inviteFriendToGroupResponse, p => p.Write(ana.Slot));

        Assert.Null(bea.Session.Group);
        Assert.Single(ana.Session.Group!.Members);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(12345)]
    public void Invitar_a_un_slot_imposible_solo_da_error(int slot)
    {
        var ana = lobby.Login("ana");
        lobby.MakeGroup(ana);
        ana.Send(ClientPackets.inviteFriendToGroup, p => p.Write(slot));

        Assert.Equal(ErrorCode.PlayerNotFound, ana.LastError());
    }

    [Fact]
    public void Solo_el_lider_invita_y_no_a_quien_ya_tiene_grupo()
    {
        var (ana, bea, caro) = (lobby.Login("ana"), lobby.Login("bea"), lobby.Login("caro"));
        lobby.Befriend(bea, caro);
        lobby.Befriend(ana, caro);
        lobby.MakeGroup(ana, bea);
        bea.Send(ClientPackets.inviteFriendToGroup, p => p.Write(caro.Slot));
        Assert.Equal(ErrorCode.NoGroup, bea.LastError());

        lobby.MakeGroup(caro);
        ana.Send(ClientPackets.inviteFriendToGroup, p => p.Write(caro.Slot));
        Assert.Equal(ErrorCode.PlayerInGroup, ana.LastError());
    }

    [Fact]
    public void Pedir_grupo_estando_en_uno_no_rompe_el_que_hay()
    {
        var (ana, bea) = (lobby.Login("ana"), lobby.Login("bea"));
        lobby.MakeGroup(ana, bea);
        bea.Send(ClientPackets.groupRequest);
        ana.Send(ClientPackets.groupRequest);

        Assert.Equal(ErrorCode.PlayerInGroup, bea.LastError());
        Assert.Equal(2, ana.Session.Group!.Members.Count);
        Assert.Same(ana.Session.Group, bea.Session.Group);
    }

    [Fact]
    public void Aceptar_teniendo_grupo_propio_disuelve_el_propio()
    {
        var (ana, bea) = (lobby.Login("ana"), lobby.Login("bea"));
        lobby.Befriend(ana, bea);
        lobby.MakeGroup(ana);
        ana.Send(ClientPackets.inviteFriendToGroup, p => p.Write(bea.Slot));
        lobby.MakeGroup(bea);
        bea.NewMessages();
        bea.Send(ClientPackets.inviteFriendToGroupResponse, p => p.Write(ana.Slot));

        Assert.Equal([ServerPackets.groupDisolved, ServerPackets.groupInvitedResponse], bea.NewMessages());
        Assert.Same(ana.Session.Group, bea.Session.Group);
    }

    [Fact]
    public void Si_sale_un_miembro_el_grupo_sigue_y_si_sale_el_lider_se_disuelve()
    {
        var (ana, bea, caro) = (lobby.Login("ana"), lobby.Login("bea"), lobby.Login("caro"));
        lobby.MakeGroup(ana, bea, caro);
        bea.Send(ClientPackets.groupDisolve);

        Assert.Null(bea.Session.Group);
        foreach (var client in new[] { ana, bea, caro })
        {
            var left = client.Last(ServerPackets.updateGroupStatus);
            Assert.Equal(bea.Slot, left.ReadInt());
            Assert.Equal(2, left.ReadInt());
        }

        ana.Send(ClientPackets.groupDisolve);
        Assert.Null(ana.Session.Group);
        Assert.Null(caro.Session.Group);
        ana.Last(ServerPackets.groupDisolved);
        caro.Last(ServerPackets.groupDisolved);
    }

    [Fact]
    public void Desconexion_de_miembro_y_de_lider_a_mitad_de_grupo()
    {
        var (ana, bea, caro) = (lobby.Login("ana"), lobby.Login("bea"), lobby.Login("caro"));
        lobby.MakeGroup(ana, bea, caro);
        caro.Drop();
        Assert.Equal(caro.Slot, bea.Last(ServerPackets.updateGroupStatus).ReadInt());
        Assert.Equal(2, ana.Session.Group!.Members.Count);

        ana.Drop();
        bea.Last(ServerPackets.groupDisolved);
        Assert.Null(bea.Session.Group);
    }

    [Fact]
    public void La_invitacion_de_alguien_que_se_fue_no_vale_para_quien_hereda_su_slot()
    {
        var (ana, bea) = (lobby.Login("ana"), lobby.Login("bea"));
        lobby.Befriend(ana, bea);
        lobby.MakeGroup(ana);
        ana.Send(ClientPackets.inviteFriendToGroup, p => p.Write(bea.Slot));
        ana.Drop();
        var caro = lobby.Login("caro");
        Assert.Equal(ana.Slot, caro.Slot);
        lobby.MakeGroup(caro);
        bea.Send(ClientPackets.inviteFriendToGroupResponse, p => p.Write(caro.Slot));

        Assert.Null(bea.Session.Group);
    }
}
