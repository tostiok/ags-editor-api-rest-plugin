# Cómo usar la REST API de AGS (para un agente)

Referencia operativa rápida. Para arquitectura/instalación/build ver `README.md`
en este mismo directorio — esto es solo lo necesario para *usar* el bridge ya
instalado, sin tener que releer el resto.

## 0. Precondición: descubrir el puerto y levantar el túnel SSH

Si hay un solo Editor abierto, casi siempre está en el puerto base `48765`. Pero
si hay **varios Editores abiertos a la vez** (por ejemplo, uno donde el usuario
trabaja a mano y otro para que este bridge lo use), cada instancia prueba
puertos siguientes (`48766`, `48767`, ...) cuando el anterior ya está tomado —
no asumir `48765` sin chequear.

Cada instancia deja un archivo en
`%TEMP%\AgsRestApi\instances\<puerto>.json` (Windows) — accesible por el
mismo mount SSHFS que el proyecto, típicamente en
`.../C:/Users/tostiok/AppData/Local/Temp/AgsRestApi/instances/`. Cada
archivo tiene `{"port", "project", "pid", "startedAt"}`, donde `project` es
`DirectoryPath` del juego cargado en esa instancia. Listar esos archivos para
saber qué puerto corresponde al proyecto/instancia que se quiere controlar
(un archivo desaparece solo si esa instancia cerró el Editor limpiamente; si
quedó huérfano por un cierre abrupto, se sobreescribe solo la próxima vez que
alguien tome ese mismo puerto).

Una vez identificado el puerto, verificar/levantar el túnel (mismo host que
el mount SSHFS):

```bash
curl -sS --max-time 3 http://localhost:PUERTO/api/ping \
  || ssh -f -N -L PUERTO:127.0.0.1:PUERTO tostiok@desktop-ck034iu.local
```

**El destino del túnel va a `127.0.0.1`, no a `localhost`** (medido: con
`-L PUERTO:localhost:PUERTO` el `localhost` lo resuelve la Windows y la conexión
muere del lado remoto). El síntoma engaña, porque `curl` conecta bien contra el
extremo local del túnel y recién después reporta `Empty reply from server`, que
parece un bridge roto. Mismo gotcha que G10 de `docs/spec-runtime-game-api.md`,
que lo documenta para el túnel al juego.

Si el ping sigue fallando después de levantar el túnel, el Editor de AGS no está
abierto en la Windows (el plugin solo corre mientras el Editor está abierto) —
avisarle al usuario, no asumir que se puede abrir el Editor de forma remota.
Ojo con un caso intermedio: si el Editor está abierto pero fue reabierto,
`netstat` puede mostrar el puerto en `LISTENING` bajo el PID 4 (`http.sys`, la
reserva del kernel) sin que haya nadie atendiendo, y el archivo de instancia
queda con el PID viejo. Comparar el `pid` del `.json` contra
`tasklist | findstr AGSEditor` antes de dar por muerto el bridge.

## 0.1 Claves de acceso

El panel **REST API** en el árbol del proyecto del Editor permite crear varias
claves, cada una con permiso `read` o `write`. Por default la clave **es
obligatoria**, así que todo request la necesita:

```bash
curl -sS -H "Authorization: Bearer <clave>" http://localhost:48765/api/rooms
# Los GET de imágenes/página no pueden mandar headers: usar ?token=<clave>
```

- `read` → solo `GET` en la API REST. Cualquier otro verbo da **403** (no 401:
  la clave es válida, falta permiso).
- `write` → todo.
- Sin clave o con clave inválida → **401**.
- Sin ninguna clave creada la API está **cerrada**: responde 401 a todo, con un
  mensaje que dice que hay que crear una desde el panel.
- Si en el panel se destilda *"Require an access key to connect"*, la API
  responde **sin clave y con permiso de escritura** (las claves existentes ni se
  miran). Un 401 con un `Authorization` correcto y un 200 sin ningún header son
  las dos señales de en qué modo está.

