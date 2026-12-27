# Transporte y llegada de Mugen

Mugen, la librería de red propia, sustituirá los sockets de Core. Aquí se explica qué se cambia y qué no. Todavía no hay
nada de Mugen en este repositorio.

## Lobby: preparado

Todo `LeyendsServer` usa la red a través de `ITransport` (`LeyendsServer/Network/ITransport.cs`): tres eventos
(`Connected`, `Received`, `Disconnected`) y tres métodos (`Start`, `Send`, `Disconnect`). `TcpTransport` es la
implementación actual.

Para cambiarlo:

1. Escribir `MugenTransport : ITransport`. Mugen es `netstandard2.1`, así que .NET 10 puede usarla.
2. Crear esa clase en vez de `TcpTransport` en los dos sitios de `Program.cs`: el transporte de los clientes y el de las
   salas. Son independientes, así que se pueden cambiar por separado.
3. Pasar por `MugenTransport` los casos de `TcpTransportTests` y la prueba de integración.

Lo que Mugen debe garantizar para el lobby:

- Mensajes completos, fiables y en orden dentro de cada conexión.
- Un `Disconnected` por conexión, y solo uno, sea cual sea la causa.
- Ids de conexión que no se reutilizan. El lobby relaciona conexión y cuenta con ese id.
- `Send` y `Disconnect` sin bloqueo. Un cliente que no lee no puede acumular memoria sin límite.
- Un tamaño máximo de mensaje. Hoy son 4096 bytes para lo que llega del cliente.
- `Disconnect` entrega antes lo encolado: el aviso de credenciales incorrectas se envía justo antes de cerrar.

**El cifrado no cabe en esta interfaz porque es asunto del transporte.** Hoy la contraseña viaja en claro por TCP; Mugen,
o TLS mientras tanto, tiene que resolverlo antes de abrir el servidor a internet.

## Unity: pendiente

**Antes hay que subir `UnityGameServer` a Unity 2021.3.** Mugen es `netstandard2.1` y ese proyecto está en 2020.1.6f1, que
solo admite hasta `netstandard2.0`. `GameClient` ya está en 2021.3.0f1.

`GameClient` y `UnityGameServer` siguen con sockets propios, repetidos en cuatro clases. No se ha metido una interfaz ahí
porque sería un cambio grande sin poder probarlo en el editor. Al llegar Mugen:

| Archivo | Qué se quita |
|---|---|
| `GameClient/.../LoginManager/TCP.cs`, `UDP.cs` | Conexión con el lobby |
| `GameClient/.../Game/ClientModel.cs` | Clases `TCP` y `UDP` de la partida |
| `UnityGameServer/.../Network/HostClients.cs`, `ClientModel.cs` | Escucha y conexiones de jugadores |
| `UnityGameServer/.../Network/ListenServer.cs` | Conexión con el lobby |

El cambio entra por las funciones de envío (`SendTCPData`, `SendUDPData` y sus variantes en `ClientSend`,
`LoginClientSend`, `SendToClient` y `SendToServer`): todo mensaje saliente pasa ya por ellas. Mugen debe dar además lo que
hoy hace `udpHello`: aprender la dirección real del jugador detrás de un router y repetir el saludo si se pierde.

Se conservan los manejadores (`LoginHandler`, `ClientHandle`, `HandleClientMsg`, `HandleServerMsg`) y las clases que
construyen mensajes: trabajan con `Packet`, no con sockets.

La partida necesita dos canales. Fiable y en orden para entrar, salir, vida y disparos; no fiable para posición y
rotación, donde solo importa la última.

## Orden propuesto

0. Subir `UnityGameServer` a Unity 2021.3, desde el editor y en un cambio aparte.
1. Lobby y cliente a la vez: son los dos extremos de la misma conexión.
2. Partida y cliente.
3. Sala y lobby. Es tráfico local, el menos urgente.
4. Quitar lo que quede del transporte actual, incluido el receptor UDP del lobby (`withUdpSink`): solo existe porque el
   cliente de hoy manda un datagrama al iniciar sesión.
