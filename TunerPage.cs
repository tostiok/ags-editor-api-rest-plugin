namespace AgsRestApi
{
    // Pagina standalone del afinador de capas de parallax, servida por
    // RestApiServer via GET / (o /tuner). Todo el calculo de posicion en
    // pantalla pasa en el cliente (formula de rellax reversada, ver
    // docs/parallax-tuner-brief.md); solo al soltar un arrastre o apretar
    // "Aplicar" se dispara un POST puntual a edit_room_object. Sin
    // dependencias externas: un solo archivo HTML+CSS+JS.
    internal static class TunerPage
    {
        public const string Html = @"<!doctype html>
<html>
<head>
<meta charset='utf-8'>
<title>Afinador de capas - tosti-aventura</title>
<style>
  :root {
    --bg: #191a1c;
    --panel: #212226;
    --card: #26272c;
    --card-hover: #2c2d33;
    --border: #34353b;
    --border-soft: #2a2b30;
    --text: #e4e4e7;
    --text-dim: #98989f;
    --text-faint: #6b6c72;
    --accent: #5b9dff;
    --accent-dim: rgba(91,157,255,0.12);
    --accent-border: rgba(91,157,255,0.45);
    --ok: #6bcf8a;
    --err: #ff8080;
    --radius: 10px;
    --radius-sm: 6px;
  }
  * { box-sizing: border-box; }
  body {
    font-family: -apple-system, 'Segoe UI', Roboto, sans-serif;
    font-size: 13px;
    background: var(--bg);
    color: var(--text);
    margin: 0;
    display: flex;
    height: 100vh;
  }
  h3 {
    margin: 0 0 10px 0;
    font-size: 11px;
    font-weight: 600;
    color: var(--text-dim);
    text-transform: uppercase;
    letter-spacing: 0.06em;
  }
  section {
    background: var(--panel);
    border: 1px solid var(--border-soft);
    border-radius: var(--radius);
    padding: 14px;
    margin-bottom: 12px;
  }
  #sidebar {
    width: 340px;
    padding: 14px;
    overflow-y: auto;
    background: var(--bg);
    flex-shrink: 0;
    border-right: 1px solid var(--border-soft);
  }
  #main {
    flex: 1;
    display: flex;
    flex-direction: column;
    align-items: center;
    padding: 20px;
    overflow: auto;
    background: var(--bg);
  }
  canvas {
    background: #000;
    border: 1px solid var(--border);
    border-radius: var(--radius-sm);
    cursor: grab;
    box-shadow: 0 8px 24px rgba(0,0,0,0.35);
  }
  input[type=number], input[type=text] {
    width: 100%;
    background: #1c1d20;
    color: var(--text);
    border: 1px solid var(--border);
    border-radius: var(--radius-sm);
    padding: 6px 8px;
    font-size: 12px;
    transition: border-color 0.15s;
  }
  input[type=number]:focus, input[type=text]:focus {
    outline: none;
    border-color: var(--accent-border);
  }
  input[type=range] {
    width: 100%;
    accent-color: var(--accent);
    margin: 4px 0;
  }
  button {
    cursor: pointer;
    font-size: 12px;
    font-weight: 500;
    color: var(--text);
    background: #303136;
    border: 1px solid var(--border);
    border-radius: var(--radius-sm);
    padding: 7px 12px;
    min-height: 32px;
    transition: background 0.12s, transform 0.05s;
  }
  button:hover { background: #3a3b42; }
  button:active { transform: scale(0.97); }
  button.primary {
    background: var(--accent);
    border-color: var(--accent);
    color: #0b1220;
    font-weight: 600;
  }
  button.primary:hover { background: #71adff; }
  button:disabled { opacity: 0.4; cursor: default; }
  button:disabled:active { transform: none; }
  button.primary:disabled { background: #303136; border-color: var(--border); color: var(--text-dim); }
  .mode-btn.active { background: var(--accent-dim); border-color: var(--accent-border); color: var(--accent); }
  #navCanvas {
    width: 100%;
    height: auto;
    display: block;
    background: #000;
    border: 1px solid var(--border);
    border-radius: var(--radius-sm);
    cursor: grab;
  }
  .field { display: flex; flex-direction: column; gap: 4px; flex: 1; min-width: 0; }
  .field span { font-size: 10.5px; color: var(--text-faint); text-transform: uppercase; letter-spacing: 0.04em; }
  .row { display: flex; gap: 8px; align-items: flex-end; }
  .row + .row { margin-top: 8px; }
  .btn-row { display: flex; gap: 8px; margin-top: 10px; }
  .btn-row button { flex: 1; }
  #status { font-size: 11.5px; min-height: 16px; margin-top: 8px; }
  #camInfo { font-size: 11px; color: var(--text-faint); font-variant-numeric: tabular-nums; margin-top: 8px; }
  .hint {
    font-size: 11.5px;
    color: var(--text-dim);
    line-height: 1.55;
    padding: 12px 14px;
    background: var(--accent-dim);
    border: 1px solid var(--accent-border);
    border-radius: var(--radius);
    margin-bottom: 12px;
  }
  .layer {
    border: 1px solid var(--border-soft);
    background: var(--card);
    padding: 10px;
    margin-bottom: 8px;
    border-radius: var(--radius);
    transition: background 0.12s, border-color 0.12s;
  }
  .layer:hover { background: var(--card-hover); }
  .layer.selected { border-color: var(--accent-border); background: var(--accent-dim); }
  .layer.dirty { border-color: rgba(255,184,77,0.5); }
  .layer.dirty .layer-title small { color: #ffb84d; }
  .layer-title {
    display: flex;
    align-items: center;
    justify-content: space-between;
    font-weight: 600;
    margin-bottom: 8px;
    gap: 8px;
  }
  .layer-title small { font-weight: 400; color: var(--text-faint); margin-left: 6px; }
  .visibility-btn { min-height: 26px; padding: 4px 10px; font-size: 11px; flex-shrink: 0; }
  .layer-fields { display: grid; grid-template-columns: 1fr 1fr; gap: 8px; }
  .layer-fields .field.full { grid-column: 1 / -1; }
</style>
</head>
<body>
  <div id='sidebar'>
    <div class='hint'>Click izquierdo y arrastra una capa para mover su
    posicion base (X/Y) - mantene Shift para restringir el arrastre a un solo
    eje. Ctrl+click izquierdo y arrastra mueve la camara simulada en vez de
    una capa. Boton del medio y arrastra para pan de esta vista. Rueda del
    mouse sola = zoom de esta vista; Ctrl+rueda = zoom de camara (dolly,
    CL_Zoom). Doble click reencuadra la sala entera. El rectangulo punteado
    es la ventana de camara simulada (sliders de abajo) - PxPos/PyPos se
    escriben a mano y no pisan nada hasta que aplicas un cambio de capa.</div>

    <section>
      <h3>Sala</h3>
      <div class='row'>
        <label class='field'><span>Numero</span><input id='roomNumberInput' type='number' placeholder='actual'></label>
        <button class='primary' id='loadRoomBtn' style='flex:0 0 auto;'>Cargar</button>
      </div>
      <div id='status'></div>
      <div class='btn-row'>
        <button id='saveBtn' class='primary' disabled>&#128190; Guardar</button>
      </div>
      <div class='btn-row'>
        <button id='undoBtn' title='Ctrl+Z'>&#8630; Deshacer</button>
        <button id='redoBtn' title='Ctrl+Shift+Z'>&#8631; Rehacer</button>
      </div>
    </section>

    <section>
      <h3>Camara virtual</h3>
      <div class='btn-row' style='margin-bottom:12px;'>
        <button id='modeRoomBtn' class='mode-btn active'>Sala completa</button>
        <button id='modeCameraBtn' class='mode-btn'>Vista de camara</button>
      </div>
      <canvas id='navCanvas' width='300' height='110'></canvas>
      <div class='row' style='margin-top:12px;'>
        <label class='field'><span>Ancho</span><input id='camWInput' type='number' value='1920'></label>
        <label class='field'><span>Alto</span><input id='camHInput' type='number' value='1080'></label>
        <label class='field'><span>Zoom (CL_Zoom)</span><input id='camZoomInput' type='number' step='0.05' value='1'></label>
      </div>

      <div class='row' style='margin-top:12px;'>
        <span style='font-size:10.5px; color:var(--text-faint); text-transform:uppercase; letter-spacing:.04em;'>Camera X</span>
      </div>
      <input id='camXRange' type='range' min='0' max='0' value='0'>
      <div class='row'>
        <label class='field'><span>Min</span><input id='camXMinInput' type='number' value='0'></label>
        <label class='field'><span>Max</span><input id='camXMaxInput' type='number' value='0'></label>
      </div>

      <div class='row' style='margin-top:12px;'>
        <span style='font-size:10.5px; color:var(--text-faint); text-transform:uppercase; letter-spacing:.04em;'>Camera Y</span>
      </div>
      <input id='camYRange' type='range' min='0' max='0' value='0'>
      <div class='row'>
        <label class='field'><span>Min</span><input id='camYMinInput' type='number' value='0'></label>
        <label class='field'><span>Max</span><input id='camYMaxInput' type='number' value='0'></label>
      </div>
      <div id='camInfo'></div>
    </section>

    <h3>Capas / objetos</h3>
    <div id='layerList'></div>
  </div>
  <div id='main'>
    <canvas id='canvas' width='960' height='540'></canvas>
  </div>
<script>
  // Resolucion nativa del juego (1920x1080 TrueColor, ver memoria del
  // proyecto) - CL_Zoom hace Camera.SetSize(Screen.Width/zoom,
  // Screen.Height/zoom), asi que un dolly/zoom de camara es simplemente un
  // Ancho/Alto de camara distinto. AGS no expone la resolucion nativa por
  // API de Editor, por eso queda hardcodeada ac.
  var NATIVE_CAM_W = 1920, NATIVE_CAM_H = 1080;

  var state = {
    roomNumber: null,
    roomW: 0, roomH: 0,
    camW: 1920, camH: 1080,
    camX: 0, camY: 0,
    objects: [],
    selectedId: null,
    bgImage: null,
    view: { panX: 0, panY: 0, zoom: 1 },
    previewMode: 'room' // 'room' = sala completa (fitView + pan/zoom libre);
                         // 'camera' = exactamente lo que verias en el juego
                         // (zoom/pan fijados a la ventana de camara, se
                         // recalcula en cada render siguiendo camX/camY)
  };
  var dragging = null;
  var undoHistory = [];
  var redoStack = [];
  var canvas = document.getElementById('canvas');
  var ctx = canvas.getContext('2d');
  var navCanvas = document.getElementById('navCanvas');
  var navCtx = navCanvas.getContext('2d');
  var navDragging = false;

  // Si el bridge tiene 'Requerir token' activo, la pagina solo carga con
  // ?token=X en la URL (ver RestApiServer.IsAuthorized) - se reenvia ese mismo
  // token como header en los POST de este mismo origen.
  var authToken = new URLSearchParams(location.search).get('token');

  function post(action, args) {
    var headers = { 'Content-Type': 'application/json' };
    if (authToken) headers['Authorization'] = 'Bearer ' + authToken;
    return fetch('/', { method: 'POST', headers: headers, body: JSON.stringify({ action: action, args: args || {} }) })
      .then(function (r) { return r.json(); })
      .then(function (j) {
        if (!j.ok) throw new Error(j.error);
        return j.result;
      });
  }

  function setStatus(msg, isError) {
    var el = document.getElementById('status');
    el.textContent = msg || '';
    el.style.color = isError ? '#f88' : '#8f8';
  }

  function parallaxFactor(pos) { return (pos || 0) / 100.0; }

  function kFactor(pFactor, roomSize, camSize) {
    return 1 - pFactor * (roomSize - camSize) / roomSize;
  }

  // Posicion en el MUNDO (espacio de la sala) del objeto para la posicion de
  // camara simulada actual, reproduciendo doSetOrigins/doObjectParallax de
  // rellax.asc (que reescribe object.X/Y cada frame en base a la camara).
  // Independiente de donde este mirando nuestro propio pan/zoom.
  function worldX(o) {
    var k = kFactor(parallaxFactor(o.pxPos), state.roomW, state.camW);
    return o.x * k + state.camX * parallaxFactor(o.pxPos);
  }
  function worldY(o) {
    var k = kFactor(parallaxFactor(o.pyPos), state.roomH, state.camH);
    return o.y * k + state.camY * parallaxFactor(o.pyPos);
  }

  // Transforma coordenadas de mundo a pixeles de canvas segun pan/zoom de
  // nuestra vista (independiente de la camara simulada del juego).
  function toCanvasX(wx) { return (wx - state.view.panX) * state.view.zoom; }
  function toCanvasY(wy) { return (wy - state.view.panY) * state.view.zoom; }

  function fitView() {
    var zx = canvas.width / state.roomW;
    var zy = canvas.height / state.roomH;
    state.view.zoom = Math.min(zx, zy);
    state.view.panX = 0;
    state.view.panY = 0;
  }

  // El orden de dibujado real de AGS lo decide el baseline, no el orden en
  // que vienen los objetos de get_room_details: BaselineOverridden==false usa
  // la Y del objeto. Tocado localmente (aun sin aplicar) tambien cuenta,
  // para que el preview reaccione al instante al editar el campo Baseline.
  function effectiveBaseline(o) {
    return (o.baselineOverridden || o.baselineTouched) ? o.baseline : o.y;
  }

  function drawOrder() {
    return state.objects.slice().sort(function (a, b) { return effectiveBaseline(a) - effectiveBaseline(b); });
  }

  function render() {
    if (state.previewMode === 'camera') {
      state.view.zoom = canvas.width / state.camW;
      state.view.panX = state.camX;
      state.view.panY = state.camY;
    }
    var zoom = state.view.zoom;
    ctx.fillStyle = '#000';
    ctx.fillRect(0, 0, canvas.width, canvas.height);
    if (state.bgImage && state.bgImage.naturalWidth) {
      ctx.drawImage(state.bgImage, toCanvasX(0), toCanvasY(0), state.roomW * zoom, state.roomH * zoom);
    }
    drawOrder().forEach(function (o) {
      if (!o.visible || !o.spriteImg || !o.spriteImg.naturalWidth) return;
      var w = o.spriteImg.naturalWidth;
      var h = o.spriteImg.naturalHeight;
      var drawX = toCanvasX(worldX(o));
      var drawY = toCanvasY(worldY(o) - h);
      ctx.drawImage(o.spriteImg, drawX, drawY, w * zoom, h * zoom);
      if (o.id === state.selectedId) {
        ctx.strokeStyle = '#4ea1ff';
        ctx.lineWidth = 2;
        ctx.strokeRect(drawX, drawY, w * zoom, h * zoom);
      }
    });
    // Ventana de camara simulada (lo que el juego mostraria ahora mismo) -
    // solo tiene sentido marcarla en modo sala completa: en modo vista de
    // camara el canvas ENTERO ya es esa ventana.
    if (state.previewMode === 'room') {
      ctx.strokeStyle = '#ffcc00';
      ctx.setLineDash([6, 4]);
      ctx.lineWidth = 2;
      ctx.strokeRect(toCanvasX(state.camX), toCanvasY(state.camY), state.camW * zoom, state.camH * zoom);
      ctx.setLineDash([]);
    }

    var maxCamX = Math.max(0, state.roomW - state.camW);
    var maxCamY = Math.max(0, state.roomH - state.camH);
    document.getElementById('camInfo').textContent =
      'cam ' + Math.round(state.camX) + ',' + Math.round(state.camY) +
      ' (max ' + maxCamX + ',' + maxCamY + ') recorrido X ' +
      (maxCamX > 0 ? Math.round(100 * state.camX / maxCamX) : 0) + '% - zoom ' + zoom.toFixed(2) + 'x';
    renderNav();
  }

  // Navegador tipo Photoshop: miniatura de la sala entera con la ventana de
  // camara marcada (amarillo) y el rectangulo de limites de recorrido
  // (celeste, min/max de los sliders). Arrastrar adentro del rectangulo de
  // limites mueve la camara ahi; arrastrar uno de sus bordes/esquinas estira
  // ese limite (min o max) en vez de mover la camara. Resolucion logica fija
  // (300 de ancho) reescalada al ancho real de la sala.
  function boundsRect() {
    var camXRange = document.getElementById('camXRange');
    var camYRange = document.getElementById('camYRange');
    return {
      minX: parseInt(camXRange.min, 10) || 0,
      maxX: parseInt(camXRange.max, 10) || 0,
      minY: parseInt(camYRange.min, 10) || 0,
      maxY: parseInt(camYRange.max, 10) || 0
    };
  }

  function renderNav() {
    if (!state.roomW) return;
    var navW = 300;
    var navH = Math.round(navW * state.roomH / state.roomW);
    if (navCanvas.width !== navW || navCanvas.height !== navH) {
      navCanvas.width = navW;
      navCanvas.height = navH;
    }
    var navScale = navW / state.roomW;
    navCtx.fillStyle = '#000';
    navCtx.fillRect(0, 0, navW, navH);
    if (state.bgImage && state.bgImage.naturalWidth) {
      navCtx.drawImage(state.bgImage, 0, 0, navW, navH);
    }

    var b = boundsRect();
    var bx = b.minX * navScale, by = b.minY * navScale;
    var bw = (b.maxX + state.camW - b.minX) * navScale;
    var bh = (b.maxY + state.camH - b.minY) * navScale;
    navCtx.strokeStyle = '#4ecdc4';
    navCtx.lineWidth = 1.5;
    navCtx.strokeRect(bx, by, bw, bh);
    var hs = 6;
    navCtx.fillStyle = '#4ecdc4';
    [[bx, by + bh / 2], [bx + bw, by + bh / 2], [bx + bw / 2, by], [bx + bw / 2, by + bh]].forEach(function (pt) {
      navCtx.fillRect(pt[0] - hs / 2, pt[1] - hs / 2, hs, hs);
    });

    navCtx.fillStyle = 'rgba(255,204,0,0.15)';
    navCtx.fillRect(state.camX * navScale, state.camY * navScale, state.camW * navScale, state.camH * navScale);
    navCtx.strokeStyle = '#ffcc00';
    navCtx.lineWidth = 2;
    navCtx.strokeRect(state.camX * navScale, state.camY * navScale, state.camW * navScale, state.camH * navScale);
  }

  function navClientToLogical(clientX, clientY) {
    var rect = navCanvas.getBoundingClientRect();
    return {
      nx: (clientX - rect.left) * (navCanvas.width / rect.width),
      ny: (clientY - rect.top) * (navCanvas.height / rect.height)
    };
  }

  function navClientToRoom(clientX, clientY) {
    var p = navClientToLogical(clientX, clientY);
    var navScale = navCanvas.width / state.roomW;
    return { x: p.nx / navScale, y: p.ny / navScale };
  }

  // Detecta si el click cayo sobre un borde/esquina del rectangulo de
  // limites (con tolerancia en px logicos) - las esquinas salen solas de la
  // interseccion de dos bordes cercanos, sin dibujar manijas ahi.
  function navHitTestBounds(nx, ny) {
    var b = boundsRect();
    var navScale = navCanvas.width / state.roomW;
    var left = b.minX * navScale, right = (b.maxX + state.camW) * navScale;
    var top = b.minY * navScale, bottom = (b.maxY + state.camH) * navScale;
    var tol = 6;
    var nearLeft = Math.abs(nx - left) <= tol && ny >= top - tol && ny <= bottom + tol;
    var nearRight = Math.abs(nx - right) <= tol && ny >= top - tol && ny <= bottom + tol;
    var nearTop = Math.abs(ny - top) <= tol && nx >= left - tol && nx <= right + tol;
    var nearBottom = Math.abs(ny - bottom) <= tol && nx >= left - tol && nx <= right + tol;
    if (nearLeft && nearTop) return 'topleft';
    if (nearRight && nearTop) return 'topright';
    if (nearLeft && nearBottom) return 'bottomleft';
    if (nearRight && nearBottom) return 'bottomright';
    if (nearLeft) return 'left';
    if (nearRight) return 'right';
    if (nearTop) return 'top';
    if (nearBottom) return 'bottom';
    return null;
  }

  function navMoveTo(clientX, clientY) {
    var p = navClientToRoom(clientX, clientY);
    var b = boundsRect();
    state.camX = Math.min(b.maxX, Math.max(b.minX, Math.round(p.x - state.camW / 2)));
    state.camY = Math.min(b.maxY, Math.max(b.minY, Math.round(p.y - state.camH / 2)));
    document.getElementById('camXRange').value = state.camX;
    document.getElementById('camYRange').value = state.camY;
    render();
  }

  // Estira un borde/esquina del rectangulo de limites - left/top mueven
  // min, right/bottom mueven max (restandole el ancho/alto de camara,
  // porque el rectangulo dibujado va de min hasta max+camW/camH). Reusa los
  // mismos listeners de los inputs Min/Max via 'change' para no duplicar el
  // clamping y la actualizacion de los sliders.
  function navResizeTo(edge, clientX, clientY) {
    var p = navClientToRoom(clientX, clientY);
    function setField(id, value) {
      var el = document.getElementById(id);
      el.value = Math.round(value);
      el.dispatchEvent(new Event('change'));
    }
    if (edge.indexOf('left') >= 0) setField('camXMinInput', p.x);
    if (edge.indexOf('right') >= 0) setField('camXMaxInput', p.x - state.camW);
    if (edge.indexOf('top') >= 0) setField('camYMinInput', p.y);
    if (edge.indexOf('bottom') >= 0) setField('camYMaxInput', p.y - state.camH);
  }

  navCanvas.addEventListener('mousedown', function (ev) {
    ev.preventDefault();
    var p = navClientToLogical(ev.clientX, ev.clientY);
    var hit = navHitTestBounds(p.nx, p.ny);
    if (hit) {
      navDragging = hit;
    } else {
      navDragging = 'move';
      navMoveTo(ev.clientX, ev.clientY);
    }
  });
  window.addEventListener('mousemove', function (ev) {
    if (!navDragging) return;
    if (navDragging === 'move') navMoveTo(ev.clientX, ev.clientY);
    else navResizeTo(navDragging, ev.clientX, ev.clientY);
  });
  window.addEventListener('mouseup', function () { navDragging = false; });

  // Cursor del navegador: resize sobre los bordes/esquinas del rectangulo de
  // limites (celeste), grab/grabbing en el resto - un solo handler cubre
  // tanto el hover (sin arrastrar) como el arrastre activo, mirando
  // navDragging primero.
  var NAV_CURSORS = {
    left: 'ew-resize', right: 'ew-resize', top: 'ns-resize', bottom: 'ns-resize',
    topleft: 'nwse-resize', bottomright: 'nwse-resize',
    topright: 'nesw-resize', bottomleft: 'nesw-resize',
    move: 'grabbing'
  };
  navCanvas.addEventListener('mousemove', function (ev) {
    var mode = navDragging;
    if (!mode) {
      var p = navClientToLogical(ev.clientX, ev.clientY);
      mode = navHitTestBounds(p.nx, p.ny);
    }
    navCanvas.style.cursor = NAV_CURSORS[mode] || '';
  });

  function renderLayerList() {
    var container = document.getElementById('layerList');
    container.innerHTML = '';
    state.objects.forEach(function (o) {
      var div = document.createElement('div');
      div.className = 'layer' + (o.id === state.selectedId ? ' selected' : '') + (o.dirty ? ' dirty' : '');

      var title = document.createElement('div');
      title.className = 'layer-title';

      var titleLabel = document.createElement('div');
      titleLabel.innerHTML = `<span>${o.name || ('obj ' + o.id)}</span><small>id ${o.id}${o.dirty ? ' • sin guardar' : ''}</small>`;
      titleLabel.style.cursor = 'pointer';
      titleLabel.addEventListener('click', function () {
        state.selectedId = o.id;
        renderLayerList();
        render();
      });
      title.appendChild(titleLabel);

      var visibleBtn = document.createElement('button');
      visibleBtn.className = 'visibility-btn';
      visibleBtn.textContent = o.visible ? 'Ocultar' : 'Mostrar';
      visibleBtn.title = 'Mostrar/ocultar esta capa (se aplica al instante)';
      visibleBtn.addEventListener('click', function (ev) {
        ev.stopPropagation();
        var before = snapshotOf(o);
        o.visible = !o.visible;
        render();
        applyObject(o, before);
        renderLayerList();
      });
      title.appendChild(visibleBtn);

      div.appendChild(title);

      var fields = document.createElement('div');
      fields.className = 'layer-fields';
      div.appendChild(fields);

      function addField(labelText, field, full) {
        var label = document.createElement('label');
        label.className = 'field' + (full ? ' full' : '');
        var span = document.createElement('span');
        span.textContent = labelText;
        var input = document.createElement('input');
        input.type = 'number';
        input.value = o[field];
        input.addEventListener('input', function () {
          o[field] = parseInt(input.value, 10) || 0;
          render();
        });
        label.appendChild(span);
        label.appendChild(input);
        fields.appendChild(label);
        return input;
      }
      addField('X', 'x');
      addField('Y', 'y');
      addField('PxPos', 'pxPos');
      addField('PyPos', 'pyPos');

      // Baseline decide el orden real de dibujado en AGS (no el orden de
      // esta lista). Si no esta overridden en el juego, arranca mostrando el
      // valor efectivo (=Y) como sugerencia, pero solo se manda al aplicar si
      // el usuario lo toca a mano (para no pisar un objeto que hoy sigue su Y
      // automaticamente y convertirlo en overridden sin querer).
      var baselineInput = addField('Baseline', 'baseline', true);
      baselineInput.title = o.baselineOverridden ? 'Override manual' : 'Sigue la Y del objeto (default de AGS)';
      baselineInput.addEventListener('input', function () { o.baselineTouched = true; });

      var before = snapshotOf(o);
      var applyBtn = document.createElement('button');
      applyBtn.textContent = 'Aplicar';
      applyBtn.style.width = '100%';
      applyBtn.style.marginTop = '10px';
      applyBtn.addEventListener('click', function () { applyObject(o, before); });
      div.appendChild(applyBtn);

      container.appendChild(div);
    });
  }

  function snapshotOf(o) {
    return { x: o.x, y: o.y, pxPos: o.pxPos, pyPos: o.pyPos, baseline: o.baseline, baselineTouched: o.baselineTouched, visible: o.visible };
  }

  function editArgsFor(o) {
    var args = { roomNumber: state.roomNumber, objectId: o.id, x: o.x, y: o.y, pxPos: o.pxPos, pyPos: o.pyPos, visible: o.visible };
    if (o.baselineOverridden || o.baselineTouched) args.baseline = o.baseline;
    return args;
  }

  // Los cambios (drag, Aplicar, mostrar/ocultar, undo/redo) solo tocan el
  // estado local y marcan el objeto dirty - no pisan nada en el Editor
  // hasta que se aprieta Guardar (saveAll). Antes cada uno posteaba solo;
  // eso generaba trafico constante mientras se iban probando posiciones.
  function updateSaveButton() {
    var dirtyCount = state.objects.filter(function (o) { return o.dirty; }).length;
    var btn = document.getElementById('saveBtn');
    btn.disabled = dirtyCount === 0;
    btn.innerHTML = dirtyCount > 0 ? ('&#128190; Guardar (' + dirtyCount + ')') : '&#128190; Guardar';
  }

  function applyObject(o, before) {
    o.dirty = true;
    if (before) {
      undoHistory.push({ objectId: o.id, before: before, after: snapshotOf(o) });
      redoStack = [];
    }
    updateSaveButton();
    setStatus('Cambio pendiente de guardar (objeto ' + o.id + ').');
  }

  function restoreSnapshot(o, snap) {
    o.x = snap.x; o.y = snap.y; o.pxPos = snap.pxPos; o.pyPos = snap.pyPos;
    o.baseline = snap.baseline; o.baselineTouched = snap.baselineTouched;
    o.visible = snap.visible;
  }

  function undo() {
    var action = undoHistory.pop();
    if (!action) { setStatus('Nada para deshacer.'); return; }
    var o = state.objects.find(function (x) { return x.id === action.objectId; });
    if (!o) return;
    restoreSnapshot(o, action.before);
    o.dirty = true;
    redoStack.push(action);
    updateSaveButton();
    setStatus('Deshecho: objeto ' + o.id + ' (pendiente de guardar).');
    renderLayerList();
    render();
  }

  function redo() {
    var action = redoStack.pop();
    if (!action) { setStatus('Nada para rehacer.'); return; }
    var o = state.objects.find(function (x) { return x.id === action.objectId; });
    if (!o) return;
    restoreSnapshot(o, action.after);
    o.dirty = true;
    undoHistory.push(action);
    updateSaveButton();
    setStatus('Rehecho: objeto ' + o.id + ' (pendiente de guardar).');
    renderLayerList();
    render();
  }

  function saveAll() {
    var dirtyObjects = state.objects.filter(function (o) { return o.dirty; });
    if (!dirtyObjects.length) { setStatus('Nada para guardar.'); return; }
    setStatus('Guardando ' + dirtyObjects.length + ' objeto(s)...');
    Promise.all(dirtyObjects.map(function (o) {
      return post('edit_room_object', editArgsFor(o)).then(function () {
        o.dirty = false;
        if (o.baselineTouched) o.baselineOverridden = o.baseline > 0;
      });
    }))
      .then(function () {
        setStatus('Guardado (' + dirtyObjects.length + ' objeto(s)).');
        updateSaveButton();
        renderLayerList();
      })
      .catch(function (err) { setStatus(err.message, true); });
  }
  document.getElementById('saveBtn').addEventListener('click', saveAll);

  // <img src> no puede llevar headers - si hay token, va como query string
  // (RestApiServer.IsAuthorized tambien lo acepta ahi para GET).
  function assetUrl(path) {
    return authToken ? path + '?token=' + encodeURIComponent(authToken) : path;
  }

  function loadImages(assets) {
    var promises = [];
    var bg = new Image();
    promises.push(new Promise(function (resolve) { bg.onload = resolve; bg.onerror = resolve; }));
    bg.src = assetUrl('/assets/' + assets.relativeDir + '/' + assets.background);
    state.bgImage = bg;

    var spriteByNumber = {};
    assets.sprites.forEach(function (s) { spriteByNumber[s.spriteNumber] = s.file; });

    state.objects.forEach(function (o) {
      var file = spriteByNumber[o.image];
      if (!file) return;
      var img = new Image();
      promises.push(new Promise(function (resolve) { img.onload = resolve; img.onerror = resolve; }));
      img.src = assetUrl('/assets/' + assets.relativeDir + '/' + file);
      o.spriteImg = img;
    });
    return Promise.all(promises);
  }

  function loadRoom() {
    var input = document.getElementById('roomNumberInput').value;
    var chain = input ? post('load_room', { roomNumber: parseInt(input, 10) }) : Promise.resolve();
    chain
      .then(function () { return post('get_room_details', {}); })
      .then(function (details) {
        state.roomNumber = details.roomNumber;
        state.roomW = details.width;
        state.roomH = details.height;
        state.objects = details.objects.map(function (o) {
          return {
            id: o.id, name: o.name, x: o.x, y: o.y, image: o.image, visible: o.visible,
            pxPos: o.pxPos ? parseInt(o.pxPos, 10) : 0,
            pyPos: o.pyPos ? parseInt(o.pyPos, 10) : 0,
            baseline: o.baseline, baselineOverridden: o.baselineOverridden, baselineTouched: false,
            dirty: false,
            spriteImg: null
          };
        });
        undoHistory = [];
        redoStack = [];
        updateSaveButton();
        return post('export_room_assets', {});
      })
      .then(function (assets) { return loadImages(assets); })
      .then(function () {
        var maxCamX = Math.max(0, state.roomW - state.camW);
        var maxCamY = Math.max(0, state.roomH - state.camH);
        var camXRange = document.getElementById('camXRange');
        camXRange.min = 0; camXRange.max = maxCamX; camXRange.value = 0;
        document.getElementById('camXMinInput').value = 0;
        document.getElementById('camXMaxInput').value = maxCamX;
        var camYRange = document.getElementById('camYRange');
        camYRange.min = 0; camYRange.max = maxCamY; camYRange.value = 0;
        document.getElementById('camYMinInput').value = 0;
        document.getElementById('camYMaxInput').value = maxCamY;
        state.camX = 0; state.camY = 0;
        fitView();
        renderLayerList();
        render();
        setStatus('Room ' + state.roomNumber + ' cargada (' + state.roomW + 'x' + state.roomH + ')');
      })
      .catch(function (err) { setStatus(err.message, true); });
  }

  function hitTest(mx, my) {
    var zoom = state.view.zoom;
    var ordered = drawOrder();
    for (var i = ordered.length - 1; i >= 0; i--) {
      var o = ordered[i];
      if (!o.visible || !o.spriteImg || !o.spriteImg.naturalWidth) continue;
      var w = o.spriteImg.naturalWidth * zoom;
      var h = o.spriteImg.naturalHeight * zoom;
      var sx = toCanvasX(worldX(o));
      var sy = toCanvasY(worldY(o) - o.spriteImg.naturalHeight);
      if (mx >= sx && mx <= sx + w && my >= sy && my <= sy + h) return o;
    }
    return null;
  }

  // Boton izquierdo (0) arrastra una capa; boton del medio (1) hace pan de
  // la vista. No se pisan: el medio nunca dispara hitTest.
  canvas.addEventListener('mousedown', function (ev) {
    var rect = canvas.getBoundingClientRect();
    var mx = ev.clientX - rect.left;
    var my = ev.clientY - rect.top;

    if (ev.button === 1) {
      ev.preventDefault();
      dragging = { panning: true, startMouseX: mx, startMouseY: my, startPanX: state.view.panX, startPanY: state.view.panY };
      return;
    }
    if (ev.button !== 0) return;

    // Ctrl+click izquierdo mueve la camara simulada (no una capa) - mismo
    // rango valido que el navegador (boundsRect(), min/max de los sliders).
    if (ev.ctrlKey) {
      dragging = { cameraPan: true, startMouseX: mx, startMouseY: my, startCamX: state.camX, startCamY: state.camY };
      return;
    }

    var hit = hitTest(mx, my);
    if (hit) {
      state.selectedId = hit.id;
      dragging = { obj: hit, startMouseX: mx, startMouseY: my, startX: hit.x, startY: hit.y, before: snapshotOf(hit), axisLock: null };
      renderLayerList();
      render();
    }
  });

  // Evita que el navegador abra el autoscroll/paste del boton del medio
  // (mousedown ya hace preventDefault arriba, esto cubre el click en si).
  canvas.addEventListener('auxclick', function (ev) { if (ev.button === 1) ev.preventDefault(); });

  // Ctrl+rueda = zoom de camara (dolly, CL_Zoom) - la interaccion que
  // realmente importa (ver como se mueve el parallax al hacer zoom).
  // Rueda sola = zoom de esta vista (pan/zoom del afinador, no toca el juego).
  canvas.addEventListener('wheel', function (ev) {
    ev.preventDefault();
    if (ev.ctrlKey) {
      var currentZoom = parseFloat(document.getElementById('camZoomInput').value) || 1;
      var zoomFactor = ev.deltaY < 0 ? 1.05 : 1 / 1.05;
      applyCameraZoom(Math.max(0.1, Math.min(5, currentZoom * zoomFactor)));
      return;
    }
    var rect = canvas.getBoundingClientRect();
    var mx = ev.clientX - rect.left;
    var my = ev.clientY - rect.top;
    var worldAtCursorX = mx / state.view.zoom + state.view.panX;
    var worldAtCursorY = my / state.view.zoom + state.view.panY;
    var factor = ev.deltaY < 0 ? 1.15 : 1 / 1.15;
    state.view.zoom = Math.max(0.02, Math.min(10, state.view.zoom * factor));
    state.view.panX = worldAtCursorX - mx / state.view.zoom;
    state.view.panY = worldAtCursorY - my / state.view.zoom;
    render();
  }, { passive: false });

  canvas.addEventListener('dblclick', function () {
    fitView();
    render();
  });

  window.addEventListener('mousemove', function (ev) {
    if (!dragging) return;
    var rect = canvas.getBoundingClientRect();
    var mx = ev.clientX - rect.left;
    var my = ev.clientY - rect.top;

    if (dragging.panning) {
      state.view.panX = dragging.startPanX - (mx - dragging.startMouseX) / state.view.zoom;
      state.view.panY = dragging.startPanY - (my - dragging.startMouseY) / state.view.zoom;
      render();
      return;
    }

    if (dragging.cameraPan) {
      var b = boundsRect();
      var camDx = (mx - dragging.startMouseX) / state.view.zoom;
      var camDy = (my - dragging.startMouseY) / state.view.zoom;
      state.camX = Math.min(b.maxX, Math.max(b.minX, Math.round(dragging.startCamX + camDx)));
      state.camY = Math.min(b.maxY, Math.max(b.minY, Math.round(dragging.startCamY + camDy)));
      document.getElementById('camXRange').value = state.camX;
      document.getElementById('camYRange').value = state.camY;
      render();
      return;
    }

    var dxWorld = (mx - dragging.startMouseX) / state.view.zoom;
    var dyWorld = (my - dragging.startMouseY) / state.view.zoom;

    // Shift restringe el arrastre a un solo eje. El eje se decide una vez
    // (recien cuando el movimiento supera un umbral chico, para no trabarse
    // en diagonal apenas empieza el drag) y se mantiene hasta soltar Shift,
    // en vez de recalcularse cada frame (eso haria zigzaguear el eje elegido
    // cerca de la diagonal).
    if (ev.shiftKey) {
      if (!dragging.axisLock && (Math.abs(dxWorld) > 3 || Math.abs(dyWorld) > 3)) {
        dragging.axisLock = Math.abs(dxWorld) >= Math.abs(dyWorld) ? 'x' : 'y';
      }
      if (dragging.axisLock === 'x') dyWorld = 0;
      else if (dragging.axisLock === 'y') dxWorld = 0;
    } else {
      dragging.axisLock = null;
    }

    var kx = kFactor(parallaxFactor(dragging.obj.pxPos), state.roomW, state.camW);
    var ky = kFactor(parallaxFactor(dragging.obj.pyPos), state.roomH, state.camH);
    dragging.obj.x = Math.round(dragging.startX + dxWorld / kx);
    dragging.obj.y = Math.round(dragging.startY + dyWorld / ky);
    render();
  });

  window.addEventListener('mouseup', function () {
    if (!dragging) return;
    var wasPanning = dragging.panning || dragging.cameraPan;
    var o = dragging.obj;
    var before = dragging.before;
    dragging = null;
    if (wasPanning) return;
    renderLayerList();
    applyObject(o, before);
  });

  // Ctrl+Z / Ctrl+Shift+Z (o Cmd en Mac). Se ignora con foco en un input para
  // no pisar el undo nativo del navegador dentro de un campo de texto.
  window.addEventListener('keydown', function (ev) {
    var tag = document.activeElement ? document.activeElement.tagName : '';
    if (tag === 'INPUT' || tag === 'TEXTAREA') return;
    if (!(ev.ctrlKey || ev.metaKey)) return;
    if (ev.key === 'z' || ev.key === 'Z') {
      ev.preventDefault();
      if (ev.shiftKey) redo(); else undo();
    } else if (ev.key === 'y' || ev.key === 'Y') {
      ev.preventDefault();
      redo();
    }
  });

  document.getElementById('undoBtn').addEventListener('click', undo);
  document.getElementById('redoBtn').addEventListener('click', redo);

  document.getElementById('camXRange').addEventListener('input', function (ev) {
    state.camX = parseInt(ev.target.value, 10);
    render();
  });
  document.getElementById('camYRange').addEventListener('input', function (ev) {
    state.camY = parseInt(ev.target.value, 10);
    render();
  });
  function updateCamRangeMax() {
    var maxCamX = Math.max(0, state.roomW - state.camW);
    document.getElementById('camXRange').max = maxCamX;
    document.getElementById('camXMaxInput').value = maxCamX;
    var maxCamY = Math.max(0, state.roomH - state.camH);
    document.getElementById('camYRange').max = maxCamY;
    document.getElementById('camYMaxInput').value = maxCamY;
  }

  document.getElementById('camWInput').addEventListener('change', function (ev) {
    state.camW = parseInt(ev.target.value, 10) || state.camW;
    document.getElementById('camZoomInput').value = (NATIVE_CAM_W / state.camW).toFixed(2);
    updateCamRangeMax();
    render();
  });
  document.getElementById('camHInput').addEventListener('change', function (ev) {
    state.camH = parseInt(ev.target.value, 10) || state.camH;
    document.getElementById('camZoomInput').value = (NATIVE_CAM_H / state.camH).toFixed(2);
    updateCamRangeMax();
    render();
  });
  // Shortcut de CL_Zoom: Camera.SetSize(Screen.Width/zoom, Screen.Height/zoom).
  function applyCameraZoom(zoom) {
    state.camW = Math.round(NATIVE_CAM_W / zoom);
    state.camH = Math.round(NATIVE_CAM_H / zoom);
    document.getElementById('camWInput').value = state.camW;
    document.getElementById('camHInput').value = state.camH;
    document.getElementById('camZoomInput').value = zoom.toFixed(2);
    updateCamRangeMax();
    render();
  }
  document.getElementById('camZoomInput').addEventListener('input', function (ev) {
    applyCameraZoom(parseFloat(ev.target.value) || 1);
  });

  // Min/max manuales del recorrido de camara - independientes del rango
  // teorico (0..roomW-camW): utiles cuando el recorrido real en el juego es
  // mas angosto (deadzone/lookahead u otro limite que el afinador no conoce).
  function clampRangeValue(rangeEl) {
    var v = parseInt(rangeEl.value, 10);
    var min = parseInt(rangeEl.min, 10), max = parseInt(rangeEl.max, 10);
    if (v < min) rangeEl.value = min;
    if (v > max) rangeEl.value = max;
  }
  // El recorrido de camara nunca puede salirse de la sala (la camara real de
  // AGS se clampea siempre a [0, roomSize-camSize]) - si estos valores
  // pudieran irse de ese rango, el rectangulo de limites del navegador queda
  // dibujado fuera del canvas (escala fija a roomW/roomH) y sus manijas ya
  // no se pueden volver a agarrar. Por eso min/max se clampean siempre a los
  // limites fisicos, nunca solo el uno contra el otro.
  document.getElementById('camXMinInput').addEventListener('change', function (ev) {
    var camXRange = document.getElementById('camXRange');
    var maxAttr = parseInt(camXRange.max, 10) || 0;
    var v = Math.max(0, Math.min(parseInt(ev.target.value, 10) || 0, maxAttr));
    camXRange.min = v;
    ev.target.value = v;
    clampRangeValue(camXRange);
    state.camX = parseInt(camXRange.value, 10);
    render();
  });
  document.getElementById('camXMaxInput').addEventListener('change', function (ev) {
    var camXRange = document.getElementById('camXRange');
    var minAttr = parseInt(camXRange.min, 10) || 0;
    var roomLimit = Math.max(0, state.roomW - state.camW);
    var v = Math.max(minAttr, Math.min(parseInt(ev.target.value, 10) || 0, roomLimit));
    camXRange.max = v;
    ev.target.value = v;
    clampRangeValue(camXRange);
    state.camX = parseInt(camXRange.value, 10);
    render();
  });
  document.getElementById('camYMinInput').addEventListener('change', function (ev) {
    var camYRange = document.getElementById('camYRange');
    var maxAttr = parseInt(camYRange.max, 10) || 0;
    var v = Math.max(0, Math.min(parseInt(ev.target.value, 10) || 0, maxAttr));
    camYRange.min = v;
    ev.target.value = v;
    clampRangeValue(camYRange);
    state.camY = parseInt(camYRange.value, 10);
    render();
  });
  document.getElementById('camYMaxInput').addEventListener('change', function (ev) {
    var camYRange = document.getElementById('camYRange');
    var minAttr = parseInt(camYRange.min, 10) || 0;
    var roomLimit = Math.max(0, state.roomH - state.camH);
    var v = Math.max(minAttr, Math.min(parseInt(ev.target.value, 10) || 0, roomLimit));
    camYRange.max = v;
    ev.target.value = v;
    clampRangeValue(camYRange);
    state.camY = parseInt(camYRange.value, 10);
    render();
  });
  document.getElementById('loadRoomBtn').addEventListener('click', loadRoom);

  function setPreviewMode(mode) {
    state.previewMode = mode;
    document.getElementById('modeRoomBtn').classList.toggle('active', mode === 'room');
    document.getElementById('modeCameraBtn').classList.toggle('active', mode === 'camera');
    if (mode === 'room') fitView();
    render();
  }
  document.getElementById('modeRoomBtn').addEventListener('click', function () { setPreviewMode('room'); });
  document.getElementById('modeCameraBtn').addEventListener('click', function () { setPreviewMode('camera'); });

  window.addEventListener('load', loadRoom);
</script>
</body>
</html>";
    }
}
