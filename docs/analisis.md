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
| 12 | `udpHello` con el token, por UDP, hasta recibir algo | | Aprende a qué dirección mandar |
| 13 | Teclas por TCP | | Posición y rotación por UDP |
| 14 | Sale: `groupDisolve` al lobby | Sin jugadores, la sala se recicla | El proceso termina |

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
| Cliente →, UDP | 5 `udpHello` (**token**) |
| Definidos, sin uso hoy | 8 a 10 objetos, 14 a 16 enemigos, 17 `playerGravity` |

Lo que va en **negrita** es nuevo, igual que `udpHello`. El cliente y el servidor de partida deben actualizarse a la vez:
sin el saludo UDP no llegan posiciones. `ProtocolContractTests`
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
| Cada cambio de estado enviaba a los amigos la lista de amigos de esa persona, que el cliente ni leía | Solo id, slot y conectado |
| No había forma de crear cuentas | `create-user` |

### Unity (sin verificar en el editor)

- El botón de aceptar partida mandaba salir de la cola.
- Al perder la conexión se intentaba cambiar de escena desde un hilo de red, algo que Unity no permite.
- La dirección de la partida era siempre el propio equipo, así que no se podía jugar entre dos PC. Ahora es la del lobby, y
  se elige con `-ip`.
- El destino UDP se tomaba de la conexión TCP, y detrás de un router el puerto no coincide. Ahora sale de `udpHello`,
  validado con el token y con la misma IP que el TCP.
- Cada disparo restaba un objeto al jugador, aunque disparar no gasta objetos.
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

- `LeyendsServer/Rooms/Procedural.cs` genera un terreno que nadie pide: `baseMap` ya estaba desactivado en 2022. Se conserva
  por ser parte de la idea original. Si se recupera, hay que generar el terreno una sola vez por sala y mandar el mismo a
  todos: cada llamada a `GetVertices()` da uno distinto.
- La base de los dos proyectos de Unity es de Tom Weiland, con licencia MIT, y su texto se había borrado en 2020
  (`b60159c`). Está repuesto en `GameClient/Licence.txt` y `UnityGameServer/Licence.txt`.

## Plan por etapas

**Es una propuesta: nada de esta lista está implementado.** Antes de empezar, hay que comprobar en Unity lo que marca
[verificar-en-unity.md](verificar-en-unity.md).

1. **Gravedad por caras**, lo que hace distinto a Core. Existió en abril de 2021 (`f45eca0`): cada cara del cubo tenía su
   zona y el jugador giraba hacia ella. Se apagó en febrero de 2022 (`f929774`), al cambiar el `Rigidbody` por un
   `CharacterController`, cuya cápsula siempre está vertical y no se orienta a otras caras. Hay que decidir entre volver a
   un `Rigidbody` o escribir un controlador propio. Después, poner `ZoneManager` en `Game.unity` y `ZoneManagerC` en
   `Main.unity`, y recuperar `Player.UpdateState`.
2. **Puntaje y fin de partida.** Hoy la partida no termina nunca. **El objetivo del juego está por decidir y le toca al
   dueño**; de él dependen el puntaje y el final.
3. **Mugen**, entrando por las funciones de envío: ver [transporte.md](transporte.md). Con cifrado, y antes de cualquier
   prueba por internet. Requiere subir antes `UnityGameServer` de Unity 2020.1.6f1 a 2021.3, porque Mugen es
   `netstandard2.1`. La subida se hace desde el editor y en un cambio aparte.
4. **Salas con código**, para jugar con quien uno quiera sin pasar por la cola.

Sin orden fijado: registro de cuentas desde el cliente, límite de intentos, retirada de las contraseñas antiguas, y
enemigos y objetos, cuyo código ya existe en ambos lados.
