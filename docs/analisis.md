# Análisis de Core

Diciembre de 2026. «Original» es el código de junio de 2022 (`37efb1b`), el último antes de esta revisión.

## Estado en breve

- **El lobby funciona de principio a fin.** Se reescribió sobre .NET 10 conservando el protocolo. Login, amigos, grupos,
  cola, aceptación, salas y desconexiones tienen pruebas, también con TCP y MongoDB reales.
- **La causa del «server full» del tercer jugador está encontrada y corregida**: el lobby y el servidor de partida
  tenían cada uno su propio número de jugadores.
- **La partida existe pero es básica**: moverse, disparar, morir y reaparecer. No hay condición de victoria ni final.
- **El mapa cúbico y la gravedad por zonas están en el código pero apagados.** Lo mismo pasa con enemigos y objetos.
- **Lo corregido en Unity está sin verificar en el editor**: ver [verificar-en-unity.md](verificar-en-unity.md).
- **No debe abrirse a internet todavía**: las contraseñas viajan sin cifrar.

## Arquitectura

```
 GameClient ──TCP 26940──────────────► LeyendsServer ──► MongoDB
     │                                   │  ▲
     │                          lanza y  │  │ TCP 4501+ (solo dentro del equipo)
     │                          cierra   ▼  │
     └──TCP y UDP 14501+ ───────────► UnityGameServer (uno por partida)
```

- **LeyendsServer.** Un solo hilo es dueño de todo el estado. La red y la base de datos le dejan trabajo en una cola, así
  que no hay datos compartidos entre hilos. Piezas: `Network` (transporte), `Protocol` (mensajes), `Lobby` (sesiones,
  grupos, cola), `Rooms` (salas y procesos), `Storage` (cuentas).
- **UnityGameServer.** Un proceso por partida. Se conecta al puerto de su sala, y atiende a los jugadores en ese puerto
  más 10000. Decide posiciones, disparos y vida.
- **GameClient.** Escenas `Login`, `Menu` y `Main` (la partida). Solo manda teclas y orientación.
- **Versiones de Unity distintas**: el cliente usa 2021.3.0f1 y el servidor de partida 2020.1.6f1.

## Mensajes

Todo mensaje TCP es `longitud (int32) + id (int32) + campos`. Los enteros van en little-endian y los textos en UTF-8 con
la longitud en bytes. «Slot» es el número de jugador conectado; 0 significa desconectado. En UDP, el cliente antepone su
id de partida.

### Recorrido completo

| Paso | Cliente | Lobby | Servidor de partida |
|---|---|---|---|
| 1 | Conecta por TCP | `welcome` con su slot | |
| 2 | `welcomeReceived` con usuario y contraseña | `auth`, `friendList` | |
| 3 | `groupRequest` | `groupCreated` | |
| 4 | `inviteFriendToGroup` → el amigo recibe `groupInvited` y responde | `groupInvitedResponse` a todo el grupo | |
| 5 | El líder: `queueRequestForRandomMatch` | `queueUpdate` | |
| 6 | | Abre el puerto de la sala y lanza el proceso | Conecta |
| 7 | | `welcome` con token, sala y aforo | `welcomeReceived`: sala lista |
| 8 | | Hay jugadores justos: `gameFound` | |
| 9 | `gameCallResponse` de cada uno, en 10 s | Aceptan todos: `gameCall` con puerto y token | |
| 10 | Conecta por TCP al puerto + 10000 | | `welcome` con su id de partida |
| 11 | `welcomeReceived` con id, nombre y token | | `spawnPlayer` de todos, a todos |
| 12 | Teclas por TCP | | Posición y rotación por UDP |
| 13 | Sale: `groupDisolve` al lobby | Sin jugadores, la sala se recicla | El proceso termina |

Si alguien no acepta a tiempo, su grupo sale de la cola y los demás conservan su puesto. Si cae el servidor de partida
durante la aceptación, todos vuelven a la cola y se lanza otro.

### Cliente → lobby

| Id | Nombre | Campos |
|---|---|---|
| 1 | `welcomeReceived` | slot, usuario, contraseña |
| 2 | `queueRequestForRandomMatch` | |
| 3 | `test` | |
| 4 | `quitQueue` | |
| 5 | `groupRequest` | |
| 6 | `groupDisolve` | También indica que el jugador volvió de una partida |
| 7 | `inviteFriendToGroup` | slot del amigo |
| 8 | `inviteFriendToGroupResponse` | slot de quien invitó |
| 9 | `searchFriend` | nick |
| 10 | `searchFriendResponse` | slot de quien pidió amistad |
| 11 | `gameCallResponse` | |

