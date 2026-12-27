namespace LeyendsServer.Tests;

public class QueueAndRoomTests
{
    private static string JoinedRoom(TestClient client, Room room)
    {
        var call = client.Last(ServerPackets.gameCall);
        Assert.Equal(room.Port, call.ReadInt());
        Assert.Same(room, client.Session.Room);
        return call.ReadString();
    }

    private static void Accept(params TestClient[] clients)
    {
        foreach (var client in clients) client.Send(ClientPackets.gameCallResponse);
    }

    // Lo que fallaba en 2022: sala de 3 y el tercero se quedaba fuera.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Entran_todos_los_jugadores_de_la_sala_y_el_servidor_de_partida_sabe_cuantos_son(int size)
    {
        var lobby = new LobbyHarness(playersPerRoom: size);
        Assert.Equal(size, lobby.Launcher.Launched.Single().MaxPlayers);
        var (_, welcome) = lobby.GameServerReady(1);
        string token = welcome.ReadString();
        Assert.Equal(1, welcome.ReadInt());
        Assert.Equal(size, welcome.ReadInt());

        var players = Enumerable.Range(1, size).Select(i => lobby.LoginInQueue($"p{i}")).ToArray();
        lobby.Step();
        Assert.All(players, p => p.Last(ServerPackets.gameFound));
        Accept(players);

        Assert.All(players, p => Assert.Equal(token, JoinedRoom(p, lobby.Room(1))));
        Assert.Equal(RoomState.Playing, lobby.Room(1).State);
        Assert.Equal(size, lobby.Room(1).Players.Count);
        Assert.Empty(lobby.Server.Queue);
    }

    [Fact]
    public void Un_grupo_de_dos_y_un_solitario_llenan_una_sala_de_tres()
    {
        var lobby = new LobbyHarness(playersPerRoom: 3);
        lobby.GameServerReady(1);
        var (ana, bea) = (lobby.Login("ana"), lobby.Login("bea"));
        lobby.MakeGroup(ana, bea);
        ana.Send(ClientPackets.queueRequestForRandomMatch);
        bea.Last(ServerPackets.queueUpdate);
        var caro = lobby.LoginInQueue("caro");
        Accept(ana, bea, caro);

        Assert.Equal(3, lobby.Room(1).Players.Count);
    }

    [Fact]
    public void No_se_llama_a_partida_hasta_que_el_servidor_de_partida_esta_listo()
    {
        var lobby = new LobbyHarness();
        var (ana, bea) = (lobby.LoginInQueue("ana"), lobby.LoginInQueue("bea"));
        lobby.Step();
        Assert.DoesNotContain(ServerPackets.gameFound, ana.NewMessages());

        lobby.GameServerReady(1);
        ana.Last(ServerPackets.gameFound);
        bea.Last(ServerPackets.gameFound);
    }

    [Fact]
    public void Solo_el_lider_pone_en_cola_y_hace_falta_grupo()
    {
        var lobby = new LobbyHarness();
        var (ana, bea) = (lobby.Login("ana"), lobby.Login("bea"));
        ana.Send(ClientPackets.queueRequestForRandomMatch);
        Assert.Equal(ErrorCode.NoGroup, ana.LastError());

        lobby.MakeGroup(ana, bea);
        bea.Send(ClientPackets.queueRequestForRandomMatch);
        Assert.Equal(ErrorCode.NoGroup, bea.LastError());
        Assert.Empty(lobby.Server.Queue);
    }

    [Fact]
    public void Ponerse_en_cola_dos_veces_no_duplica()
    {
        var lobby = new LobbyHarness();
        lobby.GameServerReady(1);
        var ana = lobby.LoginInQueue("ana");
        ana.Send(ClientPackets.queueRequestForRandomMatch);

        Assert.Single(lobby.Server.Queue);
        Assert.DoesNotContain(ServerPackets.gameFound, ana.NewMessages());
    }

    [Fact]
    public void Un_grupo_mas_grande_que_la_sala_recibe_el_motivo()
    {
        var lobby = new LobbyHarness(playersPerRoom: 2);
        var (ana, bea, caro) = (lobby.Login("ana"), lobby.Login("bea"), lobby.Login("caro"));
        lobby.MakeGroup(ana, bea, caro);
        ana.Send(ClientPackets.queueRequestForRandomMatch);

        Assert.Contains("3", ana.Last(ServerPackets.queueCanceled).ReadString());
        Assert.Empty(lobby.Server.Queue);
    }

    [Fact]
    public void Cualquier_miembro_saca_al_grupo_de_la_cola_y_se_puede_volver()
    {
        var lobby = new LobbyHarness(playersPerRoom: 3);
        var (ana, bea) = (lobby.Login("ana"), lobby.Login("bea"));
        lobby.MakeGroup(ana, bea);
        ana.Send(ClientPackets.queueRequestForRandomMatch);
        bea.Send(ClientPackets.quitQueue);
        ana.Last(ServerPackets.queueCanceled);
        Assert.Empty(lobby.Server.Queue);

        ana.Send(ClientPackets.queueRequestForRandomMatch);
        Assert.Single(lobby.Server.Queue);
    }

