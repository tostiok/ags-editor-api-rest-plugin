# Cómo usar el bridge de ClaudeBridge (para un agente)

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
`%TEMP%\ClaudeBridge\instances\<puerto>.json` (Windows) — accesible por el
mismo mount SSHFS que el proyecto, típicamente en
`.../C:/Users/tostiok/AppData/Local/Temp/ClaudeBridge/instances/`. Cada
archivo tiene `{"port", "project", "pid", "startedAt"}`, donde `project` es
`DirectoryPath` del juego cargado en esa instancia. Listar esos archivos para
saber qué puerto corresponde al proyecto/instancia que se quiere controlar
(un archivo desaparece solo si esa instancia cerró el Editor limpiamente; si
quedó huérfano por un cierre abrupto, se sobreescribe solo la próxima vez que
alguien tome ese mismo puerto).

Una vez identificado el puerto, verificar/levantar el túnel (mismo host que
el mount SSHFS):

```bash
curl -sS --max-time 3 -X POST http://localhost:PUERTO/ -d '{"action":"ping"}' \
  || ssh -f -N -L PUERTO:localhost:PUERTO tostiok@desktop-ck034iu.local
```

Si `ping` sigue fallando después de levantar el túnel, el Editor de AGS no está
abierto en la Windows (el plugin solo corre mientras el Editor está abierto) —
avisarle al usuario, no asumir que se puede abrir el Editor de forma remota.

## 1. Protocolo

POST a `http://localhost:48765/`, body JSON `{"action": "...", "args": {...}}`.
Respuesta `{"ok": true, "result": ...}` o `{"ok": false, "error": "..."}`.
`args` se omite si la acción no necesita ninguno.

```bash
curl -sS -X POST http://localhost:48765/ -H "Content-Type: application/json" \
  -d '{"action":"ping"}'
```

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
| `export_room_assets` | — | vuelca a PNG el background y los sprites de los objetos de la room cargada, en `<gameDir>/_ClaudeBridgeExport/room<N>/`. Usado por la página del afinador de capas (ver abajo) |
| `create_room` | `roomNumber` | **experimental**, ver §5 |
| `save_game` | — | best-effort, puede devolver `"saved": false` |

## 3.1 Página del afinador de capas (GET, no `curl`)

Además del protocolo POST, el bridge sirve por **GET** una página HTML/JS
standalone en `http://localhost:PUERTO/` (o `/tuner`): muestra el background y
los objetos de la room cargada con una cámara virtual (slider) que reproduce
la fórmula de `rellax.asc` en el cliente, y deja arrastrar capas / editar
`PxPos`/`PyPos` a mano, escribiendo cambios puntuales vía `edit_room_object`.
No hace falta `curl` para esto — abrir esa URL en un navegador (a través del
mismo túnel SSH del puerto). Los PNG exportados se sirven en `/assets/...`
desde `_ClaudeBridgeExport`, con un chequeo de path traversal.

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

## 6. Qué hacer si algo falla

- `{"ok": false, "error": "..."}` con mensaje claro → error de uso (falta un
  arg, `scriptName`/número duplicado, room no cargada). Corregir y reintentar.
- Timeout / connection refused → el túnel se cayó o el Editor se cerró, volver
  al paso 0.
- Excepción con nombres de clases/métodos internos de AGS.Editor en el mensaje
  → viene de `NativeInterop.cs` (reflection), típicamente en `create_room` o
  `save_game`. No es recuperable desde acá; reportarlo, no reintentar en loop.