### Lobby → cliente

| Id | Nombre | Campos |
|---|---|---|
| 1 | `welcome` | texto, slot |
| 2 | `test` | código de error |
| 3 | `auth` | id de cuenta, nick, aceptado |
| 4 | `queueUpdate` | |
| 5 | `gameFound` | texto |
| 6 | `groupCreated` | |
| 7 | `groupDisolved` | código |
| 8 | `friendList` | cantidad y, por amigo, id, slot y nick |
| 9 | `groupInvited` | slot, texto |
| 10 | `groupInvitedResponse` | slot de quien entra, cantidad y, por miembro, slot y nick |
| 11 | `updateFriendStatus` | id de cuenta, slot, conectado |
| 12 | `updateGroupStatus` | slot de quien sale y miembros, como el 10 |
| 13 | `queueCanceled` | motivo |
| 14 | `friendRequest` | slot, texto |
| 15 | `gameCall` | puerto, **token** |
| 16 | `baseMap` | Reservado; nunca se envía |

Códigos de error: 1 general, 2 sin grupo o sin ser líder, 3 grupo disuelto, 4 jugador en un grupo, 5 jugador en cola,
6 jugador no encontrado.

### Lobby ↔ servidor de partida

| Sentido | Id | Nombre | Campos |
|---|---|---|---|
| → | 1 | `welcome` | token, sala, **aforo** |
| → | 2 | `endPointGroup` | Mapa; nunca se envía |
| ← | 1 | `welcomeReceived` | texto |

### Cliente ↔ servidor de partida

| Sentido | Mensajes |
|---|---|
| Cliente →, TCP | 1 `welcomeReceived` (id, nombre, **token**), 2 `playerMovement` (5 teclas, rotación, mira), 3 `playerShoot` (dirección), 4 `playerThrowItem` (dirección) |
| ← TCP | 1 `welcome`, 2 `spawnPlayer`, 5 `playerDisconnected`, 6 `playerHealth`, 7 `playerRespawned`, 11 `spawnProjectile`, 13 `projectileExploded` |
| ← UDP | 3 `playerPosition`, 4 `playerRotation`, 12 `projectilePosition` |
| Definidos, sin uso hoy | 8 a 10 objetos, 14 a 16 enemigos, 17 `playerGravity` |

Los campos en **negrita** son nuevos. Van al final, así que un programa anterior los ignora. `ProtocolContractTests`
comprueba en cada cambio que los números coinciden entre los tres proyectos.

## Qué estaba roto

### El tercer jugador y el «server full»

Entre marzo de 2021 y junio de 2022, el lanzamiento automático estaba comentado: el servidor de partida se abría a mano.
En ese modo `ListenServer` usaba su propio número fijo, `maxPlayers = 2`, mientras el lobby armaba salas de tres
(`abda957`). El tercero llegaba con todo en regla y se encontraba la partida llena. En `9cc57af` se subió ese 2 a 4 y la
sala bajó a dos, lo que ocultó el problema sin resolverlo.

Ahora el aforo lo manda el lobby al conectar (paso 7) y el servidor de partida lo aplica. De paso se corrigió una carrera:
dos jugadores que entraban a la vez podían recibir el mismo hueco.

### Las animaciones

Era lo último en lo que se trabajó. `animationSwitch` encendía la animación y la apagaba en la línea siguiente. Además, el
`Animator` se buscaba con una ruta que no corresponde a ningún objeto. El error resultante interrumpía el resto de
mensajes de ese fotograma, de modo que también se perdían datos de la partida.

### Lobby

| Defecto original | Ahora |
|---|---|
| Tres mensajes distintos **sin iniciar sesión** cerraban el servidor entero (reproducido) | Se corta solo esa conexión |
| Contraseñas en texto plano | PBKDF2; las existentes se convierten al iniciar sesión |
| Un `MongoClient` nuevo por operación | Uno para todo el proceso |
| El cliente decía quién era, y se le creía | La identidad es la conexión |
| Estado compartido entre hilos, con «Colección modificada» silenciada | Un solo hilo dueño del estado |
| Una cabecera TCP partida desincronizaba la conexión para siempre | Se recompone |
| El primer datagrama UDP se quedaba con el hueco de otro jugador y podía dar órdenes por él | El lobby ya no atiende UDP |
| Se podía aceptar una amistad o un grupo sin invitación | Hace falta la invitación |
| Un miembro que no era líder podía estropear la cola | Solo pone en cola el líder |
| Una desconexión dejaba restos en grupo, cola y sala | Se limpia todo y se avisa a los demás |
| La cola podía atascarse con grupos que no sumaban la sala | Busca la combinación exacta; prioridad por antigüedad |
| Las salas no se reutilizaban: tras diez partidas, ninguna más | Se reciclan |
| Ruta fija a un disco concreto para lanzar la partida | Configurable |
| Las tildes y la ñ se perdían | UTF-8 |
| No había forma de crear cuentas | `create-user` |

