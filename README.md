# Core

Juego multijugador en Unity con servidores propios, sin servicios de terceros. Los jugadores inician sesión, agregan
amigos, forman grupos, hacen cola y entran juntos a una partida.

| Carpeta | Qué es |
|---|---|
| `LeyendsServer/` | Lobby: cuentas, amigos, grupos, cola y salas. Consola .NET 10 con MongoDB |
| `LeyendsServer.Tests/` | Pruebas del lobby |
| `UnityGameServer/` | Servidor de partida (Unity 2020.1.6f1) |
| `GameClient/` | Cliente (Unity 2021.3.0f1) |
| `GameClientSln/`, `GameServerSln/` | Restos de compilados de Unity. En git están incompletos y no se pueden ejecutar |

Documentos: [análisis y plan](docs/analisis.md), [qué comprobar en Unity](docs/verificar-en-unity.md) y
[cambio de transporte a Mugen](docs/transporte.md).

## Levantarlo en local

Hace falta el [SDK de .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0), MongoDB y las dos versiones de Unity.

**1. MongoDB** en `127.0.0.1:27017`, instalado en el equipo o con Docker:

```bash
docker run -d --name core-mongo -p 127.0.0.1:27017:27017 mongo:8
```

**2. Dos cuentas de prueba.** Cada comando pide la contraseña:

```bash
dotnet run --project LeyendsServer -- create-user ana Ana
```

```bash
dotnet run --project LeyendsServer -- create-user bea Bea
```

**3. El lobby:**

```bash
dotnet run --project LeyendsServer
```

**4. El servidor de partida.** Con el lobby ya en marcha, abre `UnityGameServer` en Unity, carga
`Assets/Scenes/Game.unity` y pulsa Play. El lobby escribe `Sala 1: servidor de partida listo`.

**5. Los clientes.** Abre `GameClient`, carga `Assets/Scenes/Login.unity` y pulsa Play. Para el segundo jugador, compila
el cliente con *File > Build And Run*.

En la partida: `WASD` y espacio para moverse, clic para disparar, `Esc` para soltar el ratón y `F10` para volver al menú.

## Configuración del lobby

Los valores están en `LeyendsServer/appsettings.json`. Para cambiarlos sin tocar ese archivo:

- `LeyendsServer/appsettings.Local.json`, con el mismo formato. Git lo ignora.
- Variables de entorno con el prefijo `CORE_` y doble guion bajo, que ganan a los archivos:
  `CORE_Mongo__ConnectionString`.

El repositorio es público: una cadena de conexión con contraseña va siempre por una de esas dos vías.

| Clave | Por defecto | Para qué |
|---|---|---|
| `Lobby:BindAddress`, `Lobby:Port` | `0.0.0.0`, `26940` | Dónde escucha a los clientes |
| `Lobby:MaxPlayers` | `50` | Conexiones a la vez |
| `Matchmaking:PlayersPerRoom` | `2` | Jugadores por partida |
| `Matchmaking:AcceptSeconds` | `10` | Tiempo para aceptar |
| `GameServer:ExecutablePath` | vacío | Ejecutable de `UnityGameServer`. Vacío: lo abres tú |
| `GameServer:FirstPort`, `GameServer:MaxRooms` | `4501`, `10` | Un puerto por sala |
| `GameServer:StartTimeoutSeconds` | `60` | Espera máxima a que arranque una partida |
| `Mongo:ConnectionString`, `Mongo:Database`, `Mongo:UsersCollection` | local, `LeyendsDb`, `Users` | Base de datos |

Con `ExecutablePath` puesto, el lobby abre y cierra los servidores de partida. Los jugadores entran por el puerto de la
sala más 10000, por TCP y UDP: con los valores de fábrica, `14501` a `14510`.

Para jugar desde otro equipo, indica al cliente la dirección del lobby, que sirve también para las partidas. En el
ejecutable, con un parámetro; en el editor, con el campo `ip` de `LoginManager` (escena Login). Admite una IP o un nombre:

```bash
GameClient.exe -ip 192.168.1.50
```

En el equipo del lobby hay que abrir en el cortafuegos `26940` (TCP) y los puertos de sala más 10000 (TCP y UDP).

Comandos con el lobby en marcha: `-Players`, `-Games`, `-listGroups`, `-listQueues` y `-exit`.

## Pruebas

```bash
dotnet test --solution Core.slnx
```

Sin MongoDB, cuatro pruebas se omiten. Para ejecutarlas también, apunta `CORE_TEST_MONGO` a un servidor; cada una crea
una base de datos con nombre aleatorio y la borra:

```bash
CORE_TEST_MONGO=mongodb://127.0.0.1:27017 dotnet test --solution Core.slnx
```

## Licencias

- **Licencia MIT, © 2020 Tom Weiland**: `GameClient` y `UnityGameServer` parten de su proyecto base. Se aplica a lo que
  queda de él, como `Packet.cs`, los gestores de hilos, las conexiones y parte de los prefabs y materiales. El texto
  está en [`GameClient/Licence.txt`](GameClient/Licence.txt) y
  [`UnityGameServer/Licence.txt`](UnityGameServer/Licence.txt).
- **El resto del repositorio no tiene licencia elegida.**
