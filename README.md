# ClaudeBridge — plugin de Editor de AGS controlable desde Linux

Plugin **de Editor** de Adventure Game Studio (no de motor/runtime) que expone un
bridge HTTP local para crear y editar personajes, sprites y rooms del proyecto
`tosti-aventura` directamente desde Linux, sin usar la GUI de Windows a mano.

Estado: **compilado, instalado, y la mayoría de los comandos verificados contra
el proyecto real** (`ping`, `list_characters`, `list_rooms`, `create_character`,
`create_sprite`, `load_room`, `edit_room_hotspot`, `edit_room_region`). Los
agregados más recientes (`edit_character`, `delete_character`, `delete_sprite`,
`get_room_details`, `list_sprites`, `get_sprite_info`, `list_scripts`,
`add_script`, `reorder_script`) están implementados pero **todavía no
probados**. `create_room` sigue **experimental** (ver su sección) y quedó
bloqueado por el clasificador de auto-mode de Claude Code sin verificar.

## Cómo funciona

AGS tiene dos tipos de plugin completamente distintos:

- **Plugin de motor**: una DLL nativa que carga el *juego compilado* en runtime y
  agrega funciones a AGScript. No es esto.
- **Plugin de Editor**: una DLL **.NET** que carga el propio Editor (WinForms,
  .NET Framework) al arrancar. Esto es lo que construimos acá.