`fine` (permisos por recurso) está reservado pero **no implementado**: una clave
con ese scope en el config se trata como `read`.

## 1. Protocolo: API REST (recomendado)

Todo cuelga de `/api/`. El status HTTP es la señal principal (200 OK, 201
creado, 400 args inválidos, 404 no existe, 405 verbo no permitido, 409 ya
existe, 500 error interno) y el body trae el recurso directo, o
`{"error": "..."}` si algo falló.

**`GET /api/doc`** (con clave) devuelve esta misma referencia en JSON —
métodos, paths, args de cada body y las limitaciones conocidas (§5, §4) — sin
tener que leer este archivo ni el código C#. La tabla y las notas de abajo
siguen sirviendo como contexto operativo (gotchas de puerto, nombres de
campos), pero para "qué endpoints/args existen" preferir el endpoint.

```bash
curl -sS http://localhost:48765/api/rooms
curl -sS -X PUT http://localhost:48765/api/rooms/7/objects/1 -d '{"x":-200}'
```

| Recurso | Endpoints |
|---|---|
| Estado | `GET /api/ping` |
| Rooms | `GET/POST /api/rooms` · `GET /api/rooms/{n}` · `GET /api/rooms/current` |
| | `POST /api/rooms/{n}/export-assets` · `POST /api/rooms/{n}/background` (§5.1) |
| | `POST /api/rooms/{n}/masks/{mask}/{fill-rect\|fill\|line}` (§5.1) |
| Objetos/hotspots/regiones | `GET /api/rooms/{n}/{objects\|hotspots\|regions}` |
| | `GET/PUT /api/rooms/{n}/{objects\|hotspots\|regions}/{id}` |
| Personajes | `GET/POST /api/characters` · `GET/PUT/DELETE /api/characters/{idOrScriptName}` |
| Sprites | `GET/POST /api/sprites` · `GET/PUT/DELETE /api/sprites/{n}` |
| Scripts | `GET/POST /api/scripts` · `PUT/DELETE /api/scripts/{name}` (PUT = reordenar) |
| Views | `PUT /api/views/{id}/loops/{loopId}/frames` |
| Proyecto | `POST /api/project/save` (`/api/game/*` queda reservado para el juego en ejecución) |
| Escape hatch | `POST /api/generic/{get\|set\|call}` (reflection, ver §7) |

Notas de uso:

- **No hay `load_room`**: las rutas que necesitan la room la cargan solas, así
  el cliente no arrastra estado. `GET /api/rooms/7/objects` funciona sin
  importar qué room tenía abierta el Editor. La única excepción es
  `GET /api/rooms/current`, que devuelve la room ya cargada sin cambiarla
  (para un cliente que no sabe/quiere saber qué número está abierto).
- **CORS**: toda respuesta lleva `Access-Control-Allow-Origin: *`, y `OPTIONS`
  se responde sin pedir autenticación (preflight). Pensado para clientes
  servidos desde otro origen, como la app de §3.1.
- Los personajes se identifican por ID numérico **o** por `scriptName` en el
  mismo lugar del path (`/api/characters/0` y `/api/characters/cTosti` son
  equivalentes).
- **Un POST sin body devuelve 411** (`Length Required`): lo rechaza
  `HttpListener` antes de llegar al plugin. Para endpoints de acción que no
  llevan body (`export-assets`, `project/save`) hay que mandar `-d '{}'` o
  `-H "Content-Length: 0"`.
- `GET` de frames de view **no existe** (405): `CommandHandler` no tiene una
  acción de lectura para eso, y devolver una lista vacía sería mentir.

## 1.1 Protocolo RPC viejo (deprecated, sigue funcionando)

POST a `http://localhost:48765/`, body JSON `{"action": "...", "args": {...}}`.
Respuesta `{"ok": true, "result": ...}` o `{"ok": false, "error": "..."}`.
Siempre 200/400, sin importar el tipo de error.

```bash
curl -sS -X POST http://localhost:48765/ -H "Content-Type: application/json" \
  -d '{"action":"ping"}'
```

