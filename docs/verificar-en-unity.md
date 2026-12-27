# Qué comprobar en Unity

**Sin verificar en Unity.** Los cambios de `GameClient` y `UnityGameServer` se hicieron sin editor. Lo que sí se comprobó:

- Los scripts de ambos proyectos compilan contra los ensamblados de referencia de Unity 2021.3.
- El código de red de los dos proyectos se ejecutó fuera de Unity, con un sustituto mínimo del motor y contra el lobby
  real. El servidor de partida, con 2, 3 y 5 clientes simulados; el cliente, con 3 a la vez. Siempre dos partidas seguidas.

Nada de escenas, físicas, animaciones o interfaz está probado. No se tocó ninguna escena, prefab ni versión de Unity.

## Preparación

1. Abre `UnityGameServer` con Unity 2020.1.6f1 y `GameClient` con 2021.3.0f1. En la consola de cada uno no debe haber
   errores rojos.
2. Levanta MongoDB y el lobby, y crea tres cuentas, como explica el [README](../README.md).
3. Compila `GameClient` para tener varios clientes: uno en el editor y los demás desde el ejecutable.

## Pruebas

Marca cada una. Si falla, copia la consola del cliente, la de `UnityGameServer` y la del lobby.

**1. Mensajes de inicio de sesión** (`LoginClient`, `TCP`, `LoginUIManager`)
- [ ] Con el lobby apagado, entrar muestra «Sin conexión con el servidor» y el botón vuelve a aparecer.
- [ ] Con una contraseña mala se lee «Invalid credentials» y se puede reintentar sin reiniciar.
- [ ] Con la buena se llega al menú.
- [ ] Cerrar sesión devuelve al inicio, y se puede volver a entrar.
- [ ] Si cierras el lobby estando en el menú, el cliente vuelve solo a la pantalla de inicio.

**2. Amigos y grupo** (`LoginHandler`, `AlertManager`)
- [ ] Un cliente busca al otro por su nick, el otro acepta y ambos se ven en la lista.
- [ ] El invitado acepta el grupo, va a Inicio y vuelve a Jugar: sigue en el grupo y no aparece «Jugador en un grupo».
- [ ] Una invitación sin responder desaparece a los 10 segundos, también si antes aceptaste otra.

**3. Aceptar partida** (`UIFindGame.AceptQueue`)
- [ ] El aviso de partida encontrada y el botón de aceptar llevan a los dos jugadores a la partida.

**4. Tres jugadores, el fallo de 2022** (`HostClients`, `HandleServerMsg`)
- [ ] Arranca el lobby con `CORE_Matchmaking__PlayersPerRoom=3`, abre `UnityGameServer` a mano y entra con tres clientes.
      Los tres se ven entre sí. No se cambia nada en `ListenServer`: el número llega del lobby.

**5. Animaciones** (`AnimatorManager`)
- [ ] Al moverse, cada personaje camina; al parar, vuelve al reposo. Con dos jugadores remotos, cada uno se anima según
      su propio movimiento.
- [ ] La consola no muestra `NullReferenceException` en `AnimatorManager.Awake`.

**6. Combate** (`Player`, `Projectile`)
- [ ] Un jugador eliminado reaparece a los 5 segundos y cae con normalidad, sin atravesar el suelo.
- [ ] Un proyectil quita vida una sola vez por explosión.

**7. Salir y repetir** (`ClientModel`, `GameManager`, `PlayerController`)
- [ ] `F10` devuelve al menú. Los demás dejan de ver a ese jugador.
- [ ] Desde el menú se le puede invitar a un grupo y jugar una segunda partida sin reiniciar nada.
- [ ] Si se cierra un cliente de golpe, los demás siguen moviéndose.

**8. Lobby que abre las partidas** (`ListenServer`)
- [ ] Compila `UnityGameServer` y pon la ruta del ejecutable en `GameServer:ExecutablePath`. Al arrancar el lobby se abre
      el proceso, la partida funciona y el proceso se cierra al terminar o al apagar el lobby.

**9. Tildes y eñes** (`Packet`)
- [ ] Una cuenta con el nick `Ñandú` se ve bien en el menú y en la partida.

**10. Dos equipos** (`LoginClient`, `ClientModel`, `HostClients`)
- [ ] En el segundo equipo, `GameClient.exe -ip <dirección del lobby>` inicia sesión y entra en la partida.
- [ ] Los dos se ven moverse. Si entran pero nadie se mueve, falta abrir el UDP del puerto de sala más 10000.