    [Fact]
    public void Con_el_grupo_en_cola_ni_se_invita_ni_se_entra()
    {
        var lobby = new LobbyHarness(playersPerRoom: 3);
        var (ana, bea) = (lobby.Login("ana"), lobby.Login("bea"));
        lobby.Befriend(ana, bea);
        lobby.MakeGroup(ana);
        ana.Send(ClientPackets.inviteFriendToGroup, p => p.Write(bea.Slot));
        ana.Send(ClientPackets.queueRequestForRandomMatch);

        bea.Send(ClientPackets.inviteFriendToGroupResponse, p => p.Write(ana.Slot));
        Assert.Equal(ErrorCode.PlayerInQueue, bea.LastError());
        ana.Send(ClientPackets.inviteFriendToGroup, p => p.Write(bea.Slot));
        Assert.Equal(ErrorCode.PlayerInQueue, ana.LastError());
    }

    [Fact]
    public void Si_alguien_no_acepta_a_tiempo_sale_el_y_los_demas_conservan_su_puesto()
    {
        var lobby = new LobbyHarness();
        lobby.GameServerReady(1);
        var (ana, bea) = (lobby.LoginInQueue("ana"), lobby.LoginInQueue("bea"));
        lobby.Step();
        Accept(bea);
        lobby.Advance(11);

        ana.Last(ServerPackets.queueCanceled);
        Assert.False(ana.Session.Group!.Queued);
        Assert.Equal(ServerPackets.queueUpdate, bea.NewMessages()[^1]);
        Assert.Same(bea.Session.Group, lobby.Server.Queue.Single());

        // La misma sala sirve para el siguiente, y a bea se le vuelve a preguntar.
        var caro = lobby.LoginInQueue("caro");
        Accept(caro);
        Assert.Null(caro.Session.Room);
        Accept(bea);
        JoinedRoom(caro, lobby.Room(1));
        JoinedRoom(bea, lobby.Room(1));
        Assert.Null(ana.Session.Room);
    }

    [Fact]
    public void Aceptar_sin_partida_o_dos_veces_no_hace_nada()
    {
        var lobby = new LobbyHarness();
        lobby.GameServerReady(1);
        var ana = lobby.LoginInQueue("ana");
        Accept(ana);
        lobby.LoginInQueue("bea");
        Accept(ana, ana);

        Assert.Null(ana.Session.Room);
    }

    [Fact]
    public void Desconexion_en_cola_saca_al_grupo_de_la_cola()
    {
        var lobby = new LobbyHarness(playersPerRoom: 3);
        var (ana, bea) = (lobby.Login("ana"), lobby.Login("bea"));
        lobby.MakeGroup(ana, bea);
        ana.Send(ClientPackets.queueRequestForRandomMatch);
        bea.Drop();

        Assert.Empty(lobby.Server.Queue);
        ana.Last(ServerPackets.queueCanceled);
        Assert.Single(ana.Session.Group!.Members);
    }

    [Fact]
    public void Desconexion_mientras_se_acepta_devuelve_a_los_demas_a_la_cola()
    {
        var lobby = new LobbyHarness(playersPerRoom: 3);
        lobby.GameServerReady(1);
        var (ana, bea, caro) = (lobby.LoginInQueue("ana"), lobby.LoginInQueue("bea"), lobby.LoginInQueue("caro"));
        Accept(ana, bea);
        caro.Drop();
        Assert.Equal(2, lobby.Server.Queue.Count);
        Assert.Equal(RoomState.Ready, lobby.Room(1).State);

        var dani = lobby.LoginInQueue("dani");
        Accept(ana, bea, dani);
        Assert.Equal(3, lobby.Room(1).Players.Count);
    }

    [Fact]
    public void Si_cae_el_servidor_de_partida_mientras_se_acepta_vuelven_a_la_cola_y_se_lanza_otro()
    {
        var lobby = new LobbyHarness();
        var (connection, _) = lobby.GameServerReady(1);
        var (ana, bea) = (lobby.LoginInQueue("ana"), lobby.LoginInQueue("bea"));
        lobby.RoomTransport(1).Disconnect(connection);
        lobby.Step();
        Assert.Equal(2, lobby.Server.Queue.Count);
        Assert.Equal(2, lobby.Launcher.Launched.Count);

        lobby.GameServerReady(1);
        Accept(ana, bea);
        JoinedRoom(ana, lobby.Room(1));
    }

    [Fact]
    public void Tras_una_partida_se_puede_jugar_otra_en_la_misma_sala()
    {
        // El servidor original no limpiaba la sala ni soltaba su puerto.
        var lobby = new LobbyHarness(maxRooms: 1);
        for (int round = 1; round <= 3; round++)
        {
            var (connection, _) = lobby.GameServerReady(1);
            var (ana, bea) = (lobby.LoginInQueue($"ana{round}"), lobby.LoginInQueue($"bea{round}"));
            Accept(ana, bea);
            JoinedRoom(ana, lobby.Room(1));
            var transport = lobby.RoomTransport(1);
            transport.Disconnect(connection); // La partida termina: el servidor de partida se cierra.
            lobby.Step();

            Assert.True(transport.Disposed);
            Assert.Null(ana.Session.Room);
            Assert.Equal(round + 1, lobby.Launcher.Launched.Count);
        }
    }