Se mantiene para no romper scripts previos que ya lo usan (el afinador de
parallax en `../parallax-tuner/` ya migró a la API REST, no lo usa más).
**Para código nuevo, usar la API REST de arriba** — la tabla de acciones de
§3 sigue siendo la referencia de qué argumentos acepta cada operación, porque
REST termina llamando a las mismas acciones.

## 2. Antes de escribir: leer, no asumir

`list_characters` y `list_rooms` están verificados contra el proyecto real.
Correrlos antes de crear algo (personaje, sprite, room) para no pisar un
`scriptName`/número existente — las acciones de creación fallan con un
`"error"` claro si ya existe, pero es más barato chequear antes.

## 3. Comandos y args mínimos

| Acción | Args obligatorios | Notas |
|---|---|---|
| `ping` | — | health check + contexto (juego, cantidad de rooms/personajes, room cargada) |
| `list_characters` | — | |
| `create_character` | `scriptName` | falla si el `scriptName` ya existe |
| `edit_character` | `id` o `scriptName` | identifica el personaje por cualquiera de los dos |
| `delete_character` | `id` o `scriptName` | ídem |
| `list_sprites` | — | recorre todas las carpetas, devuelve `folderPath` armado (`"A/B/C"`) |
| `get_sprite_info` | `spriteNumber` | `folderName` es solo la carpeta inmediata, no el path completo |
| `create_sprite` | `imagePath` | `imagePath` es una ruta **de Windows** (`C:\...`), no la ruta del mount Linux |
| `replace_sprite` | `spriteNumber`, `imagePath` | ídem |
| `delete_sprite` | `spriteNumber` | falla si el sprite está en uso (excepción con el reporte) |
| `list_scripts` | — | orden real del árbol de scripts, con su `index` |
| `add_script` | `name` | el `.asc`/`.ash` YA tienen que estar en la carpeta del juego en disco; `index` opcional (default `-1` = al final) — ver §5 |
| `reorder_script` | `name`, `index` | mueve un módulo ya registrado; el `index` se evalúa una vez que ya se sacó de su posición vieja |
| `list_rooms` | — | |
| `load_room` | `roomNumber` | necesario antes de `edit_room_*`/`get_room_details` |
| `get_room_details` | — | hotspots/regiones/objetos de la room cargada — incluye TODOS los slots (hasta el máximo de AGS), no solo los usados |
| `edit_room_hotspot` | `hotspotId` | requiere `load_room` de esa sala primero |
| `edit_room_region` | `regionId` | ídem — ver nombres de propiedad abajo |
| `edit_room_object` | `objectId` | `x`/`y` → `StartX`/`StartY`; `pxPos`/`pyPos` → custom properties `PxPos`/`PyPos` (las que usa el módulo `rellax`) |
| `export_room_assets` | — | vuelca a PNG el background y los sprites de los objetos de la room cargada, en `<gameDir>/_RestApiExport/room<N>/`. Usado por el afinador de capas de parallax (ver §3.1) |
| `create_room` | `roomNumber` | **experimental**, ver §5 |
| `save_game` | — | best-effort, puede devolver `"saved": false` |

## 3.1 Afinador de capas de parallax (app aparte, no la sirve el bridge)

El bridge ya **no** sirve ninguna página propia por `GET /` — eso devuelve
404. Lo único que expone por GET (además de `/api/...`) son los PNG
volcados por `export_room_assets`, en `/assets/...` desde `_RestApiExport`
(con chequeo de path traversal).

La página HTML/JS que muestra el background y los objetos de la room con una
cámara virtual (slider) reproduciendo la fórmula de `rellax.asc`, y deja
arrastrar capas / editar `PxPos`/`PyPos` a mano vía `PUT
/api/rooms/{n}/objects/{id}`, es una **app standalone en `../parallax-tuner/`**
(hermano de este directorio) — no vive en el plugin porque es específica del
juego (`rellax`, 1920x1080 hardcodeado), y el plugin se publica por separado.
Ver `parallax-tuner/README.md` para cómo levantarla; habla con este bridge
por `/api/...` desde otro origen, por eso el bridge manda CORS (arriba).

