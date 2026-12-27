using System.Collections;
using System.Collections.Generic;
using System.Net;
using UnityEngine;

public class HandleClientMsg
{
    public static void WelcomeReceived(int _fromClient, Packet _packet)
    {
        int _clientIdCheck = _packet.ReadInt();
        string _username = _packet.ReadString();
        string _token = _packet.UnreadLength() > 0 ? _packet.ReadString() : "";
        ClientModel _client = HostClients.clients[_fromClient];
        if (_client.tcp.socket == null || _client.player != null)
        {
            return; // Ya se fue, o repite el saludo
        }
        if (HostClients.roomToken != "" && _token != HostClients.roomToken)
        {
            Debug.Log($"Player \"{_username}\" rejected: wrong room token.");
            _client.Disconnect(_client.tcp.socket);
            return;
        }

        IPEndPoint _endPoint = (IPEndPoint)_client.tcp.socket.Client.RemoteEndPoint;
        Debug.Log($"{_endPoint} connected successfully and is now player {_fromClient}.");
        if (_fromClient != _clientIdCheck)
        {
            Debug.Log($"Player \"{_username}\" (ID: {_fromClient}) has assumed the wrong client ID ({_clientIdCheck})!");
        }
        _client.SendIntoGame(_username);
    }

    /// <summary>Se atiende al llegar (HostClients.AcceptUdpHello); aquí solo caen las repeticiones.</summary>
    public static void UdpHello(int _fromClient, Packet _packet)
    {
    }

    public static void PlayerMovement(int _fromClient, Packet _packet)
    {
        Player _player = HostClients.clients[_fromClient].player;
        if (_player == null || _packet.ReadInt() != Player.InputCount)
        {
            return;
        }
        bool[] _inputs = new bool[Player.InputCount];
        for (int i = 0; i < _inputs.Length; i++)
        {
            _inputs[i] = _packet.ReadBool();
        }
        Vector3 _rotation = _packet.ReadVector3();
        Vector3 _sight = _packet.ReadVector3();
        _player.SetInput(_inputs, _rotation, _sight);
    }

    public static void PlayerShoot(int _fromClient, Packet _packet)
    {
        Player _player = HostClients.clients[_fromClient].player;
        if (_player == null)
        {
            return;
        }
        Vector3 _shootDirection = _packet.ReadVector3().normalized; // La fuerza la decide el servidor
        _player.Shoot(_shootDirection);

        Debug.Log("Player " +_fromClient+" Shoot to " + _shootDirection);
    }

    public static void PlayerThrowItem(int _fromClient, Packet _packet)
    {
        Vector3 _throwDirection = _packet.ReadVector3();

        Player _player = HostClients.clients[_fromClient].player;
        if (_player != null)
        {
            _player.ThrowItem(_throwDirection);
        }
    }
}