    [Fact]
    public void Al_volver_al_menu_se_puede_recibir_otra_invitacion()
    {
        var lobby = new LobbyHarness();
        lobby.GameServerReady(1);
        var ana = lobby.Login("ana");
        var bea = lobby.Login("bea");
        lobby.Befriend(ana, bea);
        lobby.MakeGroup(ana, bea);
        ana.Send(ClientPackets.queueRequestForRandomMatch);
        lobby.Step();
        Accept(ana, bea);
        ana.Send(ClientPackets.groupRequest);

        ana.Send(ClientPackets.inviteFriendToGroup, p => p.Write(bea.Slot));
        Assert.Equal(ErrorCode.PlayerInGroup, ana.LastError()); // bea sigue jugando.

        bea.Send(ClientPackets.groupDisolve);
        ana.Send(ClientPackets.inviteFriendToGroup, p => p.Write(bea.Slot));
        Assert.Equal(ana.Slot, bea.Last(ServerPackets.groupInvited).ReadInt());
        Assert.True(lobby.Launcher.Launched[0].HasExited);
    }

    [Fact]
    public void Cuando_se_van_todos_los_jugadores_se_cierra_su_servidor_de_partida()
    {
        var lobby = new LobbyHarness();
        lobby.GameServerReady(1);
        var (ana, bea) = (lobby.LoginInQueue("ana"), lobby.LoginInQueue("bea"));
        Accept(ana, bea);
        ana.Drop();
        Assert.False(lobby.Launcher.Launched[0].HasExited);
        bea.Send(ClientPackets.groupRequest); // Volver al menú también cuenta como irse.

        Assert.True(lobby.Launcher.Launched[0].HasExited);
        Assert.Equal(RoomState.Free, lobby.Room(1).State);
    }

    [Fact]
    public void Con_todas_las_salas_ocupadas_se_espera_en_cola()
    {
        var lobby = new LobbyHarness(playersPerRoom: 1, maxRooms: 2);
        for (int room = 1; room <= 2; room++)
        {
            lobby.GameServerReady(room);
            var player = lobby.LoginInQueue($"p{room}");
            Accept(player);
            JoinedRoom(player, lobby.Room(room));
            lobby.Step();
        }
        var third = lobby.LoginInQueue("p3");
        lobby.Step();

        Assert.True(third.Session.Group!.Queued);
        Assert.Equal(2, lobby.Launcher.Launched.Count);
    }

    [Fact]
    public void Si_falla_el_lanzamiento_se_reintenta_mas_tarde_sin_tumbar_el_servidor()
    {
        var lobby = new LobbyHarness();
        lobby.Launcher.Launched[0].HasExited = true; // Se cierra antes de conectarse.
        lobby.Launcher.Broken = true;
        lobby.Step();
        lobby.Advance(5);
        Assert.Single(lobby.Launcher.Launched);

        lobby.Advance(6); // Reintenta y falla.
        lobby.Launcher.Broken = false;
        lobby.Advance(11);
        Assert.Equal(2, lobby.Launcher.Launched.Count);
    }

    [Fact]
    public void Un_servidor_de_partida_que_no_se_conecta_a_tiempo_se_cierra()
    {
        var lobby = new LobbyHarness();
        lobby.Advance(61);

        Assert.True(lobby.Launcher.Launched[0].HasExited);
    }

    [Fact]
    public void En_modo_manual_se_reutiliza_el_mismo_servidor_de_partida_con_otro_token()
    {
        var lobby = new LobbyHarness(playersPerRoom: 1, manual: true);
        var (connection, welcome) = lobby.GameServerReady(1);
        string firstToken = welcome.ReadString();
        var ana = lobby.LoginInQueue("ana");
        Accept(ana);
        ana.Drop();

        var second = new Packet(lobby.RoomTransport(1).Sent[connection][^1]);
        second.ReadInt();
        string secondToken = second.ReadString();
        Assert.NotEqual(firstToken, secondToken);
        lobby.ReplyWelcome(1, connection);
        var bea = lobby.LoginInQueue("bea");
        Accept(bea);
        Assert.Equal(secondToken, JoinedRoom(bea, lobby.Room(1)));
    }

    [Fact]
    public void Una_segunda_conexion_al_puerto_de_sala_se_rechaza()
    {
        var lobby = new LobbyHarness();
        lobby.GameServerReady(1);
        var transport = lobby.RoomTransport(1);
        int intruder = transport.Connect();
        lobby.Step();

        Assert.DoesNotContain(intruder, transport.Open);
        Assert.Empty(transport.Sent[intruder]);
        Assert.Equal(RoomState.Ready, lobby.Room(1).State);
    }
}