## 4. Gotcha de nombres: diseño vs. runtime

`edit_room_region` usa los nombres de la API de **diseño**
(`AGS.Types.RoomRegion`), que **no** son los mismos que en AGScript (runtime):

| Acá (`edit_room_region`) | NO uses (eso es AGScript) |
|---|---|
| `tintEnabled` → `UseColourTint` | `TintEnabled` |
| `tintRed` → `RedTint` | `TintRed` |
| `tintGreen` → `GreenTint` | `TintGreen` |
| `tintBlue` → `BlueTint` | `TintBlue` |
| `tintSaturation` / `tintLuminance` / `lightLevel` | (estos sí coinciden) |

En `edit_room_hotspot` el campo de nombre corto es `name` (mapea a
`RoomHotspot.Name`), no `scriptName`.

## 5. `create_room`: leer esto antes de llamarlo

No existe API pública para crear rooms en AGS — esta acción reimplementa a
mano la lógica interna del Editor y usa reflection para el paso que escribe el
`.crm`. Después de llamarla:

1. Mirar `result.gameSaved`. Si es `false`, los archivos (`.crm`/`.asc`) ya
   están en disco pero la room **no quedó registrada en `Game.agf`** — avisarle
   al usuario que abra el Editor y guarde con Ctrl+S antes de cerrar el
   proyecto, o la referencia se pierde (quedarían archivos huérfanos).
2. Esta acción NO pinta máscaras (walkable areas/regiones/hotspots) ni importa
   un background — la room nace con las máscaras en blanco. El diseño visual
   de la sala sigue necesitando el Editor de AGS a mano.
3. Si falla con una excepción de reflection (miembro no encontrado), es porque
   cambió algo interno de la versión de AGS instalada — no reintentar variando
   los args, es un problema de compatibilidad, no de uso.

## 5.1 `background`/`masks`: mismo nivel de cautela que `create_room`

Igual que `create_room`, reimplementan a mano lo que hace el Editor
(`RoomsComponent.ImportBackground`/`BaseAreasEditorFilter`) usando reflection
sobre `NativeProxy` porque no hay API pública para esto — verificado contra el
código fuente real de AGS, pero **sin probar todavía contra el Editor real**.

- Las coordenadas de `fill-rect`/`fill`/`line` van en espacio de la ROOM (la
  misma escala que `width`/`height`), no en espacio de la máscara — la
  conversión la hace `NativeProxy` internamente.
- `mask` es uno de `Hotspots`/`WalkBehinds`/`WalkableAreas`/`Regions`
  (case-insensitive). `area` es el ID que se pinta (0 = borrar). Para crear una
  región nueva (no solo editar el tint de una existente, ver §4): pintar primero
  con `POST .../masks/regions/fill-rect` y **después** `PUT
  /api/rooms/{n}/regions/{id}` para el tint/lightLevel.
- Si el background nuevo tiene otro tamaño que la room, la room se **resizea**
  para que coincida (ancho/alto y los 4 edges se resetean al tamaño completo) —
  no hay opción de escalar la imagen en vez de resizear la room.
- Después de pintar, `POST /api/rooms/{n}/export-assets` ahora también vuelca
  `mask_hotspots.png`/`mask_walkbehinds.png`/`mask_walkableareas.png`/
  `mask_regions.png` — es la única forma de verificar visualmente el resultado
  sin abrir el Editor.

## 6. Qué hacer si algo falla

- `{"ok": false, "error": "..."}` con mensaje claro → error de uso (falta un
  arg, `scriptName`/número duplicado, room no cargada). Corregir y reintentar.
- Timeout / connection refused → el túnel se cayó o el Editor se cerró, volver
  al paso 0.
- Excepción con nombres de clases/métodos internos de AGS.Editor en el mensaje
  → viene de `NativeInterop.cs` (reflection), típicamente en `create_room` o
  `save_game`. No es recuperable desde acá; reportarlo, no reintentar en loop.
