// The demos of the SnipPro page. Marks are plain objects in the pixels of their picture, as in the app:
// { id, kind, color, size, p: [[x, y], …], t: text, a: angle in degrees, src: part of the scene, hide }
{
  const NS = 'http://www.w3.org/2000/svg';
  const $ = (selector, root = document) => root.querySelector(selector);
  const svg = (tag, attrs = {}, ...kids) => {
    const e = document.createElementNS(NS, tag);
    for (const k in attrs) if (attrs[k] != null) e.setAttribute(k, attrs[k]);
    e.append(...kids);
    return e;
  };
  const html = (tag, props = {}, ...kids) => {
    const { data, ...rest } = props;
    const e = Object.assign(document.createElement(tag), rest);
    Object.assign(e.dataset, data);
    e.append(...kids);
    return e;
  };
  const icon = name => svg('svg', { class: 'icon', 'aria-hidden': 'true' }, svg('use', { href: '#i-' + name }));
  const button = (name, title, click, data) => {
    const b = html('button', { type: 'button', className: 'tool', title, data }, icon(name));
    b.setAttribute('aria-label', title);
    b.onclick = click;
    return b;
  };
  const still = matchMedia('(prefers-reduced-motion: reduce)').matches;
  const wait = ms => new Promise(done => setTimeout(done, ms));
  const clamp = (v, lo, hi) => Math.min(Math.max(v, lo), hi);
  const copy = o => JSON.parse(JSON.stringify(o));
  const FONT = '"Segoe UI", system-ui, sans-serif';
  const COLORS = ['#ff3b30', '#ff9500', '#ffd60a', '#34c759', '#32ade6', '#2f6bff', '#af52de', '#ff2d92', '#111111'];
  const TOOLS = [['pointer', null, 'Pick and move (V)'], ['brush', 'brush', 'Brush'], ['line', 'line', 'Line'], ['arrow', 'arrow', 'Arrow'],
    ['rect', 'rect', 'Rectangle'], ['marker', 'marker', 'Highlighter'], ['text', 'text', 'Text'], ['dot', 'dot', 'Numbered dots']];

  let toastEnd;
  function toast(text) {
    $('#toast').textContent = text;
    $('#toast').classList.add('show');
    clearTimeout(toastEnd);
    toastEnd = setTimeout(() => $('#toast').classList.remove('show'), 2600);
  }

  // ---- Marks ------------------------------------------------------------------------------------------------------

  let lastId = 0;
  const mark = (kind, p, more = {}) => ({ id: ++lastId, kind, p, color: COLORS[0], size: kind === 'text' ? 26 : kind === 'dot' ? 16 : 4, a: 0, ...more });

  const pen = document.createElement('canvas').getContext('2d');
  function textWidth(text, size) {
    pen.font = `600 ${size}px ${FONT}`;
    return pen.measureText(text).width;
  }

  /** The box of a mark before it is turned. */
  function frame(m) {
    const [x, y] = m.p[0];
    if (m.kind === 'text') return { x, y, w: Math.max(10, textWidth(m.t, m.size)), h: m.size * 1.3 };
    if (m.kind === 'dot') return { x: x - m.size, y: y - m.size, w: 2 * m.size, h: 2 * m.size };
    const xs = m.p.map(p => p[0]), ys = m.p.map(p => p[1]);
    const box = { x: Math.min(...xs), y: Math.min(...ys) };
    return { ...box, w: Math.max(...xs) - box.x, h: Math.max(...ys) - box.y };
  }
  const middle = f => [f.x + f.w / 2, f.y + f.h / 2];
  function turn([x, y], degrees, [cx, cy]) {
    const r = degrees * Math.PI / 180, c = Math.cos(r), s = Math.sin(r);
    return [cx + (x - cx) * c - (y - cy) * s, cy + (x - cx) * s + (y - cy) * c];
  }
  const straight = m => m.kind === 'line' || m.kind === 'arrow';
  const name = m => ({ brush: 'Brush', line: 'Line', arrow: 'Arrow', rect: 'Rectangle', marker: 'Highlighter', text: m.t, dot: 'Dot ' + m.t, pic: m.t })[m.kind];

  function smooth(p) {
    if (p.length < 3) return 'M' + p.join('L') + (p.length === 1 ? 'l.1 0' : '');
    let d = `M${p[0]}`;
    for (let i = 1; i < p.length - 1; i++) d += `Q${p[i]} ${(p[i][0] + p[i + 1][0]) / 2} ${(p[i][1] + p[i + 1][1]) / 2}`;
    return d + `L${p.at(-1)}`;
  }

  function draw(m) {
    const f = frame(m), g = svg('g', { class: 'mark', 'data-id': m.id, transform: m.a ? `rotate(${m.a} ${middle(f)})` : null });
    const [a, b] = m.p;
    const line = { fill: 'none', stroke: m.color, 'stroke-width': m.size, 'stroke-linecap': 'round', 'stroke-linejoin': 'round' };
    const hit = d => svg('path', { d, fill: 'none', stroke: 'transparent', 'stroke-width': Math.max(20, m.size * 3), 'pointer-events': 'stroke' });
    if (m.kind === 'pic') {
      const s = m.src, pic = svg('svg', { x: f.x, y: f.y, width: f.w, height: f.h, viewBox: `${s.x} ${s.y} ${s.w} ${s.h}`, preserveAspectRatio: 'none' });
      if (m.lasso) {
        const id = 'lasso' + m.id;
        pic.append(svg('clipPath', { id }, svg('path', { d: 'M' + m.lasso.join('L') + 'Z' })), svg('g', { 'clip-path': `url(#${id})` }, svg('use', { href: '#scene' })));
      } else pic.append(svg('use', { href: '#scene' }));
      g.append(pic, svg('rect', { x: f.x, y: f.y, width: f.w, height: f.h, fill: 'transparent' }));
    } else if (m.kind === 'text') {
      const t = svg('text', { x: f.x, y: f.y + m.size, fill: m.color, 'font-size': m.size, 'font-weight': 600, 'font-family': FONT });
      t.textContent = m.t;
      g.append(svg('rect', { x: f.x, y: f.y, width: f.w, height: f.h, fill: 'transparent' }), t);
    } else if (m.kind === 'dot') {
      const t = svg('text', { x: a[0], y: a[1] + m.size * .37, fill: '#fff', 'font-size': m.size * 1.1, 'font-weight': 600, 'text-anchor': 'middle', 'font-family': FONT });
      t.textContent = m.t;
      g.append(svg('circle', { cx: a[0], cy: a[1], r: m.size, fill: m.color }), t);
    } else if (m.kind === 'rect') {
      const d = `M${f.x} ${f.y}h${f.w}v${f.h}h${-f.w}Z`;
      g.append(svg('path', { ...line, d }), hit(d));
    } else if (straight(m)) {
      const d = `M${a}L${b}`;
      if (m.kind === 'arrow') {
        const r = Math.atan2(b[1] - a[1], b[0] - a[0]), h = 8 + m.size * 3;
        const at = (back, side) => [b[0] - Math.cos(r) * back - Math.sin(r) * side, b[1] - Math.sin(r) * back + Math.cos(r) * side];
        g.append(svg('path', { ...line, d: `M${a}L${at(h * .8, 0)}` }), svg('path', { d: `M${b}L${at(h, h * .45)}L${at(h, -h * .45)}Z`, fill: m.color }));
      } else g.append(svg('path', { ...line, d }));
      g.append(hit(d));
    } else {
      const d = smooth(m.p);
      g.append(svg('path', m.kind === 'marker' ? { ...line, d, 'stroke-width': m.size * 5, opacity: .42, 'stroke-linecap': 'butt' } : { ...line, d }), hit(d));
    }
    return g;
  }

  /** Frame, grips and the round grip that turns, all the same size on the screen: k is the zoom. */
  const GRIPS = [[0, 0], [.5, 0], [1, 0], [1, .5], [1, 1], [.5, 1], [0, 1], [0, .5]];
  function boxOf(f, k, grips, attr) {
    const d = `M${f.x} ${f.y}h${f.w}v${f.h}h${-f.w}Z`, s = 9 / k;
    return [svg('path', { d, class: 'ants under', 'stroke-width': 1.4 / k }), svg('path', { d, class: 'ants', 'stroke-width': 1.4 / k, 'pointer-events': 'none' }),
      ...grips.map(i => {
        const [x, y] = [f.x + f.w * GRIPS[i][0], f.y + f.h * GRIPS[i][1]];
        return svg('g', { [attr]: i, style: `cursor:${['nwse', 'ns', 'nesw', 'ew'][i % 4]}-resize` },
          svg('rect', { x: x - s * 1.3, y: y - s * 1.3, width: s * 2.6, height: s * 2.6, fill: 'transparent' }),
          svg('rect', { x: x - s / 2, y: y - s / 2, width: s, height: s, rx: 2 / k, class: 'grip', 'stroke-width': 1.6 / k }));
      })];
  }

  // ---- A picture whose marks can be drawn, picked, moved, sized, turned and typed -----------------------------------

  class Board {
    marks = []; picked = null; tool = null; color = COLORS[0]; past = []; lines = [];

    /** @param root the svg  @param host the element around it that text is typed in  @param changed called after every change  @param page size of the paper, for snapping */
    constructor(root, host, changed, page) { Object.assign(this, { root, host, changed, page }); }

    get zoom() { return this.root.getScreenCTM()?.a || 1; }
    at(e) {
      const p = new DOMPoint(e.clientX, e.clientY).matrixTransform(this.root.getScreenCTM().inverse());
      return [p.x, p.y];
    }
    find(id) { return this.marks.find(m => m.id === +id); }
    remember() { this.past.push(JSON.stringify(this.marks)); if (this.past.length > 60) this.past.shift(); }
    undo() {
      if (!this.past.length) return;
      this.marks = JSON.parse(this.past.pop());
      if (!this.find(this.picked)) this.picked = null;
      this.changed();
    }
    remove() {
      if (!this.find(this.picked)) return;
      this.remember();
      this.marks = this.marks.filter(m => m.id !== this.picked);
      this.picked = null;
      this.changed();
    }
    double() {
      const m = this.find(this.picked);
      if (!m) return;
      this.remember();
      const twin = { ...copy(m), id: ++lastId, p: m.p.map(([x, y]) => [x + 18, y + 18]) };
      this.marks.push(twin);
      this.picked = twin.id;
      this.changed();
    }
    paint(color) {
      this.color = color;
      const m = this.find(this.picked);
      if (m && m.kind !== 'pic') { this.remember(); m.color = color; }
      this.changed();
    }
    nextDot() { return String(1 + Math.max(0, ...this.marks.filter(m => m.kind === 'dot').map(m => parseInt(m.t) || 0))); }

    handles() {
      const m = this.find(this.picked), k = this.zoom;
      const out = this.lines.map(l => svg('path', { d: l, class: 'guide', 'stroke-width': 1.5 / k }));
      if (!m || m.hide) return out;
      const f = frame(m), turned = svg('g', { transform: m.a ? `rotate(${m.a} ${middle(f)})` : null });
      if (straight(m)) {
        turned.append(...m.p.map(([x, y], i) => svg('g', { 'data-grip': 'end' + i, style: 'cursor:crosshair' }, svg('circle', { cx: x, cy: y, r: 14 / k, fill: 'transparent' }), svg('circle', { cx: x, cy: y, r: 5.5 / k, class: 'grip', 'stroke-width': 1.8 / k }))));
      } else {
        const up = f.y - 26 / k;
        turned.append(...boxOf(f, k, m.kind === 'text' || m.kind === 'dot' ? [0, 2, 4, 6] : [0, 1, 2, 3, 4, 5, 6, 7], 'data-grip'),
          svg('g', { 'data-grip': 'turn', style: 'cursor:grab' }, svg('circle', { cx: f.x + f.w / 2, cy: up, r: 15 / k, fill: 'transparent' }),
            svg('circle', { cx: f.x + f.w / 2, cy: up, r: 8 / k, class: 'grip', 'stroke-width': 1.8 / k }),
            svg('path', { d: `M${f.x + f.w / 2 + 3.5 / k} ${up - 1.5 / k}a${3.8 / k} ${3.8 / k} 0 1 0 ${.3 / k} ${3 / k}`, fill: 'none', stroke: '#111', 'stroke-width': 1.4 / k, 'pointer-events': 'none' })));
      }
      return [...out, turned];
    }

    /** Starts what the pointer does here. Returns false when there is nothing to do. */
    down(e) {
      const at = this.at(e), grip = e.target.closest?.('[data-grip]')?.dataset.grip, hit = this.find(e.target.closest?.('[data-id]')?.dataset.id);
      const before = JSON.stringify(this.marks), last = this.last;
      this.drag = null;
      // The browser reports no double-click here, because the first click has drawn the mark again.
      this.last = { id: hit?.id, time: e.timeStamp };
      if (hit && hit.id === last?.id && e.timeStamp - last.time < 450 && (hit.kind === 'text' || hit.kind === 'dot')) { this.type(hit); return true; }
      if (grip) this.drag = { kind: grip, at, from: copy(this.find(this.picked)) };
      else if (hit && !hit.fixed && (!this.tool || hit.id === this.picked)) {
        this.picked = hit.id;
        this.drag = { kind: 'move', at, from: copy(hit) };
      } else if (this.tool === 'text') {
        e.preventDefault();
        this.type(mark('text', [[at[0], at[1] - 16]], { color: this.color, t: '' }), true);
        return true;
      } else if (this.tool) {
        const kind = this.tool;
        const m = mark(kind, kind === 'dot' || kind === 'brush' || kind === 'marker' ? [at] : [at, at], { color: this.color, t: kind === 'dot' ? this.nextDot() : undefined });
        this.marks.push(m);
        this.picked = m.id;
        this.drag = { kind: 'draw', at, from: copy(m), fresh: true };
      } else { this.picked = null; this.changed(); return false; }
      this.drag.before = before;
      this.changed();
      return true;
    }

    move(e) {
      const d = this.drag, m = this.find(this.picked);
      if (!d || !m) return;
      const at = this.at(e), dx = at[0] - d.at[0], dy = at[1] - d.at[1], o = d.from;
      d.moved = d.moved || Math.hypot(dx, dy) * this.zoom > 3;
      if (!d.moved) return;
      this.lines = [];
      if (d.kind === 'move') {
        const [sx, sy] = e.ctrlKey ? [0, 0] : this.snap(m, dx, dy);
        m.p = o.p.map(([x, y]) => [x + dx + sx, y + dy + sy]);
      } else if (d.kind === 'draw') {
        if (m.kind === 'brush' || m.kind === 'marker') m.p.push(at);
        else if (m.kind === 'dot') m.p = [at];
        else m.p = [d.at, at];
      } else if (d.kind === 'turn') {
        const [cx, cy] = middle(frame(o));
        let a = Math.atan2(at[1] - cy, at[0] - cx) * 180 / Math.PI + 90;
        const stop = Math.round(a / 45) * 45;
        if (e.shiftKey) a = Math.round(a / 15) * 15; else if (!e.ctrlKey && Math.abs(a - stop) < 5) a = stop;
        m.a = Math.round(a * 10) / 10;
      } else if (d.kind.startsWith('end')) m.p[+d.kind[3]] = at;
      else this.size(m, o, GRIPS[d.kind], at);
      this.changed();
    }

    /** The side or corner across from the grip stays where it is, also when the mark is turned. */
    size(m, o, [gx, gy], at) {
      const f = frame(o), c = middle(f), [x, y] = turn(at, -o.a, c);
      const fix = [f.x + f.w * (1 - gx), f.y + f.h * (1 - gy)];
      if (m.kind === 'text' || m.kind === 'dot') {
        const s = clamp(Math.hypot(x - fix[0], y - fix[1]) / Math.hypot(f.w, f.h), .35, 6);
        m.size = o.size * s;
        const b = { w: f.w * s, h: f.h * s };
        b.x = gx ? fix[0] : fix[0] - b.w;
        b.y = gy ? fix[1] : fix[1] - b.h;
        m.p = [m.kind === 'dot' ? [b.x + m.size, b.y + m.size] : [b.x, b.y]];
      } else {
        const sx = gx === .5 || !f.w ? 1 : Math.max(4, Math.abs(x - fix[0])) * Math.sign(x - fix[0] || 1) / f.w * (gx ? 1 : -1);
        const sy = gy === .5 || !f.h ? 1 : Math.max(4, Math.abs(y - fix[1])) * Math.sign(y - fix[1] || 1) / f.h * (gy ? 1 : -1);
        m.p = o.p.map(([px, py]) => [fix[0] + (px - fix[0]) * sx, fix[1] + (py - fix[1]) * sy]);
        if (m.kind === 'pic') { const n = frame(m); m.p = [[n.x, n.y], [n.x + n.w, n.y + n.h]]; }
      }
      if (!o.a) return;
      const n = middle(frame(m)), w = turn(n, o.a, c);
      m.p = m.p.map(([px, py]) => [px + w[0] - n[0], py + w[1] - n[1]]);
    }

    snap(m, dx, dy) {
      if (!this.page) return [0, 0];
      const o = frame(this.drag.from), near = 7 / this.zoom;
      const others = [{ x: 0, y: 0, ...this.page() }, ...this.marks.filter(x => x !== m && !x.hide && !x.fixed).map(frame)];
      const best = (from, length, pos, size, d) => {
        let found = { by: 0, dist: near };
        for (const f of others) for (const t of [0, .5, 1]) for (const u of [0, .5, 1]) {
          const by = f[pos] + f[size] * t - (from + d + length * u);
          if (Math.abs(by) < found.dist) found = { by, dist: Math.abs(by), line: f[pos] + f[size] * t, f };
        }
        return found;
      };
      const h = best(o.x, o.w, 'x', 'w', dx), v = best(o.y, o.h, 'y', 'h', dy);
      const now = { x: o.x + dx + h.by, y: o.y + dy + v.by };
      if (h.f) this.lines.push(`M${h.line} ${Math.min(h.f.y, now.y) - 10}V${Math.max(h.f.y + h.f.h, now.y + o.h) + 10}`);
      if (v.f) this.lines.push(`M${Math.min(v.f.x, now.x) - 10} ${v.line}H${Math.max(v.f.x + v.f.w, now.x + o.w) + 10}`);
      return [h.by, v.by];
    }

    up() {
      const d = this.drag, m = this.find(this.picked);
      this.drag = null;
      this.lines = [];
      if (!d) return;
      // A click without a drag draws nothing, except a dot.
      if (d.fresh && !d.moved && m.kind !== 'dot') { this.marks.pop(); this.picked = null; }
      else if (d.fresh || d.moved) this.past.push(d.before);
      if (m?.kind === 'rect' || m?.kind === 'pic') { const f = frame(m); if (d.fresh) m.p = [[f.x, f.y], [f.x + f.w, f.y + f.h]]; }
      this.changed();
    }

    /** Text is typed right where it will stand. */
    type(m, fresh) {
      $('.typing', this.host)?.blur();
      const f = frame(m), k = this.zoom, box = this.host.getBoundingClientRect();
      const p = new DOMPoint(f.x, f.y).matrixTransform(this.root.getScreenCTM());
      const input = html('input', { className: 'typing', value: m.t, maxLength: 60 });
      input.setAttribute('aria-label', 'Text');
      const fit = () => { input.style.width = Math.max(60, textWidth(input.value, m.size) * k + 14) + 'px'; };
      Object.assign(input.style, { left: p.x - box.left + 'px', top: p.y - box.top + 'px', fontSize: m.size * k + 'px', color: m.kind === 'dot' ? '#111' : m.color });
      input.oninput = fit;
      input.onpointerdown = e => e.stopPropagation();
      input.onkeydown = e => { e.stopPropagation(); if (e.key === 'Enter' || e.key === 'Escape') input.blur(); };
      input.onblur = () => {
        input.onblur = null;
        input.remove();
        const text = input.value.trim();
        if (text && text !== m.t) {
          this.remember();
          if (fresh) this.marks.push(m);
          m.t = text;
          this.picked = m.id;
        }
        this.changed();
      };
      this.host.append(input);
      fit();
      setTimeout(() => { input.focus(); input.select(); });
    }

    key(e) {
      const ctrl = e.ctrlKey || e.metaKey, k = e.key.toLowerCase(), m = this.find(this.picked);
      if (ctrl && k === 'z') this.undo();
      else if (ctrl && k === 'd') this.double();
      else if (k === 'delete' || k === 'backspace') this.remove();
      else if (k === 'v' && !ctrl) { this.tool = null; this.changed(); }
      else if (m && k.startsWith('arrow')) {
        const s = e.shiftKey ? 10 : 1, [x, y] = { arrowleft: [-s, 0], arrowright: [s, 0], arrowup: [0, -s], arrowdown: [0, s] }[k];
        this.remember();
        m.p = m.p.map(p => [p[0] + x, p[1] + y]);
        this.changed();
      } else return false;
      e.preventDefault();
      return true;
    }
  }

  function toolButtons(host, board) {
    for (const [i, kind, title] of TOOLS) host.append(button(i, title, () => { board.tool = kind; if (kind) board.picked = null; board.changed(); }, { tool: kind ?? '' }));
    return () => { for (const b of host.querySelectorAll('[data-tool]')) b.setAttribute('aria-pressed', b.dataset.tool === (board.tool ?? '')); };
  }

  // ---- The snipping overlay -----------------------------------------------------------------------------------------

  const stage = $('#stage'), view = $('#view'), over = $('#over'), hint = $('#hint');
  const W = 1280, H = 720;
  const windows = [
    { name: 'Trail counter', x: 380, y: 110, w: 520, h: 390 }, { name: 'lighthouse.jpg', x: 930, y: 70, w: 300, h: 240 }, { name: 'Packing list', x: 70, y: 330, w: 270, h: 262 },
  ];
  const inside = (f, [x, y]) => x >= f.x && x <= f.x + f.w && y >= f.y && y <= f.y + f.h;
  const windowAt = p => windows.find(w => inside(w, p));
  const MODES = [['area', 'Rectangle (1)', 'Drag over the picture to snip'], ['window', 'Window (2)', 'Click a window'], ['screen', 'Full screen (3)', ''],
    ['free', 'Freeform (4)', 'Draw around anything'], ['several', 'Several windows or areas (5)', 'Click windows, drag areas, then press Done']];
  let mode = 'area', sel = null, lasso = null, pieces = [], hover = null, action = null, demo = 0;

  const board = new Board(view, stage, paintStage);
  const markTools = toolButtons($('#tools'), board);
  for (const [name, title] of MODES) $('#modes').append(button(name, title, () => setMode(name), { mode: name }));
  const done = html('button', { type: 'button', className: 'button done', hidden: true, onclick: openPieces });
  $('#modes').append(done);
  const chip = html('button', { type: 'button', className: 'tool', title: 'Next color', onclick: () => board.paint(COLORS[(COLORS.indexOf(board.color) + 1) % COLORS.length]) }, html('span', { className: 'chip' }));
  chip.setAttribute('aria-label', 'Next color');
  $('#tools').append(chip, button('undo', 'Undo (Ctrl+Z)', () => board.undo()));
  $('#actions').append(button('open', 'Open in editor (Ctrl+E)', openEditor), button('copy', 'Copy (Enter)', () => share('copy')), button('save', 'Save (Ctrl+S)', () => share('save')),
    html('span', { className: 'gap' }), button('scan', 'Get text from picture', readText), html('span', { className: 'gap' }), button('close', 'Close (Esc)', () => setMode(mode === 'screen' ? 'area' : mode)));

  const pathOf = f => `M${f.x} ${f.y}h${f.w}v${f.h}h${-f.w}Z`;
  const shapeOf = () => lasso ? 'M' + lasso.join('L') + 'Z' : pathOf(sel);

  function label(f, text) {
    const k = board.zoom, w = (textWidth(text, 13) + 16) / k, h = 24 / k, y = f.y - h - 8 / k < topEdge() ? f.y + 8 / k : f.y - h - 8 / k;
    const t = svg('text', { x: f.x + 8 / k, y: y + 17 / k, fill: '#fff', 'font-size': 13 / k, 'font-weight': 600, 'font-family': FONT });
    t.textContent = text;
    return svg('g', { 'pointer-events': 'none' }, svg('rect', { x: f.x, y, width: w, height: h, rx: 5 / k, fill: '#202022', opacity: .88 }), t);
  }
  const size = f => `${Math.round(f.w)} × ${Math.round(f.h)}`;
  /** The upper edge of what can be seen of the scene. */
  const topEdge = () => new DOMPoint(0, stage.getBoundingClientRect().top).matrixTransform(view.getScreenCTM().inverse()).y;

  function paintStage() {
    const k = board.zoom, dim = holes => svg('path', { d: `M0 0h${W}v${H}H0Z` + holes.join(''), 'fill-rule': 'evenodd', fill: '#000', opacity: .5 });
    const out = [];
    if (sel && action?.kind !== 'pieces') {
      const clip = svg('clipPath', { id: 'cut' }, svg('path', { d: shapeOf() }));
      out.push(clip, svg('g', { 'clip-path': 'url(#cut)' }, ...board.marks.map(draw)), dim([shapeOf()]));
      if (lasso) out.push(svg('path', { d: shapeOf(), class: 'ants', 'stroke-width': 2 / k }));
      else out.push(...boxOf(sel, k, action?.kind === 'new' ? [] : [0, 1, 2, 3, 4, 5, 6, 7], 'data-side'));
      out.push(...board.handles(), label(sel, size(sel)));
    } else {
      const holes = [...pieces, ...(sel ? [sel] : hover ? [hover] : [])];
      out.push(dim(holes.map(pathOf)));
      holes.forEach((f, i) => out.push(...boxOf(f, k, [], ''), label(f, (i < pieces.length ? `${i + 1}:  ` : '') + size(f))));
    }
    over.replaceChildren(...out);
    markTools();
    $('.chip', chip).style.background = board.color;
    for (const b of $('#modes').querySelectorAll('[data-mode]')) b.setAttribute('aria-pressed', b.dataset.mode === mode);
    done.hidden = mode !== 'several' || !pieces.length;
    done.textContent = `Done (${pieces.length})`;
    placeBars();
  }

  function placeBars() {
    const ready = sel && !action && mode !== 'several' || board.drag;
    const [tools, actions] = [$('#tools'), $('#actions')];
    tools.hidden = actions.hidden = !ready;
    $('#modes').hidden = !!sel && mode !== 'several' || !!demo;
    if (!ready) return;
    const box = stage.getBoundingClientRect(), m = view.getScreenCTM();
    const a = new DOMPoint(sel.x, sel.y).matrixTransform(m), b = new DOMPoint(sel.x + sel.w, sel.y + sel.h).matrixTransform(m);
    const r = { l: a.x - box.left, t: a.y - box.top, r: b.x - box.left, b: b.y - box.top }, gap = 10;
    const [tw, th, aw, ah] = [tools.offsetWidth, tools.offsetHeight, actions.offsetWidth, actions.offsetHeight];
    let tx = r.r + gap;
    if (tx + tw > box.width - 4) tx = r.l - gap - tw < 4 ? Math.min(r.r, box.width) - tw - gap : r.l - gap - tw;
    const ty = clamp(r.t, 4, box.height - th - 4);
    let ay = r.b + gap;
    if (ay + ah > box.height - 4) ay = r.t - gap - ah < 4 ? Math.min(r.b, box.height) - ah - gap : r.t - gap - ah;
    let ax = clamp(r.r - aw, 4, box.width - aw - 4);
    // Both inside the area: side by side.
    if (ax + aw > tx && ax < tx + tw && ay + ah > ty && ay < ty + th) ax = Math.max(4, tx - aw - gap);
    Object.assign(tools.style, { left: tx + 'px', top: ty + 'px' });
    Object.assign(actions.style, { left: ax + 'px', top: ay + 'px' });
  }

  function setMode(next, quiet) {
    mode = next;
    [sel, lasso, pieces, hover, action] = [null, null, [], null, null];
    Object.assign(board, { marks: [], picked: null, tool: null, past: [], drag: null });
    $('.result', stage)?.remove();
    if (mode === 'screen') sel = { x: 0, y: 0, w: W, h: H };
    if (!quiet) hint.textContent = MODES.find(m => m[0] === mode)[2];
    paintStage();
  }

  const span = (a, b) => ({ x: clamp(Math.min(a[0], b[0]), 0, W), y: clamp(Math.min(a[1], b[1]), 0, H), w: Math.abs(clamp(b[0], 0, W) - clamp(a[0], 0, W)), h: Math.abs(clamp(b[1], 0, H) - clamp(a[1], 0, H)) });

  view.addEventListener('pointerdown', e => {
    if (e.button) return;
    // On a touch screen the page has to scroll past the demo until it is taken over.
    if (demo && e.pointerType === 'touch') return;
    if (demo) takeOver();
    $('.typing', stage)?.blur();
    stage.focus({ preventScroll: true, focusVisible: false });
    const at = board.at(e), side = e.target.closest('[data-side]')?.dataset.side;
    view.setPointerCapture(e.pointerId);
    if (mode === 'several') action = { kind: 'pieces', at };
    else if (sel && side) action = { kind: 'side', at, from: { ...sel }, grip: GRIPS[side] };
    else if (sel && (inside(sel, at) || e.target.closest('[data-grip]')) && board.down(e)) return;
    else if (sel && inside(sel, at) && mode !== 'screen') action = { kind: 'shift', at, from: { ...sel }, lasso, marks: copy(board.marks) };
    else if (mode === 'screen') return;
    else {
      Object.assign(board, { marks: [], picked: null, past: [] });
      if (mode === 'window') { sel = windowAt(at) ?? { x: 0, y: 0, w: W, h: H }; hover = null; action = null; settled(); return; }
      action = { kind: mode === 'free' ? 'free' : 'new', at };
      sel = lasso = null;
      if (mode === 'free') action.points = [at];
    }
    hint.textContent = '';
    paintStage();
  });

  view.addEventListener('pointermove', e => {
    if (demo) return;
    if (board.drag) return board.move(e);
    const at = board.at(e);
    if (!action) {
      if ((mode === 'window' || mode === 'several') && !sel && e.pointerType !== 'touch') {
        const next = windowAt(at) ?? null;
        if (next !== hover) { hover = next; paintStage(); }
      }
      return;
    }
    const [dx, dy] = [at[0] - action.at[0], at[1] - action.at[1]], o = action.from;
    if (action.kind === 'new' || action.kind === 'pieces') { if (action.kind === 'new' || Math.hypot(dx, dy) > 6) sel = span(action.at, at); }
    else if (action.kind === 'free') {
      action.points.push([clamp(at[0], 0, W), clamp(at[1], 0, H)]);
      if (action.points.length > 2) { lasso = action.points; sel = frame({ kind: 'brush', p: lasso }); }
    } else if (action.kind === 'shift') {
      const x = clamp(o.x + dx, 0, W - o.w) - o.x, y = clamp(o.y + dy, 0, H - o.h) - o.y;
      sel = { ...o, x: o.x + x, y: o.y + y };
      if (action.lasso) lasso = action.lasso.map(p => [p[0] + x, p[1] + y]);
    } else if (action.kind === 'side') {
      const [gx, gy] = action.grip;
      const a = [o.x + (gx === 0 ? dx : 0), o.y + (gy === 0 ? dy : 0)], b = [o.x + o.w + (gx === 1 ? dx : 0), o.y + o.h + (gy === 1 ? dy : 0)];
      const n = span(a, b);
      if (lasso) lasso = lasso.map(([x, y]) => [n.x + (x - sel.x) * n.w / (sel.w || 1), n.y + (y - sel.y) * n.h / (sel.h || 1)]);
      sel = n;
    }
    paintStage();
  });

  function settled() {
    if (sel && (sel.w < 6 || sel.h < 6)) sel = lasso = null;
    hint.textContent = sel ? 'Now draw on it. Every mark stays movable.' : MODES.find(m => m[0] === mode)[2];
    setTimeout(() => { if (sel) hint.textContent = ''; }, 3500);
    paintStage();
  }

  for (const end of ['pointerup', 'pointercancel']) view.addEventListener(end, e => {
    if (board.drag) return board.up();
    if (!action) return;
    const { kind, at } = action;
    action = null;
    if (kind === 'pieces') {
      if (sel && sel.w > 6 && sel.h > 6) pieces.push(sel);
      else {
        const w = windowAt(at), old = pieces.findLastIndex(p => p === w || !p.name && inside(p, at));
        if (old >= 0) pieces.splice(old, 1); else if (w) pieces.push(w);
      }
      sel = null;
      paintStage();
    } else if (kind === 'shift' || kind === 'side') paintStage();
    else settled();
  });

  stage.addEventListener('keydown', e => {
    if (demo || e.target.closest('input, textarea')) return;
    const ctrl = e.ctrlKey || e.metaKey, k = e.key.toLowerCase();
    if (!ctrl && k >= '1' && k <= '5' && k.length === 1) setMode(MODES[k - 1][0]);
    else if (k === 'escape') setMode(mode === 'screen' ? 'area' : mode);
    else if (k === 'enter' && !e.target.closest('button') && (sel || pieces.length)) mode === 'several' ? openPieces() : share('copy');
    else if (ctrl && k === 's' && sel) share('save');
    else if (ctrl && k === 'e' && sel) openEditor();
    else { board.key(e); return; }
    e.preventDefault();
  });

  function takeOver() {
    demo = 0;
    $('#cursor').setAttribute('hidden', '');
    $('#take').hidden = true;
    stage.classList.add('touch');
    board.color = COLORS[0];
    setMode('area');
  }
  $('#take').onclick = () => { takeOver(); stage.focus({ preventScroll: true, focusVisible: false }); };

  // ---- What can be done with a snip ---------------------------------------------------------------------------------

  /** The snip as a real picture, twice as large as it stands in the scene. */
  async function picture() {
    const defs = svg('defs', {}, svg('clipPath', { id: 'edge' }, svg('path', { d: shapeOf() })));
    const root = svg('svg', { xmlns: NS, width: sel.w * 2, height: sel.h * 2, viewBox: `${sel.x} ${sel.y} ${sel.w} ${sel.h}` }, defs, $('#paints').cloneNode(true),
      svg('g', { 'clip-path': 'url(#edge)' }, $('#scene').cloneNode(true), ...board.marks.map(draw)));
    const url = URL.createObjectURL(new Blob([new XMLSerializer().serializeToString(root)], { type: 'image/svg+xml' }));
    try {
      const image = new Image();
      image.src = url;
      await image.decode();
      const canvas = html('canvas', { width: Math.round(sel.w * 2), height: Math.round(sel.h * 2) });
      canvas.getContext('2d').drawImage(image, 0, 0, canvas.width, canvas.height);
      return await new Promise(made => canvas.toBlob(made, 'image/png'));
    } finally { URL.revokeObjectURL(url); }
  }

  async function share(how) {
    try {
      if (how === 'copy') {
        await navigator.clipboard.write([new ClipboardItem({ 'image/png': picture() })]);
        toast('Copied. Paste it anywhere');
      } else {
        const link = html('a', { href: URL.createObjectURL(await picture()), download: 'Snip.png' });
        link.click();
        setTimeout(() => URL.revokeObjectURL(link.href), 10_000);
        toast('Saved as Snip.png');
      }
    } catch { toast(how === 'copy' ? 'This browser did not allow copying a picture' : 'This browser could not make the picture'); }
  }

  /** The page knows the words of its own scene, so it only plays what Windows' text recognition does in the app. */
  function readText() {
    const found = [...$('#scene').querySelectorAll('text')].map(t => ({ t: t.textContent, b: t.getBBox() })).filter(({ b }) => inside(sel, middle({ x: b.x, y: b.y, w: b.width, h: b.height })))
      .sort((a, b) => a.b.y - b.b.y);
    const rows = [];
    for (const { t, b } of found) {
      const row = rows.at(-1);
      if (row && Math.abs(row.y - b.y) < 6) row.words.push({ t, x: b.x }); else rows.push({ y: b.y, words: [{ t, x: b.x }] });
    }
    const text = rows.map(r => r.words.sort((a, b) => a.x - b.x).map(w => w.t).join('  ')).join('\n');
    if (!text) return toast('No text in this area');
    const beam = svg('rect', { x: sel.x, y: sel.y, width: sel.w, height: 4 / board.zoom, fill: '#2f6bff' });
    if (!still) { over.append(beam); beam.animate([{ transform: 'none' }, { transform: `translateY(${sel.h}px)` }], 700).onfinish = show; } else show();
    function show() {
      beam.remove();
      $('.result', stage)?.remove();
      const area = html('textarea', { value: text });
      area.setAttribute('aria-label', 'Text found in the picture');
      const box = html('div', { className: 'result' }, html('h3', { textContent: 'Text in the picture' }), area,
        html('button', { type: 'button', className: 'button', textContent: 'Copy text', onclick: () => navigator.clipboard.writeText(area.value).then(() => toast('Text copied'), () => area.select()) }),
        html('button', { type: 'button', className: 'button', textContent: 'Close', onclick: () => box.remove() }));
      stage.append(box);
      area.focus({ preventScroll: true });
    }
  }

  function openEditor() {
    const shift = m => ({ ...copy(m), p: m.p.map(([x, y]) => [x - sel.x, y - sel.y]) });
    editor.load(sel.w, sel.h, [mark('pic', [[0, 0], [sel.w, sel.h]], { t: 'Background', fixed: true, src: { ...sel }, lasso }), ...board.marks.map(shift)]);
    touched = true;
    $('#editor').scrollIntoView();
  }
  function openPieces() {
    const x = Math.min(...pieces.map(p => p.x)), y = Math.min(...pieces.map(p => p.y));
    const w = Math.max(...pieces.map(p => p.x + p.w)) - x, h = Math.max(...pieces.map(p => p.y + p.h)) - y;
    editor.load(w, h, pieces.map(p => mark('pic', [[p.x - x, p.y - y], [p.x - x + p.w, p.y - y + p.h]], { t: p.name || 'Area', src: { x: p.x, y: p.y, w: p.w, h: p.h } })));
    touched = true;
    $('#editor').scrollIntoView();
  }

  // ---- The demo that plays until somebody takes over ----------------------------------------------------------------

  const shown = { sel: { x: 366, y: 98, w: 548, h: 416 }, marks: () => [
    mark('marker', [[402, 472], [846, 472]], { color: COLORS[2] }), mark('rect', [[736, 214], [804, 446]]), mark('arrow', [[640, 262], [728, 262]]),
    mark('text', [[492, 243]], { t: 'Busiest day' }), mark('dot', [[838, 306]], { color: COLORS[5], t: '1' }), mark('dot', [[702, 330]], { color: COLORS[5], t: '2' })] };

  async function play() {
    const run = ++demo, cursor = $('#cursor');
    let [x, y] = [260, 60];
    const ok = () => demo === run;
    const point = () => {
      const p = new DOMPoint(x, y).matrixTransform(view.getScreenCTM()), box = stage.getBoundingClientRect();
      cursor.style.transform = `translate(${p.x - box.left}px, ${p.y - box.top}px)`;
    };
    /** Moves the pointer there and calls step on the way. */
    const go = (tx, ty, ms, step) => new Promise(done => {
      const [sx, sy, start] = [x, y, performance.now()];
      requestAnimationFrame(function tick(now) {
        if (!ok()) return done();
        const t = clamp((now - start) / ms, 0, 1), s = t < .5 ? 4 * t ** 3 : 1 - (2 - 2 * t) ** 3 / 2;
        [x, y] = [sx + (tx - sx) * s, sy + (ty - sy) * s];
        point();
        step?.([x, y]);
        if (t < 1) requestAnimationFrame(tick); else done();
      });
    });
    const pause = async ms => { await wait(ms); return ok(); };
    cursor.removeAttribute('hidden');
    while (ok()) {
      setMode('area', true);
      await go(shown.sel.x, shown.sel.y, 900);
      if (!await pause(150)) return;
      action = { kind: 'new' };
      const from = [x, y];
      await go(shown.sel.x + shown.sel.w, shown.sel.y + shown.sel.h, 1300, at => { sel = span(from, at); paintStage(); });
      if (!ok()) return;
      action = null;
      paintStage();
      if (!await pause(450)) return;
      for (const m of shown.marks()) {
        const full = m.p, last = full.at(-1);
        board.color = m.color;
        board.tool = m.kind;
        await go(...full[0], 520);
        if (!ok()) return;
        board.marks.push(m);
        board.picked = full.length > 1 ? m.id : null;
        if (m.kind === 'text') {
          const text = m.t;
          for (let i = 1; i <= text.length; i++) { m.t = text.slice(0, i); paintStage(); if (!await pause(55)) return; }
        } else if (full.length > 1) await go(...last, 620, at => { m.p = [full[0], m.kind === 'marker' ? [at[0], last[1]] : at]; paintStage(); });
        if (!ok()) return;
        m.p = full;
        paintStage();
        if (!await pause(180)) return;
      }
      // The arrow is picked again and moved: nothing is final.
      const arrow = board.marks.find(m => m.kind === 'arrow'), p = arrow.p;
      board.tool = null;
      await go(684, 262, 600);
      if (!ok()) return;
      board.picked = arrow.id;
      const [mx, my] = [x, y];
      const drag = ([ax, ay]) => { arrow.p = p.map(q => [q[0] + ax - mx, q[1] + ay - my]); paintStage(); };
      await go(690, 224, 600, drag);
      if (!await pause(250)) return;
      await go(684, 262, 600, drag);
      if (!ok()) return;
      board.picked = null;
      paintStage();
      await go(600, 560, 700);
      if (!await pause(2600)) return;
      while (!seen) if (!await pause(400)) return;
    }
  }
  let seen = true;
  new IntersectionObserver(([e]) => { seen = e.isIntersecting; }).observe(stage);

  // ---- The editor ---------------------------------------------------------------------------------------------------

  const paper = $('#paper'), desk = $('#desk'), stack = $('#stack');
  const editor = new Board(paper, desk, paintEditor, () => editor.page_);
  editor.page_ = { w: 0, h: 0 };
  const KIND = { pic: 'window', brush: 'brush', line: 'line', arrow: 'arrow', rect: 'rect', marker: 'marker', text: 'text', dot: 'dot' };
  const markPens = toolButtons($('#pens'), editor);
  const swatches = html('span', { className: 'swatches' });
  for (const c of COLORS) {
    const b = html('button', { type: 'button', title: 'Color ' + c, onclick: () => editor.paint(c), data: { c } }, html('i'));
    b.firstChild.style.background = c;
    b.setAttribute('aria-label', 'Color ' + c);
    swatches.append(b);
  }
  const apart = html('button', { type: 'button', className: 'button apart', textContent: 'Pull the layers apart', onclick: () => pull(!stack.classList.contains('apart')) });
  const [undoButton, doubleButton, binButton] = [button('undo', 'Undo (Ctrl+Z)', () => editor.undo()), button('double', 'Duplicate (Ctrl+D)', () => editor.double()), button('bin', 'Delete (Del)', () => editor.remove())];
  $('#commands').append(undoButton, doubleButton, binButton, html('span', { className: 'gap' }), swatches, apart);

  editor.load = (w, h, marks) => {
    pull(showing = false, true);
    editor.page_ = { w, h };
    paper.setAttribute('viewBox', `${-w * .06} ${-h * .1} ${w * 1.12} ${h * 1.2}`);
    Object.assign(editor, { marks, picked: null, tool: null, past: [] });
    paintEditor();
  };

  function paintEditor() {
    const { w, h } = editor.page_;
    paper.replaceChildren(svg('rect', { width: w, height: h, fill: '#fff' }), ...editor.marks.filter(m => !m.hide).map(draw), ...editor.handles());
    markPens();
    const m = editor.find(editor.picked);
    // With nothing in hand, a finger that swipes over the picture scrolls the page.
    paper.style.touchAction = editor.tool || m ? 'none' : 'pan-y';
    undoButton.disabled = !editor.past.length;
    doubleButton.disabled = binButton.disabled = !m;
    for (const b of swatches.children) b.setAttribute('aria-pressed', b.dataset.c === (m?.color ?? editor.color));
    $('#layers').replaceChildren(...editor.marks.toReversed().map(m => {
      const eye = button('eye', 'Show or hide ' + name(m), () => { editor.remember(); m.hide = !m.hide; editor.changed(); if (stack.classList.contains('apart')) pull(true, true); });
      eye.classList.toggle('off', !!m.hide);
      const row = html('li', { className: m.id === editor.picked ? 'on' : '', data: { row: m.id } }, eye,
        html('button', { type: 'button', className: 'pick', onclick: () => { if (m.fixed) return toast('The background stays where it is'); editor.tool = null; editor.picked = m.id; editor.changed(); } }, icon(KIND[m.kind]), html('span', { textContent: name(m) })));
      const light = on => { stack.querySelector(`[data-sheet="${m.id}"]`)?.classList.toggle('over', on); };
      row.onmouseenter = () => light(true);
      row.onmouseleave = () => light(false);
      return row;
    }));
  }

  let folding;
  /** Lifts every layer off the paper as a sheet of its own, or puts them back. */
  function pull(open, now) {
    clearTimeout(folding);
    apart.textContent = open ? 'Put them back' : 'Pull the layers apart';
    if (!open) {
      stack.classList.remove('apart');
      const back = () => { stack.hidden = true; paper.style.visibility = ''; };
      if (now || still) back(); else folding = setTimeout(back, 950);
      return;
    }
    const { w, h } = editor.page_, marks = editor.marks.filter(m => !m.hide), sheets = html('div', { className: 'sheets' });
    editor.picked = null;
    sheets.style.aspectRatio = `${w} / ${h}`;
    sheets.style.setProperty('--lift', clamp(300 / marks.length, 18, 60) + 'px');
    marks.forEach((m, i) => {
      const sheet = svg('svg', { class: 'sheet', viewBox: `0 0 ${w} ${h}`, 'data-sheet': m.id, style: `--i:${i}` }, ...(i ? [] : [svg('rect', { width: w, height: h, fill: '#fff' })]), draw(m));
      const light = on => { sheet.classList.toggle('over', on); $(`[data-row="${m.id}"]`)?.classList.toggle('over', on); };
      sheet.onpointerenter = () => light(true);
      sheet.onpointerleave = () => light(false);
      sheets.append(sheet);
    });
    paintEditor();
    if (!now) stack.classList.remove('apart');
    stack.replaceChildren(sheets);
    stack.hidden = false;
    paper.style.visibility = 'hidden';
    stack.offsetWidth; // The sheets have to lie flat once, or they would not fly.
    stack.classList.add('apart');
  }
  desk.addEventListener('pointermove', e => {
    if (stack.hidden) return;
    const b = desk.getBoundingClientRect();
    stack.style.setProperty('--tx', ((e.clientX - b.left) / b.width - .5) * 24);
    stack.style.setProperty('--ty', ((e.clientY - b.top) / b.height - .5) * -14);
  });

  // The layers show once by themselves how they come apart, until somebody works here.
  let touched = false, showing = false;
  $('#app').addEventListener('pointerdown', () => { touched = true; if (showing) pull(showing = false, true); }, true);
  paper.addEventListener('pointerdown', e => {
    if (e.button) return;
    $('.typing', desk)?.blur();
    desk.focus({ preventScroll: true, focusVisible: false });
    if (editor.down(e) && editor.drag) paper.setPointerCapture(e.pointerId);
  });
  paper.addEventListener('pointermove', e => editor.move(e));
  for (const end of ['pointerup', 'pointercancel']) paper.addEventListener(end, () => editor.up());
  desk.addEventListener('keydown', e => { if (!e.target.closest('input')) editor.key(e); });

  // ---- The other sections -------------------------------------------------------------------------------------------

  const scroller = $('#scroller');
  function follow() {
    const b = scroller.getBoundingClientRect();
    scroller.style.setProperty('--seen', $('.glass').clientHeight + 'px');
    scroller.style.setProperty('--p', still ? 1 : clamp((innerHeight * .8 - b.top) / (innerHeight * .75), 0, 1).toFixed(4));
  }
  addEventListener('scroll', () => requestAnimationFrame(follow), { passive: true });

  const split = $('#split');
  split.oninput = () => $('#compare').style.setProperty('--at', split.value + '%');

  let spoken = 0, speaking = !still;
  function speak(i) {
    spoken = i;
    const { code, texts } = languages[i], [cut, copyText, double, rename, remove, front, , group, , ctrl, shift, del] = texts;
    const items = [['cut', cut, [ctrl, 'X']], ['copy', copyText, [ctrl, 'C']], ['double', double, [ctrl, 'D']], ['text', rename, ['F2']], ['bin', remove, [del]], ['layers', front, [ctrl, shift, '↑']], ['folder', group, [ctrl, 'G']]];
    const list = html('ul', { lang: code, dir: code === 'ar' || code === 'fa' ? 'rtl' : 'ltr' });
    items.forEach(([pic, text, keys], n) => {
      const li = html('li', {}, icon(pic), html('span', { textContent: text }), html('kbd', { textContent: keys.join('+'), dir: 'ltr' }));
      li.style.setProperty('--i', n);
      list.append(li);
    });
    $('#context').replaceChildren(list);
    [...$('#chips').children].forEach((b, n) => b.setAttribute('aria-pressed', n === i));
  }
  languages.forEach((l, i) => $('#chips').append(html('button', { type: 'button', textContent: l.name, lang: l.code, onclick: () => { speaking = false; speak(i); } })));
  speak(0);
  setInterval(() => { if (speaking && !document.hidden) speak((spoken + 1) % languages.length); }, 2600);

  // What GitHub says about the latest release. Without an answer the page reads just as well.
  fetch('https://api.github.com/repos/AJ75nn/SnipPro/releases/latest').then(r => r.ok ? r.json() : Promise.reject()).then(r => {
    const file = r.assets.find(a => a.name === 'SnipPro.exe');
    const text = `Version ${r.tag_name.replace(/^v/, '')}, ${new Date(r.published_at).toLocaleDateString('en', { year: 'numeric', month: 'long', day: 'numeric' })}` + (file ? `, ${Math.round(file.size / 1e6)} MB` : '');
    for (const e of document.querySelectorAll('.release')) e.textContent = text;
  }).catch(() => { });

  // ---- Start --------------------------------------------------------------------------------------------------------

  const start = shown.marks().map(m => ({ ...m, p: m.p.map(([x, y]) => [x - shown.sel.x, y - shown.sel.y]) }));
  editor.load(shown.sel.w, shown.sel.h, [mark('pic', [[0, 0], [shown.sel.w, shown.sel.h]], { t: 'Background', fixed: true, src: shown.sel }), ...start]);
  follow();
  if (still) { sel = shown.sel; board.marks = shown.marks(); $('#take').textContent = 'Start over'; paintStage(); }
  else {
    play();
    new IntersectionObserver(async ([e], self) => {
      if (!e.isIntersecting) return;
      self.disconnect();
      await wait(700);
      if (touched) return;
      pull(showing = true);
      await wait(3800);
      if (showing) pull(showing = false);
    }, { threshold: .7 }).observe(desk);
  }
  new ResizeObserver(() => { paintStage(); paintEditor(); }).observe(stage);
}
