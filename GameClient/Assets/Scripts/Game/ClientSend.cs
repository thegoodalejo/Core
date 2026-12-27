using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class ClientSend : MonoBehaviour
{
    /// <summary>Sends a packet to the server via TCP.</summary>
    /// <param name="_packet">The packet to send to the sever.</param>
    private static void SendTCPData(Packet _packet)
    {
        _packet.WriteLength();
        ClientModel.instance.tcp.SendData(_packet);
    }

    /// <summary>Sends a packet to the server via UDP.</summary>
    /// <param name="_packet">The packet to send to the sever.</param>
    private static void SendUDPData(Packet _packet)
    {
        _packet.WriteLength();
        ClientModel.instance.udp.SendData(_packet);
    }

    #region Packets
    /// <summary>Lets the server know that the welcome message was received.</summary>
    public static void WelcomeReceived()
    {
        using (Packet _packet = new Packet((int)ClientPackets.welcomeReceived))
        {
            _packet.Write(ClientModel.instance.myId);
            _packet.Write(LoginClient.instance.strPlayerName);
            _packet.Write(LoginClient.instance.gameToken);

            SendTCPData(_packet);
        }
    }

    /// <summary>Primer mensaje UDP: con él, el servidor aprende a qué dirección mandar.</summary>
    public static void UdpHello()
    {
        using (Packet _packet = new Packet((int)ClientPackets.udpHello))
        {
            _packet.Write(LoginClient.instance.gameToken);

            SendUDPData(_packet);
        }
    }

    /// <summary>Sends player input to the server.</summary>
    /// <param name="_inputs"></param>
    public static void PlayerMovement(bool[] _inputs)
    {
        using (Packet _packet = new Packet((int)ClientPackets.playerMovement))
        {
            _packet.Write(_inputs.Length);
            foreach (bool _input in _inputs)
            {
                _packet.Write(_input);
            }
            _packet.Write(GameManager.players[ClientModel.instance.myId].transform.rotation.eulerAngles);
            _packet.Write(GameManager.players[ClientModel.instance.myId].sight.transform.rotation.eulerAngles);
            //Debug.Log($"Rot {GameManager.players[ClientModel.instance.myId].transform.rotation.eulerAngles}");
            SendTCPData(_packet);
        }
    }

    public static void PlayerShoot(Vector3 _facing)
    {
        Debug.Log("Shoot to " + _facing);
        using (Packet _packet = new Packet((int)ClientPackets.playerShoot))
        {
            _packet.Write(_facing);

            SendTCPData(_packet);
        }
    }

    public static void PlayerThrowItem(Vector3 _facing)
    {
        using (Packet _packet = new Packet((int)ClientPackets.playerThrowItem))
        {
            _packet.Write(_facing);

            SendTCPData(_packet);
        }
    }
    #endregion
}