### Unity (sin verificar en el editor)

- El botón de aceptar partida mandaba salir de la cola.
- Al perder la conexión se intentaba cambiar de escena desde un hilo de red, algo que Unity no permite.
- En Windows, un jugador que se iba podía dejar sin UDP a todos los demás.
- Un mensaje con error descartaba los que venían detrás.
- No había salida de una partida: ahora, `F10` o la caída del servidor devuelven al menú.
- Un jugador eliminado acumulaba velocidad de caída durante los 5 segundos de espera.
- Un proyectil podía explotar dos veces.

## Seguridad

**Pendiente, por prioridad:**

1. **Las contraseñas viajan sin cifrar** entre el cliente y el lobby. Hasta resolverlo con TLS o con Mugen, solo red
   local o VPN.
2. **Una cadena con aspecto de contraseña estuvo en `LeyendsServer/DbManager.cs`.** Se quitó del código, pero sigue en el
   historial de un repositorio público. Si se usó en algún sitio, hay que cambiarla allí. No apareció ninguna otra en los
   archivos actuales ni en el historial, buscando claves privadas, credenciales de MongoDB y claves de servicios
   conocidos. El historial de 2020 (`LeyendsServer/User.cs`) sí muestra la dirección y el usuario de un clúster de
   MongoDB Atlas, con la contraseña sin rellenar. Si ese clúster sigue vivo y no se usa, conviene borrarlo.
3. **Las cuentas que no vuelvan a entrar conservan la contraseña en texto plano** en la base de datos. Cuando pase un
   tiempo prudente conviene borrar esas contraseñas y pedir una nueva.
4. **No hay límite de intentos** por IP ni por cuenta. Cincuenta conexiones sin iniciar sesión llenan el lobby durante
   30 segundos.
5. **MongoDB no lleva usuario** en la configuración de fábrica. Debe seguir escuchando solo en `127.0.0.1`.
6. El token de partida evita que entre quien no fue convocado, pero no distingue entre los convocados: uno podría usar
   el nombre de otro.

## Compilados y restos

- `bin`, `obj` y `.vs` están fuera del control de versiones.
- **`GameServerSln/` y `GameClientSln/` siguen en el repositorio.** Son solo salida de Unity, pero el lobby original
  lanzaba `UnityGameServer.exe` desde una carpeta llamada `GameServerSln`. En git les faltan los `.exe` y `.dll`, así que
  nadie puede ejecutarlos desde un clon. Quitarlos borraría esos archivos de la copia del dueño al actualizar. Si no
  hacen falta, este comando los saca de git y los deja en el disco de quien lo ejecuta:

  ```bash
  git rm -r --cached GameServerSln GameClientSln
  ```

- `LeyendsServer/Rooms/Procedural.cs` genera un mapa que hoy nadie pide. Se conserva porque es parte de la idea original.

## Plan por etapas

1. **Comprobar en Unity** lo que marca [verificar-en-unity.md](verificar-en-unity.md). Todo lo demás depende de esto.
2. **Terminar el ciclo de partida**: condición de victoria, resultado y vuelta automática al menú.
3. **Encender la idea propia de Core.** El mapa cúbico y la gravedad por zonas: poner `ZoneManager` en `Game.unity` y
   `ZoneManagerC` en `Main.unity`, y recuperar `Player.UpdateState`, que está comentado. `Player` calcula hoy la caída
   siempre hacia abajo, así que habrá que adaptarla a la gravedad de cada zona.
4. **Mugen**: seguir [transporte.md](transporte.md). Con cifrado, y antes de cualquier prueba por internet.
5. **Cuentas**: registro desde el cliente, límite de intentos y retirada de las contraseñas antiguas.
6. **Enemigos y objetos**, cuyo código ya existe en ambos lados.
7. **Igualar la versión de Unity** de cliente y servidor. Hacerlo desde el editor, en un cambio aparte.