El Editor escanea `ags*.dll` en su propia carpeta de instalación al arrancar
(`PluginsComponent.cs` en
[`adventuregamestudio/ags`](https://github.com/adventuregamestudio/ags/blob/master/Editor/AGS.Editor/Components/PluginsComponent.cs)):

- Si el nombre empieza con `ags.` pero NO con `ags.plugin.` → se ignora.
- Si empieza con `ags.plugin.` → se carga como **plugin de editor** (.NET): busca
  una clase que implemente `AGS.Types.IAGSEditorPlugin` con un constructor
  `(IAGSEditor)`, y la instancia.
- Cualquier otro `ags*.dll` → se intenta cargar como plugin de motor (nativo).

Por eso el ensamblado se llama exactamente `ags.plugin.claudebridge.dll`.

Una vez instanciado (`ClaudeBridgePlugin.cs`), el plugin levanta un
`System.Net.HttpListener` en `http://localhost:48765/` (loopback, dentro del
mismo proceso del Editor) y despacha comandos JSON contra la instancia real de
`IAGSEditor` que le pasó el Editor. Si ese puerto ya está tomado (por ejemplo,
porque hay otro Editor abierto al mismo tiempo), prueba los siguientes puertos
(`48766`, `48767`, ...) en vez de fallar — ver "Varias instancias abiertas a
la vez" más abajo.

### Por qué el prefijo tiene que ser literalmente `localhost`

`HttpListener` en Windows requiere una reserva de URL ACL (y por lo tanto
privilegios de administrador) para escuchar en `http://+:puerto/`,
`http://*:puerto/` o una IP/hostname arbitrario — **excepto** para el prefijo
literal `http://localhost:puerto/`, que está exento. Por eso el código usa
`"localhost"` y no `"127.0.0.1"` ni `"+"`.

## Requisitos

- AGS Editor **3.6.2** (el proyecto está guardado con `EditorVersion="3.6.2.20"`
  en `Game.agf` — la versión 3.6.0 que también está instalada en la misma PC no
  es la que importa).
- .NET Framework 4.6 (ya viene con cualquier instalación de AGS 3.6.x, no hace
  falta instalar nada en la Windows).
- Para compilar en Linux: .NET SDK 8 (`~/.dotnet`, instalado sin sudo vía
  `dotnet-install.sh`, no vía `apt`).

## Estructura del proyecto

```
ags-editor-plugin/
├── ClaudeBridge.csproj      # SDK-style, TargetFramework net46
├── ClaudeBridgePlugin.cs    # IAGSEditorPlugin: arranca/para el BridgeServer
├── BridgeServer.cs          # HttpListener + loop del hilo + JSON in/out
├── Commands.cs              # Un método por acción (ping, create_character, ...)
├── NativeInterop.cs         # Reflection hacia AGS.Editor.NativeProxy/AGSEditor
└── lib/AGS.Types.dll        # Referencia (copiada de la instalación real de AGS)
```

Solo se referencia `AGS.Types.dll` en tiempo de compilación (las interfaces
públicas: `IAGSEditor`, `IGame`, `Character`, `Room`, etc.). Las clases internas
del namespace `AGS.Editor` (`NativeProxy`, `Factory`, `RoomsComponent`) viven
dentro de `AGSEditor.exe` y se tocan por **reflection** en runtime, porque no
hace falta (ni conviene) referenciar el `.exe` del Editor para compilar.

## Compilar

```bash
export PATH="$HOME/.dotnet:$PATH"
cd ~/projects/tosti/ags-editor-plugin
dotnet build -c Release
# genera bin/Release/net46/ags.plugin.claudebridge.dll
```

## Instalar

Copiar el DLL compilado a la carpeta de instalación del Editor **3.6.2** (vía el
mount SSHFS de la PC Windows):

```bash
cp bin/Release/net46/ags.plugin.claudebridge.dll \
  "/home/kodear/mnt/tosti-adventure/C:/Program Files (x86)/Adventure Game Studio 3.6.2/"
```

El plugin se carga solo al **abrir** el Editor — si recompilás, hay que cerrar y
volver a abrir el Editor para que tome el DLL nuevo (no hace falta cerrar el
proyecto `.agf`, solo el proceso del Editor).

### Cerrar/copiar/reabrir sin intervención manual

`remote-control.sh` automatiza ese ciclo por SSH (guarda si el bridge responde,
cierra el proceso, copia el DLL nuevo, y reabre el Editor con `tosti-aventura`
cargado):

```bash
./remote-control.sh status
./remote-control.sh install bin/Release/net46/ags.plugin.claudebridge.dll
```

Si el bridge no responde al momento de cerrar (por ejemplo, el Editor
crasheó) aborta en vez de arriesgar perder cambios sin guardar — pasar
`--force` como segundo argumento para cerrar igual.

**Por qué no alcanza con `start` por SSH**: el `sshd` de esa máquina corre
como servicio, en una sesión de Windows sin escritorio (no hay "window
station" asociada) — cualquier app con ventana lanzada así directamente no
aparece nunca, ni siquiera tira error (se probó con `notepad.exe`: `start`
devuelve éxito pero el proceso ni queda en `tasklist`). La solución es
`schtasks /create ... /it /ru <usuario> /f` seguido de `/run`: la bandera
`/it` ("run only if user is logged on interactively") hace que la tarea se
ejecute en la sesión de escritorio real del usuario logueado, no en la del
servicio — ahí sí abre la ventana. Se crea la tarea, se dispara, y se borra
al toque (no queda persistente).

### Verificar que cargó

`Help > About` (Ayuda > Acerca de) en el Editor debe listar
`ags.plugin.claudebridge.dll` bajo "Editor plugins loaded". Si no aparece, mirar
si tiró un error al abrir el Editor (excepción no atrapada en el constructor del
plugin) — `PluginsComponent` atrapa y muestra cualquier excepción en un diálogo.

## Varias instancias abiertas a la vez

Cada instancia del Editor que carga el plugin registra un archivo en
`%TEMP%\ClaudeBridge\instances\<puerto>.json` (Windows) con
`{"port", "project", "pid", "startedAt"}`, donde `project` es el
`DirectoryPath` del juego que tiene cargado esa instancia. Esa carpeta es
visible desde Linux por el mismo mount SSHFS del proyecto (típicamente en
`.../C:/Users/tostiok/AppData/Local/Temp/ClaudeBridge/instances/`). Antes de
asumir el puerto `48765`, listar esos archivos para saber en qué puerto quedó
la instancia que se quiere controlar — el archivo se borra solo si esa
instancia cerró el Editor de forma limpia.

## Autenticación (token de acceso)

El bridge aparece como un nodo propio ("ClaudeBridge") en el árbol del
proyecto del Editor — no es el nodo nativo "Plugins" (ese es para plugins de
motor/runtime, `AGS.Types.Plugin`, un mecanismo completamente distinto; el
plugin de Editor solo se lista en `Help > About`, ver sección de arriba).
Haciendo click en ese nodo se abre un panel con:

- El puerto activo del bridge.
- El token de acceso actual (o `(sin generar)`).
- Un botón "Generar nuevo token".
- Un checkbox "Requerir token para conectarse".

El token se persiste en `%APPDATA%\ClaudeBridge\config.json` — **fuera** de la
carpeta del proyecto, para no terminar commiteado por accidente junto con
`Game.agf`.

Mientras el checkbox esté apagado (el default), el comportamiento es igual
que antes: cualquier proceso que llegue a loopback puede hablarle al bridge
sin credenciales. Antes de tunelear el puerto para que otro usuario lo use,
conviene generar un token y activar el checkbox. Con el requisito activo:

- El protocolo JSON (`POST /`) exige el header `Authorization: Bearer <token>`.
- La página del afinador (`GET /`, `/tuner`) y sus assets (`/assets/*`) aceptan
  el token como query string (`?token=...`) además del header, para poder
  abrirla pegando la URL en el navegador — su JS reenvía ese mismo token como
  header en sus propios `fetch`.
- Un request sin el token correcto recibe `401` con
  `{"ok": false, "error": "Token invalido o faltante."}`.

## Conectarse desde Linux

El bridge solo escucha en loopback de la Windows, así que hace falta un túnel
SSH (mismo host que usa el mount SSHFS) al puerto que le tocó a la instancia
que se quiere usar (ver sección anterior):

```bash
ssh -f -N -L 48765:localhost:48765 tostiok@desktop-ck034iu.local
```

Después, pegarle con cualquier cliente HTTP:

```bash
curl -sS -X POST http://localhost:48765/ \
  -H "Content-Type: application/json" \
  -d '{"action":"ping"}'
```

## Protocolo

POST a `http://localhost:48765/` con body:

```json
{"action": "nombre_accion", "args": {"clave": "valor"}}
```

Respuesta:

```json
{"ok": true, "result": {...}}
```
o
```json
{"ok": false, "error": "mensaje"}
```

## Comandos

### `ping` — verificado ✅

Sin args. Devuelve versión del Editor, carpeta del juego, cantidad de
personajes/rooms y la room cargada actualmente (o `null`).

```bash
curl -sS -X POST http://localhost:48765/ -d '{"action":"ping"}'
```

### `list_characters` — verificado ✅

Sin args. Lista todos los personajes (`id`, `scriptName`, `realName`,
`startingRoom`, `startX`, `startY`, `normalView`).

### `list_rooms` — verificado ✅

Sin args. Lista todas las rooms (`number`, `description`).

### `create_character` — verificado ✅

```json
{"action": "create_character", "args": {
  "scriptName": "cPruebaBridge",
  "realName": "Prueba Bridge",
  "normalView": 0,
  "startingRoom": -1,
  "startX": 160,
  "startY": 120
}}
```
Solo `scriptName` es obligatorio. El ID lo asigna el plugin como
`max(ID existente) + 1` (no hay un método público "próximo ID libre" en la API).
Falla si ya existe un personaje con ese `scriptName`.

**Ojo con `normalView`**: si dejás el default (`0`) y la sala/juego no tiene una
View 0 real, el compilador de AGS tira `Character N has invalid normal view` —
pasó exactamente eso probando este comando. Pasar siempre un `normalView` que
exista de verdad, o arreglarlo después con `edit_character`.

### `edit_character` / `delete_character` — sin probar ⚠️

```json
{"action": "edit_character", "args": {"scriptName": "cPruebaBridge", "normalView": 12}}
```
```json
{"action": "delete_character", "args": {"scriptName": "cPruebaBridge"}}
```
Identifican al personaje por `id` o por `scriptName` (uno de los dos). `edit_character`
acepta cualquier combinación de `realName`, `normalView`, `speechView`, `idleView`,
`startingRoom`, `startX`, `startY` — solo actualiza lo que venga presente en `args`.

### `list_sprites` / `get_sprite_info` — sin probar ⚠️

```json
{"action": "list_sprites"}
```
Recorre recursivamente `IGame.Sprites` y devuelve cada sprite con su
`folderPath` armado (`"Carpeta/Subcarpeta"`), `width`, `height`. Para uno solo:

```json
{"action": "get_sprite_info", "args": {"spriteNumber": 177}}
```
Acá `folderName` es solo el nombre de la carpeta inmediata (no el path
completo) — usa `list_sprites` si necesitás el path armado.

**Sobre mover un sprite de carpeta**: en AGS las carpetas de sprites son
puramente organizativas (el árbol del Sprite Manager); `Sprite.Number` es fijo
desde que se crea y no cambia al reorganizar carpetas — la propia API tiene un
método `FindFolderThatContainsSprite(int spriteNumber)` que busca la carpeta *a
partir* del número, lo cual solo tiene sentido si el número es estable.

### `create_sprite` — verificado ✅ / `replace_sprite`, `delete_sprite` — sin probar ⚠️

```json
{"action": "create_sprite", "args": {
  "imagePath": "C:\\ruta\\completa\\en\\la\\Windows\\imagen.png",
  "folderPath": "Opcional/Subcarpeta",
  "transparency": "LeaveAsIs",
  "useAlphaChannel": true
}}
```
`imagePath` tiene que ser una ruta **de Windows** (el proceso corre en la
Windows). `transparency` acepta cualquier valor de
`AGS.Types.SpriteImportTransparency` (`PaletteIndex0`, `TopLeft`, `BottomLeft`,
`TopRight`, `BottomRight`, `LeaveAsIs`, `NoTransparency`, `PaletteIndex`).
`folderPath` crea las subcarpetas de sprites que falten. `replace_sprite` es
igual pero con `spriteNumber` en vez de `folderPath`. `delete_sprite` solo
necesita `spriteNumber` — falla con un error claro si el sprite está en uso
en algún lado (`SpriteInUseException` de AGS).

### `list_scripts` / `add_script` / `reorder_script` — sin probar ⚠️

```json
{"action": "list_scripts"}
```
Devuelve el árbol de módulos de script del proyecto en su orden real, con
`index`, `name`, `scriptFile`, `headerFile`.

```json
{"action": "add_script", "args": {"name": "CL_Shadow"}}
```
Registra un módulo cuyo `CL_Shadow.asc`/`CL_Shadow.ash` **ya están en la
carpeta del juego en disco** (esto NO los crea ni los copia — hay que dejarlos
ahí antes, por ejemplo por SSHFS) como parte del proyecto (`Game.agf`), sin
pasar por "Add Existing Item" a mano en el Editor. Acepta un `index` opcional
(default `-1` = al final del árbol).

```json
{"action": "reorder_script", "args": {"name": "CL_Shadow", "index": -1}}
```
Mueve un módulo **ya registrado** a una posición absoluta del árbol. `index`
se evalúa después de sacarlo de su posición vieja (`-1` = al final).

**Por qué el default es "al final" y no "al principio"**: el orden del árbol
de scripts define dos cosas invisibles desde el código — qué APIs ve cada
módulo (solo las de los que están *arriba*) y quién gana cuando dos escriben la
misma propiedad. El Editor inserta un módulo nuevo en la posición **0** por
defecto, donde no ve nada y pierde todas las peleas — por eso acá el default es
`-1` (al final), lo opuesto al comportamiento nativo del Editor. Ver memoria
`ags-pipeline-gotchas` del proyecto para el detalle completo de esta trampa.

### `load_room` / `get_room_details` — sin probar ⚠️ (`load_room` con `edit_room_*` sí está verificado)

```json
{"action": "load_room", "args": {"roomNumber": 7}}
```
Carga la room en el Editor (equivalente a doble click en el árbol del
proyecto). Hace falta antes de `edit_room_hotspot`/`edit_room_region`/
`get_room_details`.

```json
{"action": "get_room_details"}
```
Devuelve `hotspots`/`regions`/`objects` de la room **ya cargada**, con sus
propiedades clave (nombre, descripción, tinte, posición, sprite). Incluye
**todos** los slots hasta el máximo de AGS (`Room.MAX_HOTSPOTS`=50,
`MAX_REGIONS`=16, etc.), no solo los que están realmente dibujados en la sala
— los no usados aparecen con sus valores default. Pensado para no tener que
adivinar un `hotspotId`/`regionId` antes de editarlo.

### `edit_room_hotspot` / `edit_room_region` — verificado ✅

Operan sobre la room **ya cargada** (`load_room` primero). Si se pasa
`roomNumber` en los args, se valida contra la room actualmente cargada.

```json
{"action": "edit_room_hotspot", "args": {
  "hotspotId": 3, "name": "hDoorRight", "description": "Puerta derecha",
  "walkToX": 500, "walkToY": 900
}}
```
```json
{"action": "edit_room_region", "args": {
  "regionId": 2, "tintEnabled": true,
  "tintRed": 40, "tintGreen": 30, "tintBlue": 60,
  "tintSaturation": 60, "tintLuminance": 0, "lightLevel": 0
}}
```
Ojo con los nombres: la API de **diseño** (`AGS.Types.RoomRegion`) no se llama
igual que la API de **script** en runtime (`Region` en AGScript) — acá es
`UseColourTint`/`RedTint`/`GreenTint`/`BlueTint`, no `TintEnabled`/`TintRed`/...
(eso último es el nombre en AGScript, cosa que confundí al principio y corregí
leyendo `RoomRegion.cs` del repo real).

### `create_room` — EXPERIMENTAL, sin probar ⚠️⚠️

```json
{"action": "create_room", "args": {"roomNumber": 20, "width": 1920, "height": 1080}}
```

No hay ningún método público para crear una room nueva en la API de AGS (no
existe un `CreateNewRoom()` como sí existe `IGame.CreateNewView()`). Esta acción
reconstruye a mano la lógica real de `RoomsComponent.CreateNewRoom()` /
`CreateEmptyRoom()` (código fuente de `adventuregamestudio/ags`) usando solo
API pública para armar el objeto `Room`, pero el único paso que efectivamente
escribe el binario `.crm` (`Factory.NativeProxy.SaveDefaultRoom(room)`) es
`internal`, así que se invoca por **reflection** (`NativeInterop.SaveDefaultRoom`).

Pasos que hace, en orden:
1. Valida que no exista ya la room ni archivos `roomN.*` sueltos en disco.
2. Arma el `Room` con los defaults del juego (`Settings.CustomResolution`,
   `DefaultRoomMaskResolution`, `ColorDepth`, etc.), igual que el Editor.
3. `NativeInterop.SaveDefaultRoom(room)` — escribe el `.crm` en blanco (mismo
   código nativo que usa el Editor, por reflection).
4. Escribe `roomN.asc` con el placeholder `// room script file`.
5. Agrega el `UnloadedRoom` a `IGame.Rooms` (in-memory).
6. Intenta refrescar el árbol del proyecto (`NativeInterop.TryRefreshRoomsTree`,
   best-effort).
7. Intenta guardar el juego (`NativeInterop.TrySaveGame`, best-effort, también
   por reflection porque `AGSEditor.SaveGameFiles()` es `internal`).

**Si el paso 7 falla** (la respuesta trae `"gameSaved": false` y un
`"warning"`), los archivos `.crm`/`.asc` ya están en disco pero la room **no
está registrada en `Game.agf`** — hay que abrir el Editor y guardar a mano
(Ctrl+S) antes de cerrar el proyecto, o se pierde la referencia (aunque los
archivos queden huérfanos en el disco).

**Lo que esto NO puede hacer**: pintar máscaras (walkable areas, regiones,
hotspots) ni importar un background — `IRoomController` solo expone
`GetAreaMaskPixel` (lectura). Una room creada así arranca con las máscaras en
blanco que pone `SaveDefaultRoom`; el diseño real de la sala (fondo, áreas
caminables, hotspots) sigue necesitando el Editor visual.

### `save_game` — sin probar ⚠️

Sin args. Igual al paso 7 de `create_room` pero standalone — intenta forzar un
guardado del juego por reflection. Devuelve `{"saved": true/false, "warning": ...}`.

## Limitaciones conocidas

- **No hay API pública para crear rooms** ni para pintar sus máscaras — ver
  `create_room` arriba. Esta es la parte más frágil de todo el bridge: depende
  de nombres de miembros `internal` de `AGSEditor.exe` que podrían cambiar en
  una versión futura de AGS (fallaría con una excepción clara, no en silencio).
- El token de acceso (ver "Autenticación" arriba) es opcional y viaja sin TLS
  — sigue asumiendo que el bridge solo es alcanzable via el túnel SSH a
  loopback, nunca expuesto directo en la red.
- Un solo request a la vez de forma efectiva (el loop del `HttpListener` es
  secuencial); no es un problema para este uso pero no está pensado para
  concurrencia.
- No se probó qué pasa si se llama una acción de escritura mientras el usuario
  tiene el Editor con foco/está editando algo a mano al mismo tiempo.
- El DLL queda bloqueado por Windows mientras el Editor está corriendo (lo
  tiene cargado en memoria) — para actualizar el plugin hay que cerrar el
  Editor, copiar el DLL nuevo, y volver a abrirlo. No hay forma de hacer un
  "hot reload".
- Si el agente que llama al bridge corre bajo el auto-mode de Claude Code, el
  clasificador puede bloquear el `curl` en sí (no el bridge) para acciones que
  lee como mutaciones sensibles — pasó con `edit_room_hotspot`/`edit_room_region`
  (se resolvió agregando una regla de permiso `Bash(curl * http://localhost:48765/*)`
  en `.claude/settings.local.json`) y volvió a pasar con `create_room` **a pesar**
  de esa misma regla, sugiriendo que esa acción puntual cae en un nivel más
  estricto del clasificador (probablemente por crear archivos nuevos en vez de
  editar existentes). El agente no debe intentar esquivar el clasificador
  reformulando el comando — si bloquea, hay que pedirle al usuario que ajuste
  permisos o lo corra él mismo.

## Historial

Investigado y construido en una sesión leyendo directamente el código fuente de
[`adventuregamestudio/ags`](https://github.com/adventuregamestudio/ags) (no
documentación de terceros) para confirmar qué es API pública real vs. qué
necesita reflection. Ver memoria `ags-editor-claude-bridge` del proyecto para el
resumen y `proyecto-real-es-ags-tosti-aventura` para contexto general del
proyecto AGS.
