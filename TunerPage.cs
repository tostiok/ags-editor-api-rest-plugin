namespace ClaudeBridge
{
    // Pagina standalone del afinador de capas de parallax, servida por
    // BridgeServer via GET / (o /tuner). Todo el calculo de posicion en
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
  * { box-sizing: border-box; }
  body { font-family: sans-serif; background:#1e1e1e; color:#ddd; margin:0; display:flex; height:100vh; }
  h3 { margin: 12px 0 4px 0; font-size: 13px; color:#8ab4f8; text-transform: uppercase; }
  #sidebar { width:320px; padding:12px; overflow-y:auto; background:#252526; flex-shrink:0; }
  #main { flex:1; display:flex; flex-direction:column; align-items:center; padding:12px; overflow:auto; }
  canvas { background:#000; border:1px solid #444; cursor:grab; }
  input[type=number] { width:70px; background:#333; color:#ddd; border:1px solid #555; }
  input[type=range] { width:100%; }
  .layer { border:1px solid #444; padding:6px; margin-bottom:6px; border-radius:4px; }
  .layer.selected { border-color:#4ea1ff; background:#2d3f52; }
  label { display:inline-block; font-size:11px; color:#aaa; margin:4px 6px 0 0; }
  button { cursor:pointer; margin-top:6px; }
  #status { font-size:12px; min-height:16px; margin:6px 0; }
  #camInfo { font-size:11px; color:#888; }
  .hint { font-size:11px; color:#888; line-height:1.4; }
</style>
</head>
<body>
  <div id='sidebar'>
    <div class='hint'>Click izquierdo y arrastra una capa para mover su
    posicion base (X/Y) - mantene Shift para restringir el arrastre a un solo
    eje. Boton del medio y arrastra para pan, rueda del mouse para zoom, doble
    click para reencuadrar la sala entera. El rectangulo punteado es la
    ventana de camara simulada (sliders de abajo) - PxPos/PyPos se escriben a
    mano y no pisan nada hasta que aplicas un cambio de capa.</div>
    <h3>Sala</h3>
    <input id='roomNumberInput' type='number' placeholder='numero (vacio = actual)'>
    <button id='loadRoomBtn'>Cargar</button>
    <div id='status'></div>
    <button id='undoBtn' title='Ctrl+Z'>Deshacer</button>
    <button id='redoBtn' title='Ctrl+Shift+Z'>Rehacer</button>
    <h3>Camara virtual</h3>
    <label>Ancho <input id='camWInput' type='number' value='1920'></label>
    <label>Alto <input id='camHInput' type='number' value='1080'></label>
    <label>Camera X</label>
    <input id='camXRange' type='range' min='0' max='0' value='0'>
    <label>Camera Y</label>
    <input id='camYRange' type='range' min='0' max='0' value='0'>
    <div id='camInfo'></div>
    <h3>Capas / objetos</h3>
    <div id='layerList'></div>
  </div>
  <div id='main'>
    <canvas id='canvas' width='960' height='540'></canvas>
  </div>
<script>
  var state = {
    roomNumber: null,
    roomW: 0, roomH: 0,
    camW: 1920, camH: 1080,
    camX: 0, camY: 0,
    objects: [],
    selectedId: null,
    bgImage: null,
    view: { panX: 0, panY: 0, zoom: 1 }
  };
  var dragging = null;
  var undoHistory = [];
  var redoStack = [];
  var canvas = document.getElementById('canvas');
  var ctx = canvas.getContext('2d');

  function post(action, args) {
    return fetch('/', { method: 'POST', body: JSON.stringify({ action: action, args: args || {} }) })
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
    // Ventana de camara simulada (lo que el juego mostraria ahora mismo).
    ctx.strokeStyle = '#ffcc00';
    ctx.setLineDash([6, 4]);
    ctx.lineWidth = 2;
    ctx.strokeRect(toCanvasX(state.camX), toCanvasY(state.camY), state.camW * zoom, state.camH * zoom);
    ctx.setLineDash([]);

    var maxCamX = Math.max(0, state.roomW - state.camW);
    var maxCamY = Math.max(0, state.roomH - state.camH);
    document.getElementById('camInfo').textContent =
      'cam ' + Math.round(state.camX) + ',' + Math.round(state.camY) +
      ' (max ' + maxCamX + ',' + maxCamY + ') recorrido X ' +
      (maxCamX > 0 ? Math.round(100 * state.camX / maxCamX) : 0) + '% - zoom ' + zoom.toFixed(2) + 'x';
  }

  function renderLayerList() {
    var container = document.getElementById('layerList');
    container.innerHTML = '';
    state.objects.forEach(function (o) {
      var div = document.createElement('div');
      div.className = 'layer' + (o.id === state.selectedId ? ' selected' : '');

      var title = document.createElement('div');
      title.innerHTML = `<strong>${o.name || ('obj ' + o.id)}</strong> (id ${o.id})`;
      title.style.cursor = 'pointer';
      title.addEventListener('click', function () {
        state.selectedId = o.id;
        renderLayerList();
        render();
      });
      div.appendChild(title);

      function addField(labelText, field) {
        var label = document.createElement('label');
        label.textContent = labelText;
        var input = document.createElement('input');
        input.type = 'number';
        input.value = o[field];
        input.addEventListener('input', function () {
          o[field] = parseInt(input.value, 10) || 0;
          render();
        });
        label.appendChild(input);
        div.appendChild(label);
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
      var baselineLabel = document.createElement('label');
      baselineLabel.textContent = 'Baseline';
      var baselineInput = document.createElement('input');
      baselineInput.type = 'number';
      baselineInput.value = o.baseline;
      baselineInput.title = o.baselineOverridden ? 'Override manual' : 'Sigue la Y del objeto (default de AGS)';
      baselineInput.addEventListener('input', function () {
        o.baseline = parseInt(baselineInput.value, 10) || 0;
        o.baselineTouched = true;
        render();
      });
      baselineLabel.appendChild(baselineInput);
      div.appendChild(baselineLabel);

      var before = snapshotOf(o);
      var applyBtn = document.createElement('button');
      applyBtn.textContent = 'Aplicar';
      applyBtn.addEventListener('click', function () { applyObject(o, before); });
      div.appendChild(applyBtn);

      container.appendChild(div);
    });
  }

  function snapshotOf(o) {
    return { x: o.x, y: o.y, pxPos: o.pxPos, pyPos: o.pyPos, baseline: o.baseline, baselineTouched: o.baselineTouched };
  }

  function editArgsFor(o) {
    var args = { roomNumber: state.roomNumber, objectId: o.id, x: o.x, y: o.y, pxPos: o.pxPos, pyPos: o.pyPos };
    if (o.baselineOverridden || o.baselineTouched) args.baseline = o.baseline;
    return args;
  }

  function applyObject(o, before) {
    setStatus('Aplicando objeto ' + o.id + '...');
    post('edit_room_object', editArgsFor(o))
      .then(function () {
        setStatus('Objeto ' + o.id + ' actualizado.');
        if (o.baselineTouched) o.baselineOverridden = o.baseline > 0;
        if (before) {
          undoHistory.push({ objectId: o.id, before: before, after: snapshotOf(o) });
          redoStack = [];
        }
      })
      .catch(function (err) { setStatus(err.message, true); });
  }

  function restoreSnapshot(o, snap) {
    o.x = snap.x; o.y = snap.y; o.pxPos = snap.pxPos; o.pyPos = snap.pyPos;
    o.baseline = snap.baseline; o.baselineTouched = snap.baselineTouched;
  }

  function undo() {
    var action = undoHistory.pop();
    if (!action) { setStatus('Nada para deshacer.'); return; }
    var o = state.objects.find(function (x) { return x.id === action.objectId; });
    if (!o) return;
    restoreSnapshot(o, action.before);
    redoStack.push(action);
    post('edit_room_object', editArgsFor(o))
      .then(function () {
        if (o.baselineTouched) o.baselineOverridden = o.baseline > 0;
        setStatus('Deshecho: objeto ' + o.id + '.');
        renderLayerList();
        render();
      })
      .catch(function (err) { setStatus(err.message, true); });
  }

  function redo() {
    var action = redoStack.pop();
    if (!action) { setStatus('Nada para rehacer.'); return; }
    var o = state.objects.find(function (x) { return x.id === action.objectId; });
    if (!o) return;
    restoreSnapshot(o, action.after);
    undoHistory.push(action);
    post('edit_room_object', editArgsFor(o))
      .then(function () {
        if (o.baselineTouched) o.baselineOverridden = o.baseline > 0;
        setStatus('Rehecho: objeto ' + o.id + '.');
        renderLayerList();
        render();
      })
      .catch(function (err) { setStatus(err.message, true); });
  }

  function loadImages(assets) {
    var promises = [];
    var bg = new Image();
    promises.push(new Promise(function (resolve) { bg.onload = resolve; bg.onerror = resolve; }));
    bg.src = '/assets/' + assets.relativeDir + '/' + assets.background;
    state.bgImage = bg;

    var spriteByNumber = {};
    assets.sprites.forEach(function (s) { spriteByNumber[s.spriteNumber] = s.file; });

    state.objects.forEach(function (o) {
      var file = spriteByNumber[o.image];
      if (!file) return;
      var img = new Image();
      promises.push(new Promise(function (resolve) { img.onload = resolve; img.onerror = resolve; }));
      img.src = '/assets/' + assets.relativeDir + '/' + file;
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
            spriteImg: null
          };
        });
        undoHistory = [];
        redoStack = [];
        return post('export_room_assets', {});
      })
      .then(function (assets) { return loadImages(assets); })
      .then(function () {
        var maxCamX = Math.max(0, state.roomW - state.camW);
        var maxCamY = Math.max(0, state.roomH - state.camH);
        var camXRange = document.getElementById('camXRange');
        camXRange.max = maxCamX; camXRange.value = 0;
        var camYRange = document.getElementById('camYRange');
        camYRange.max = maxCamY; camYRange.value = 0;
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

  canvas.addEventListener('wheel', function (ev) {
    ev.preventDefault();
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
    var wasPanning = dragging.panning;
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
  document.getElementById('camWInput').addEventListener('change', function (ev) {
    state.camW = parseInt(ev.target.value, 10) || state.camW;
    document.getElementById('camXRange').max = Math.max(0, state.roomW - state.camW);
    render();
  });
  document.getElementById('camHInput').addEventListener('change', function (ev) {
    state.camH = parseInt(ev.target.value, 10) || state.camH;
    document.getElementById('camYRange').max = Math.max(0, state.roomH - state.camH);
    render();
  });
  document.getElementById('loadRoomBtn').addEventListener('click', loadRoom);

  window.addEventListener('load', loadRoom);
</script>
</body>
</html>";
    }
}
