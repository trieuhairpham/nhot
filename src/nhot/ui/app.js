// nhot' web UI. It draws what the engine (nhot.core/Engine.cs) sends and sends back what was pressed.
// The same page is the app window (?mode=app) and the little window over the taskbar (?mode=pop).
'use strict';
const $ = id => document.getElementById(id);
const esc = s => String(s ?? '').replace(/[&<>"']/g, c => '&#' + c.charCodeAt() + ';');
const fold = s => String(s).toLowerCase().normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/đ/g, 'd');
const clock = s => { s = Math.max(0, Math.floor(s || 0)); const h = Math.floor(s / 3600), m = Math.floor(s / 60) % 60, x = String(s % 60).padStart(2, '0'); return h ? `${h}:${String(m).padStart(2, '0')}:${x}` : `${m}:${x}`; };
const i = (n, f) => `<svg class="i${f ? ' f' : ''}" viewBox="0 0 24 24" aria-hidden="true">${IC[n]}</svg>`;
const mode = new URLSearchParams(location.search).get('mode') || 'app';

// ---------------------------------------------------------------- the line to the engine
let pressed = null; // where the button pressed last is
const host = (() => {
  const view = window.chrome?.webview, waiting = new Map();
  let n = 0, listen = () => {};
  const arrive = m => m.t === 'reply' ? (waiting.get(m.n)?.(m.data), waiting.delete(m.n)) : listen(m);
  if (view) view.addEventListener('message', e => arrive(e.data));
  const http = m => fetch('/msg', { method: 'POST', body: JSON.stringify(m) }).then(r => r.json());
  return {
    start(f) {
      listen = f;
      if (view) return void view.postMessage({ a: 'hello' });
      const es = new EventSource('/events'); es.onmessage = e => arrive(JSON.parse(e.data)); es.onopen = () => http({ a: 'hello' });
    },
    send(a, args = {}) { const m = { ...args, a }; if (pressed && (a === 'openApp' || a === 'settings')) m.r = pressed; // the app grows out of this button
       view ? view.postMessage(m) : http(m); },
    ask(a, args = {}) {
      if (!view) return http({ ...args, a });
      return new Promise(done => { waiting.set(++n, done); view.postMessage({ ...args, a, n }); });
    },
  };
})();

// ---------------------------------------------------------------- what we know
let E = { track: null, on: false, pos: 0, dur: 0, next: [], suggested: [], settings: { alarms: [] }, repeat: 0 }, heard = performance.now(), late = 0; // late: what the last report differed by, made up for unseen
let L = { liked: [], playlists: [], recent: [], most: [] }, lyrics = null, sys = null;
const U = { cols: {}, trail: [], menu: false, view: 'home', feed: 'you', arg: '', panel: '', full: false, off: false, kind: 'songs', tool: '', card: true, md: '', imp: null, dust: false, more: null, pages: {}, found: {}, home: undefined, max: false };
const tracks = new Map(), things = new Map();
const keep = t => { tracks.set(t.id, t); return t; };
const now = () => Math.min(E.dur || 1e9, E.pos + (E.on && !E.loading && !E.ad ? (performance.now() - heard) / 1000 * (E.rate || 1) : 0) + late * Math.exp((heard - performance.now()) / 500));
const liked = id => L.liked.some(t => t.id === id);

// ---------------------------------------------------------------- pieces
// Only what differs is changed: what stays keeps its place, its picture, and whatever movement it is in the middle of.
const set = (el, h) => {
  if (el._h === h) return;
  const first = !el._h; el._h = h;
  if (first) { el.innerHTML = h; return; }
  const t = document.createElement('template'); t.innerHTML = h; patch(el, t.content);
};
function patch(a, b) {
  const was = [...a.childNodes], is = [...b.childNodes];
  is.forEach((n, k) => {
    const o = was[k];
    if (!o) a.append(n);
    else if (o.nodeName !== n.nodeName || o.nodeType !== 1 && o.nodeType !== 3 || o.id !== n.id) o.replaceWith(n);
    else if (o.nodeType === 3) { if (o.data !== n.data) o.data = n.data; }
    else {
      if (o.isEqualNode(n)) return;
      for (const { name } of [...o.attributes]) if (!n.hasAttribute(name)) o.removeAttribute(name);
      for (const { name, value } of n.attributes) if (o.getAttribute(name) !== value) { o.setAttribute(name, value); if (name === 'value' && o !== document.activeElement) o.value = value; }
      patch(o, n); delete o._now; // the line being sung is marked anew
    }
  });
  was.slice(is.length).forEach(n => n.remove());
}

// ---------------------------------------------------------------- movement
const calm = matchMedia('(prefers-reduced-motion:reduce)'), ease = k => getComputedStyle(document.documentElement).getPropertyValue(k).trim();
const move = (el, frames, ms = 550, curve = '--spring') => calm.matches || !el ? null : el.animate(frames, { duration: ms, easing: ease(curve) });
/** Shows or hides something that comes from somewhere. Turned round half way, it goes back from where it is. */
function reveal(el, on, away) {
  if (on === !!el._on) return;
  el._on = on;
  if (calm.matches) { el.hidden = !on; return; }
  const c = getComputedStyle(el), at = el._go && !el.hidden ? { transform: c.transform, opacity: c.opacity } : on ? away : { transform: 'none', opacity: 1 };
  el._go?.cancel(); el.hidden = false;
  const go = el._go = el.animate([at, on ? { transform: 'none', opacity: 1 } : away], { duration: on ? 560 : 380, easing: ease('--smooth'), fill: on ? 'none' : 'forwards' });
  go.onfinish = () => { if (el._go !== go) return; el._go = null; if (!on) { el.hidden = true; go.cancel(); } };
}
/** One after the other, from the top down. */
function cascade(list, { from = 0, step = 32, ms = 380, frames = [{ opacity: 0, transform: 'translateY(8px)' }, { opacity: 1, transform: 'none' }] } = {}) {
  if (calm.matches) return;
  [...list].filter(Boolean).slice(0, 40).forEach((el, k) => el.animate(frames, { duration: ms, delay: from + Math.min(k, 16) * step, easing: ease('--smooth'), fill: 'backwards' }));
}
/** What is in a page, in the order it is read. A short list counts line by line, a shelf picture by picture. */
const parts = el => [...el.children].flatMap(c => /\b(two|sh|gr|set)\b/.test(c.className) ? [...c.children].slice(0, 12) : c.children.length && !c.className ? [...c.children].slice(0, 14) : [c]);
const painted = () => requestAnimationFrame(() => requestAnimationFrame(() => host.send('painted')));
/** The little window has come up: now what is in it. */
let entering = 0;
function enter(col) {
  clearTimeout(entering); document.body.classList.remove('hold');
  const fill = root => root.querySelectorAll('.fat,input[type=range]').forEach(e => { const v = parseFloat(e.style.getPropertyValue('--v')) || 0; if (v && !calm.matches) e.animate([{ '--v': 0 }, { '--v': v }], { duration: 620, delay: 60, easing: ease('--smooth'), fill: 'backwards' }); });
  const card = $('cd').querySelector('.card'), new1 = col && $('col-' + col);
  if (new1) { cascade(new1.children, { step: 36, ms: 420, frames: [{ opacity: 0, transform: 'translateX(18px)' }, { opacity: 1, transform: 'none' }] }); fill(new1); }
  else if (U.tool && !col) { const p = $('tool').querySelector('.pan'); cascade(p.querySelectorAll(p.classList.contains('cols') ? '.col>*' : ':scope>*'), { step: 30 }); if (U.tool === 'menu') fill(p); }
  else if (card && !col) cascade(card.querySelectorAll('.t>*,.ct>*,.seek'), { step: 34, ms: 320, frames: [{ opacity: 0, transform: 'translateY(4px)' }, { opacity: 1, transform: 'none' }] });
}
/** Another page of the little window, or one column more: its frame grows, and the page follows. */
let turning = false, queued = null; // what was pressed meanwhile comes right after
async function turnTo(kind, change) {
  if (turning) { queued = [kind, change]; return; }
  turning = true;
  const held = calm.matches ? false : await host.ask('hold', { k: kind }).catch(() => false);
  seen.tool = ''; change(); drawPop.h = 0;
  const col = kind === 'col' ? U.last : '';
  after = () => enter(kind === 'col' ? col || '-' : '');
  if (held === true) { after = () => {}; clearTimeout(entering); entering = setTimeout(entered, 1200); } // it is seen on the way already
  draw();
  if (held !== true) entered();
  turning = false; fresh();
  if (queued) { const q = queued; queued = null; if (held === true) await new Promise(r => setTimeout(r, 450)); turnTo(...q); }
}
let after = null;
function entered() { clearTimeout(entering); const f = after || enter; after = null; f(); }
/** The cover flies between the pill at the top and the page of the lyrics. */
function flyCover(open) {
  const small = $('hd').querySelector('.np1 .cv'), large = $('full').querySelector('.ph2'); if (calm.matches || !small || !large) return;
  const [a, b] = [small, large].map(e => e.getBoundingClientRect()), box = (r, c) => ({ left: r.x + 'px', top: r.y + 'px', width: r.width + 'px', height: r.height + 'px', borderRadius: c });
  if (!a.width || !b.width) return;
  const img = large.querySelector('img:last-of-type') || small.querySelector('img'), f = document.createElement('div'); f.className = 'fly'; if (img) f.append(img.cloneNode());
  $('app').querySelectorAll('.fly').forEach(x => x.remove()); $('app').append(f);
  const way = [box(a, '9px'), box(b, '0px')]; if (!open) way.reverse();
  large.animate([{ opacity: 0 }, { opacity: 0 }], { duration: open ? 300 : 320 });
  if (open) { large.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 180, delay: 260, fill: 'backwards' }); f.animate([{ opacity: 1 }, { opacity: 0 }], { duration: 220, delay: 320, fill: 'both' }); }
  else small.animate([{ opacity: 0 }, { opacity: 0 }], { duration: 300 });
  const go = f.animate(way, { duration: open ? 480 : 340, easing: ease('--smooth'), fill: 'forwards' });
  setTimeout(() => f.remove(), open ? 560 : 340);
}
/** The menu takes room from the page, or gives it back: the text goes first, the pictures come after it. */
function shove(by) {
  if (calm.matches || !by) return;
  for (const c of $('ct').children) c.animate([{ transform: `translateX(${-by}px)` }, { transform: 'none' }], { duration: 440, easing: ease('--smooth') });
  for (const s of $('ct').querySelectorAll('.sh')) [...s.children].slice(0, 9).forEach((t, k) => k && t.animate([{ transform: 'none' }, { transform: `translateX(${-Math.sign(by) * Math.min(k, 6) * 9}px)`, offset: .25 }, { transform: 'none' }], { duration: 520 + k * 20, easing: 'ease-out' }));
}
let seen = {};
/** Where did this redraw lead? */
function travel() {
  const at = { view: U.view + U.arg, tool: U.tool, md: U.md }, was = seen; seen = at;
  if (mode === 'app') {
    at.wait = !!$('ct').querySelector('.wait');
    if (was.view !== undefined && (was.view !== at.view || was.wait && !at.wait)) cascade([$('sr').hidden || was.view === at.view ? null : $('sr'), ...parts($('ct'))], { step: 26, ms: 360 });
  }
  if (at.md && was.md !== at.md) move($('md').firstElementChild, [{ opacity: 0, transform: 'scale(.88)' }, { opacity: 1, transform: 'none' }]);
}
const A = (a, label, cls, inner) => `<button data-a="${esc(a)}" aria-label="${esc(label)}" title="${esc(label)}" class="${cls}">${inner}</button>`;
const small = (u, px) => px > 320 && /i\.ytimg\.com\/vi\/[\w-]{11}\/mqdefault\.jpg$/.test(u) ? u.replace('mqdefault', 'hq720') : /googleusercontent\.com/.test(u) ? u.replace(/=w\d+-h\d+/, `=w${px}-h${px}`) : u;
const cover = (u, px = 120, cls = '') => `<span class="cv ${cls}">${i('music')}${/^(https:|data:image)/.test(u || '') ? `<img src="${esc(small(u, px))}" alt="" loading="lazy" referrerpolicy="no-referrer">` : ''}</span>`;
document.addEventListener('click', e => { if (e.detail) e.target.closest?.('button')?.blur(); }); // the ring is for the keyboard
document.addEventListener('error', e => { if (e.target.tagName === 'IMG') e.target.remove(); }, true);
const eq = '<span class="eq"><i></i><i></i><i></i><i></i></span>';
const wait = '<div class="wait" role="status" aria-label="Đang tải"><i></i><i></i><i></i></div>';
const heart = t => t.id ? A('like:' + t.id, liked(t.id) ? 'Bỏ thích' : 'Thích', 'cb' + (liked(t.id) ? ' lk' : ''), i('heart')) : '';
const sw = (a, on, label) => `<button class="sw" role="switch" aria-checked="${!!on}" aria-label="${esc(label)}" data-a="${a}"></button>`;
const range = (id, v, max, label, x = '') => `<input type="range" id="${id}" min="0" max="${max || 1}" value="${v}" step="any" aria-label="${esc(label)}" style="--v:${v / (max || 1) * 100}" ${x}>`;
function row(t, o = {}) {
  keep(t);
  const end = o.end ?? heart(t) + A('add:' + t.id, 'Thêm vào danh sách phát', 'cb', i('plus')) + A('more:' + t.id, 'Thêm lựa chọn', 'cb', i('ellipsis')) + `<span class="du">${t.duration ? clock(t.duration) : ''}</span>`;
  return `<div class="sg ${o.cur ? 'cur' : ''}">${A(o.a || 'song:' + t.id, 'Phát ' + t.title, 'hit', '')}${o.no ? (E.track?.id === t.id ? eq : `<span class="no">${o.no}</span>`) : ''}${cover(t.cover)}<span class="g"><b class="el">${esc(t.title)}</b><span class="el s">${esc(t.artist)}${t.reason ? ' · ' + esc(t.reason) : ''}</span></span>${end}</div>`;
}
const tile = t => { keep(t); return `<button class="tile" data-a="song:${esc(t.id)}">${cover(t.cover, 300)}<b class="el">${esc(t.title)}</b><span class="el">${esc(t.artist)}</span></button>`; };
const face = t => `<span class="fc">${esc((t.artist || '?').trim()[0] || '?')}${/^https:/.test(t.face || '') ? `<img src="${esc(t.face)}" alt="" loading="lazy" referrerpolicy="no-referrer">` : ''}</span>`;
/** A video as YouTube shows it: its picture with the length on it, and below it the channel, the name, and how often it was seen. */
const card = (t, a, flat) => { keep(t); return `<div class="vc ${flat ? 'fl' : ''} ${E.track?.id === t.id ? 'on' : ''}">${A(a || 'watch:' + t.id, 'Xem ' + t.title, 'hit', '')}<span class="vp">${cover(t.cover, flat ? 300 : 640)}${E.track?.id === t.id ? eq : ''}<em>${t.duration ? clock(t.duration) : ''}</em></span><span class="vm">${flat ? '' : face(t)}<span class="g"><b>${esc(t.title)}</b><span class="el s">${esc(t.artist)}</span><span class="el s">${esc(t.info || t.reason || '')}</span></span>${flat ? '' : A('more:' + t.id, 'Thêm lựa chọn', 'cb', i('ellipsis'))}</span></div>`; };
const cards = l => `<div class="vg">${l.map(t => card(t)).join('')}</div>`;
const KIND = ['', 'Album', 'Nghệ sĩ', 'Playlist'];
const big = c => { things.set(c.id, c); return `<button class="tile ${c.kind === 2 ? 'ar' : ''}" data-a="open:${esc(c.id)}">${cover(c.cover, 300)}<span class="el"><b>${esc(c.title)}</b></span><span class="el">${esc(c.subtitle || KIND[c.kind])}</span></button>`; };
const mine = p => `<button class="tile" data-a="list:${p.id}">${cover(p.tracks[0]?.cover, 300)}<span class="el"><b>${esc(p.name)}</b></span><span class="el">${p.tracks.length} bài</span></button>`;
const list = (l, src) => l.map((t, k) => row(t, { no: k + 1, a: `at:${k}:${t.id}` })).join('');

// ---------------------------------------------------------------- the app window
const wide = () => innerWidth > 900;
function current() { // the tracks of the open page
  const v = U.view;
  return v === 'liked' ? L.liked : v === 'recent' ? L.recent : v === 'list' ? L.playlists.find(p => p.id === U.arg)?.tracks || [] : v === 'page' ? U.pages[U.arg]?.data?.tracks || [] : [];
}
function drawApp() {
  const t = E.track, pad = () => parseFloat(getComputedStyle($('mn')).paddingLeft), menu = $('app').classList.contains('menu') !== !!U.menu && !!$('hd')._h, was = menu ? pad() : 0;
  $('app').className = (E.settings.dark ? '' : 'light ') + (U.view === 'watch' ? 'watch ' : '') + (U.menu ? 'menu' : '');
  const win = A('minimize', 'Thu nhỏ', 'cb', i('minus')) + A('maximize', 'Phóng to', 'cb', i('square')) + A('closeApp', 'Đóng cửa sổ, nhạc vẫn phát', 'cb', i('x'));
  set($('hd'), A('v:home', 'Trang chủ', 'hm', LOGO) + `<div id="lf">${U.trail.length ? A('back', 'Quay lại', 'cb', i('back')) : ''}<button class="sb glass" data-a="v:search" aria-label="Tìm kiếm">${i('search')}<span>Tìm kiếm</span></button></div>` +
    (t ? `<div class="pl glass"><button class="np1" data-a="full" aria-label="Mở lời nhạc" title="Mở lời nhạc">${cover(t.cover)}<span class="nm"><b class="el">${esc(t.title)}</b><span class="el" style="opacity:.75">${esc(E.ad ? 'Quảng cáo YouTube' : E.loading ? 'Đang mở bài' : t.artist)}</span></span></button>${A('previous', 'Bài trước', 'cb', i('prev', 1))}${A('toggle', E.on ? 'Tạm dừng' : 'Phát', 'cb', i(E.on ? 'pause' : 'play', 1))}${A('next', 'Bài tiếp', 'cb', i('next', 1))}<span class="sep h"></span>${E.external ? '' : `<span class="h">${heart(keep(t))}</span>`}${A('shuffle', 'Trộn bài', 'cb h' + (E.shuffle ? ' on' : ''), i('shuffle'))}${A('repeat', ['Lặp: tắt', 'Lặp cả danh sách', 'Lặp một bài'][E.repeat], 'cb h' + (E.repeat ? ' on' : ''), i(E.repeat === 2 ? 'repeat1' : 'repeat'))}${E.external ? '' : A('v:watch', 'Xem video', 'cb' + (U.view === 'watch' ? ' on' : ''), i('monitor'))}${A('panel:queue', 'Danh sách phát', 'cb' + (U.panel === 'queue' ? ' on' : ''), i('list'))}${A('panel:lyrics', 'Lời nhạc', 'cb' + (U.panel === 'lyrics' ? ' on' : ''), i('lyrics'))}<label class="vo h" title="Âm lượng">${i('volume')}${range('vol2', E.settings.volume, 1, 'Âm lượng')}</label><span class="ln"><i data-run></i></span></div>` : '') +
    `<div id="wb">${A('theme', E.settings.dark ? 'Nền sáng' : 'Nền tối', 'cb glass', i(E.settings.dark ? 'sun' : 'moon'))}<div class="glass">${win}</div></div>`);
  island();
  if (menu) shove(pad() - was);
  const open = U.menu ? 'Ẩn menu' : 'Hiện menu';
  $('mb').title = open; $('mb').setAttribute('aria-label', open); $('mb').setAttribute('aria-expanded', !!U.menu); set($('mb'), i(U.menu ? 'menuClose' : 'menuOpen'));
  reveal($('sd'), !!U.menu, { transform: 'translateX(-110%)', opacity: 0 });
  const nav = (v, c, l) => `<button data-a="v:${v}" title="${l}" class="${U.view === v ? 'on' : ''}">${i(c)}<span>${l}</span></button>`;
  set($('sd'), nav('home', 'house', 'Trang chủ') + nav('search', 'search', 'Tìm kiếm') + nav('liked', 'heart', 'Bài đã thích') + nav('recent', 'clock', 'Nghe gần đây') +
    `<h3><em style="font-style:normal">Playlist của bạn</em><button data-a="md:new" aria-label="Tạo playlist" title="Tạo playlist">${i('plus')}</button></h3>` + (L.playlists.length ? '' : '<p>Bấm + để tạo playlist đầu tiên của bạn.</p>') +
    L.playlists.map(p => `<button data-a="list:${p.id}" title="${esc(p.name)}" class="${U.view === 'list' && U.arg === p.id ? 'on' : ''}">${cover(p.tracks[0]?.cover)}<span class="el">${esc(p.name)}</span></button>`).join('') +
    `<button data-a="md:import" title="Lấy playlist từ nơi khác">${i('toLine')}<span>Lấy từ app khác</span></button>` + nav('settings', 'settings', 'Cài đặt'));
  $('sr').hidden = U.view !== 'search';
  set($('qk'), [['songs', 'Bài hát'], ['albums', 'Album'], ['artists', 'Nghệ sĩ'], ['lists', 'Playlist']].map(([k, l]) => `<button data-a="kind:${k}" class="${U.kind === k ? 'on' : ''}">${l}</button>`).join(''));
  set($('ct'), VIEW[U.view]());
  reveal($('sp'), !!U.panel, { transform: 'translateX(100%)', opacity: 1 });
  if (U.panel) set($('sp'), `<div class="hh">${A('panel:queue', 'Danh sách phát', 'cb' + (U.panel === 'queue' ? ' on' : ''), i('list'))}${A('panel:lyrics', 'Lời nhạc', 'cb' + (U.panel === 'lyrics' ? ' on' : ''), i('lyrics'))}${A('panel:', 'Đóng', 'cb', i('x'))}</div>` + (U.panel === 'queue' ? queue() : `<div class="pl2">${words()}</div>`));
  const full = U.full && t, turned = !!full !== !!$('full')._on; reveal($('full'), !!full, { opacity: 0, transform: 'none' });
  if (full) set($('full'), A('full', 'Thu lời nhạc', 'cb tp', i('down')) + `<div class="bl">${cover(t.cover, 200)}</div>${sharp(t)}<div class="dr"></div><div class="w2 glass">${win}</div><div class="lf"><div class="tt"><div><b class="el">${esc(t.title)}</b><span class="el" style="opacity:.8">${esc(t.artist)}</span></div>${heart(keep(t))}</div><div class="seek">${range('sk2', 0, E.dur, 'Tua bài', 'data-seek')}<div><span data-pos></span><span>${E.ad ? 'Quảng cáo' : E.mixing ? 'Đang hòa bài' : ''}</span><span>${clock(E.dur)}</span></div></div><div class="ct">${A('shuffle', 'Trộn bài', 'cb' + (E.shuffle ? ' on' : ''), i('shuffle'))}${A('previous', 'Bài trước', 'cb', i('prev', 1))}${A('toggle', E.on ? 'Tạm dừng' : 'Phát', 'cb big', i(E.on ? 'pause' : 'play', 1))}${A('next', 'Bài tiếp', 'cb', i('next', 1))}${A('repeat', 'Lặp lại', 'cb' + (E.repeat ? ' on' : ''), i(E.repeat === 2 ? 'repeat1' : 'repeat'))}</div></div><div class="rt"><div id="fl">${words()}</div></div><div class="sdb">${A('off', 'Chỉnh lời sớm hay trễ', 'cb' + (U.off ? ' on' : ''), i('sliders'))}${A('crossfade', 'Tự hòa bài: ' + (E.settings.crossfade ? 'bật' : 'tắt'), 'cb' + (E.settings.crossfade ? ' on' : ''), i('blend'))}${A('md:sleep', 'Tắt nhạc sau', 'cb' + (E.sleep ? ' on' : ''), i('moon'))}${A('panel:queue', 'Danh sách phát', 'cb', i('list'))}</div>${U.off ? offset() : ''}`);
  if (turned) { flyCover(!!full); if (full) cascade($('full').querySelectorAll('.lf>*,.rt,.sdb'), { from: 110, step: 45, ms: 420 }); }
}
let isle = 0;
/** The pill in the middle stretches to what is in it, on a spring. */
function island() {
  const p = $('hd').querySelector('.pl'), w = p?.offsetWidth || 0, was = isle; isle = w;
  if (!w || Math.abs(w - was) < 2 || calm.matches) return;
  if (!was) { move(p, [{ opacity: 0, transform: 'scale(.6)' }, { opacity: 1, transform: 'none' }], 650); return; }
  p.animate([{ width: was + 'px' }, { width: w + 'px' }], { duration: 650, easing: ease('--spring') });
}
const sharp = t => `<div class="ph2">${cover(t.cover, 1000)}${E.external || !/^[\w-]{11}$/.test(t.id) || !/ytimg/.test(t.cover) ? '' : `<img src="https://i.ytimg.com/vi/${t.id}/hq720.jpg" alt="" referrerpolicy="no-referrer">`}</div>`;
/** The cover again, large and blurred, behind whatever shows the song. */
const backdrop = t => E.settings.coverColors !== false && /^(https:|data:image)/.test(t.cover || '') ? `<span class="bk" aria-hidden="true"><img src="${esc(small(t.cover, 200))}" alt="" referrerpolicy="no-referrer"></span>` : '';
const words = () => lyrics?.length ? lyrics.map((l, k) => `<p data-l="${k}" data-a="line:${k}"><span>${esc(l.x) || '♪'}</span></p>`).join('') : '<p class="now">Bài này chưa có lời</p>';
const offset = () => { const o = E.settings.lyricOffset; return `<div id="off">Lời đang ${o ? `${o > 0 ? 'sớm' : 'trễ'} hơn ${Math.abs(o).toFixed(1).replace('.', ',')} giây` : 'khớp với bài'}<small style="opacity:.7">Chỉ chỉnh cho bài này, nhot nhớ cho lần sau</small><div class="ro"><button class="bt q" data-a="lo:-0.5">Trễ hơn</button><button class="bt q" data-a="lo:0.5">Sớm hơn</button></div><button data-a="lo:0" style="min-height:32px">Về mặc định</button></div>`; };
const queue = () => `${E.track ? row(E.track, { cur: 1, a: 'full', end: eq }) : '<p class="nil">Chưa phát bài nào</p>'}<h3>Tiếp theo, ${E.next.length} bài${E.next.length ? '<button data-a="clear">Xóa hết</button>' : ''}</h3>${E.next.slice(0, 200).map((t, k) => row(t, { a: 'jump:' + k, end: (k ? A('up:' + k, 'Lên trên', 'cb', i('chevronUp')) : '') + A('remove:' + k, 'Bỏ khỏi danh sách', 'cb', i('x')) })).join('')}<h3>nhot gợi ý tiếp theo<button data-a="again">Chọn lại</button></h3><div class="${U.dust ? 'dust' : ''}">${E.suggested.map(t => row(t, { end: A('add:' + t.id, 'Thêm vào danh sách', 'cb', i('plus')) })).join('') || '<p class="nil" style="padding:14px">Phát một bài để có gợi ý</p>'}</div>`;

const head = (o, l, extra = '') => `<div class="ph ${o.round ? 'ar' : ''}">${cover(o.cover, 544)}<div><h1>${esc(o.title)}</h1><p>${esc(o.sub)}</p><div class="ac">${l.length ? `<button class="wb" data-a="all">${i('play', 1)}Phát tất cả</button><button class="wb q" data-a="mix">${i('shuffle')}Trộn bài</button>` : ''}${extra}</div></div></div>`;
const retry = a => `<div class="nil">Không kết nối được. Kiểm tra mạng rồi thử lại.<br><button class="wb" data-a="${a}">Thử lại</button></div>`;
// Not every video has the large picture: YouTube sends a small grey one in its place.
addEventListener('load', e => { const g = e.target; if (g.tagName === 'IMG' && g.naturalWidth === 120 && /\/hq720\.jpg$/.test(g.src) && g.closest('.cv')) g.src = g.src.replace('hq720', 'mqdefault'); }, true);
/** What Vietnam watches most on YouTube, asked for again every hour. */
function chart() {
  if (U.topAt && Date.now() - U.topAt < 36e5) return;
  U.topAt = Date.now();
  host.ask('top').then(l => { if (Array.isArray(l) && l.length) U.top = l; else U.top ||= []; draw(); });
}
/** What stands below a video on YouTube: what its maker wrote, and what people say about it. */
function talk(t) {
  if (U.cm?.id !== t.id) {
    const c = U.cm = { id: t.id, list: [], next: '' };
    host.ask('about', { id: t.id }).then(r => { if (U.cm !== c) return; c.about = r?.ok ? r.data : false; if (c.about?.talk) { c.next = c.about.talk; say(c); } draw(); });
  }
  const c = U.cm, a = c.about;
  if (a === false) return '<div class="tk"><p class="nil">Chưa lấy được bình luận.<br><button class="wb" data-a="retalk">Thử lại</button></p></div>';
  if (!a) return `<div class="tk">${wait}</div>`;
  const one = (x, k) => `<div class="cm">${face({ artist: x.name.replace('@', ''), face: x.face })}<div class="g"><small><b>${esc(x.name)}</b> ${esc(x.when)}</small><p>${esc(x.text)}</p><small>${x.likes && x.likes !== '0' ? i('heart') + esc(x.likes) : ''}${x.more ? `<button data-a="answers:${k}">${x.open ? 'Ẩn phản hồi' : esc(x.answers || '') + ' phản hồi'}</button>` : ''}</small>${x.open ? (x.said ? x.said.map(y => one({ ...y, more: '' })).join('') : x.failed ? '<small>Chưa lấy được, bấm lại để thử.</small>' : wait) + (x.rest ? `<button class="mr" data-a="moreAnswers:${k}">Xem thêm phản hồi</button>` : '') : ''}</div></div>`;
  return `<div class="tk">${a.text ? `<div class="ds${U.ds === t.id ? ' all' : ''}"><p>${esc(a.text)}</p><button data-a="about">${U.ds === t.id ? 'Thu gọn' : 'Xem thêm'}</button></div>` : ''}
    <h2>${c.count ? esc(c.count) + ' bình luận' : 'Bình luận'}<button data-a="youtube">Viết bình luận trên YouTube</button></h2>${c.list.map(one).join('')}
    ${!a.talk ? '<p class="nil">Video này đã tắt bình luận.</p>' : c.failed ? '<p class="nil">Chưa lấy được bình luận.<br><button class="wb" data-a="moreTalk">Thử lại</button></p>' : c.busy ? wait : c.next ? '<button class="mr" data-a="moreTalk">Xem thêm bình luận</button>' : c.list.length ? '' : '<p class="nil">Chưa có bình luận nào.</p>'}</div>`;
}
async function say(c) {
  if (c.busy || !c.next) return; c.busy = true; c.failed = false;
  const r = await host.ask('comments', { token: c.next }); c.busy = false;
  if (r?.ok) { c.list.push(...r.data.comments); c.next = r.data.next; if (r.data.count) c.count = r.data.count; } else c.failed = true;
  draw();
}
async function answers(x) {
  const r = await host.ask('comments', { token: x.rest || x.more });
  if (r?.ok) { x.said = [...(x.said || []), ...r.data.comments]; x.rest = r.data.next; } else x.failed = true;
  draw();
}
const VIEW = {
  home() {
    const h = U.home, f = U.feed; chart();
    if (h === undefined) { U.home = null; const whose = E.account; host.ask('open', { id: 'home', again: !!U.anew }).then(r => { U.home = whose !== E.account ? undefined : r?.ok ? r.data : false; draw(); }); U.anew = false; }
    const chips = `<div class="chips fd">${[['you', 'Dành cho bạn'], ['top', 'Đang được xem nhiều'], ['recent', 'Nghe gần đây'], ['lists', 'Tuyển chọn hôm nay']].map(([k, l]) => `<button data-a="feed:${k}" class="${f === k ? 'on' : ''}">${l}</button>`).join('')}</div>`;
    const top = () => U.top?.length ? cards(U.top) : U.top ? retry('retop') : wait;
    if (f === 'top') return chips + top();
    if (f === 'recent') return chips + (L.recent.length ? cards(L.recent) : '<div class="nil">Bài bạn nghe quá 30 giây sẽ nằm ở đây.</div>');
    if (f === 'lists') return chips + (h ? `<div class="gr" style="margin-top:20px">${h.more.map(big).join('')}</div>` : h === false ? retry('rehome') : wait);
    if (h?.tracks.length) return chips + cards(h.tracks);
    if (h === null || h === undefined) return chips + wait + '<p class="nil" style="padding-top:0">Đang lấy video từ YouTube của bạn</p>';
    const meanwhile = 'Trong lúc đó, đây là những video nhạc Việt Nam xem nhiều nhất tuần này.', ask = (b, sm, a, l) => `<div class="ask"><span class="g"><b>${b}</b><small>${sm}</small></span><button class="wb" data-a="${a}">${l}</button></div>`;
    return chips + (h && h.how === 'empty' ? ask('YouTube chưa gợi ý video nào cho tài khoản này', 'Thường là do nhật ký xem đang tắt, hoặc tài khoản còn mới. ' + meanwhile, 'rehome', 'Thử lại')
      : !h || h.how === 'failed' ? ask('Chưa lấy được video từ YouTube của bạn', meanwhile, 'rehome', 'Thử lại')
      : ask('Đăng nhập để thấy video YouTube gợi ý cho bạn', meanwhile, 'login', 'Đăng nhập')) + top();
  },
  watch() {
    const t = E.track; if (!t) return '<div class="nil">Chưa phát video nào.</div>';
    const seen = new Set([t.id]), next = [...E.next, ...E.suggested, ...(U.home?.tracks || []), ...(U.top || [])].filter(x => !seen.has(x.id) && seen.add(x.id)).slice(0, Math.max(30, E.next.length));
    return `<div class="wt"><div class="wl"><div class="vd" id="vd">${cover(t.cover, 1000)}${E.external ? `<p>Đang phát từ ${esc(E.external)}</p>` : ''}</div><h1>${esc(t.title)}</h1><div class="wi">${face(t)}<span class="g"><b class="el">${esc(t.artist)}</b><span class="el s">${esc((U.cm?.id === t.id && U.cm.about && [U.cm.about.fans, U.cm.about.views, U.cm.about.date].filter(Boolean).join(' · ')) || t.info || '')}</span></span>${E.external ? '' : heart(keep(t)) + A('more:' + t.id, 'Thêm lựa chọn', 'cb', i('ellipsis'))}${A('panel:lyrics', 'Lời nhạc', 'cb' + (U.panel === 'lyrics' ? ' on' : ''), i('lyrics'))}</div>${E.external ? '' : talk(t)}</div>` +
      `<div class="wr"><h2>Tiếp theo</h2>${next.map((x, k) => card(x, E.next[k]?.id === x.id ? 'jump:' + k : 'watch:' + x.id, 1)).join('') || '<p class="nil">Chưa có video nào</p>'}</div></div>`;
  },
  search() {
    const q = $('q').value.trim(), f = U.found[U.kind];
    if (!q) { chart(); return U.top?.length ? `<h2>Mọi người đang xem</h2><div class="vg">${U.top.slice(0, 12).map(x => card(x)).join('')}</div>` : `<div class="nil">Gõ tên bài, ca sĩ, một câu hát bạn nhớ, hoặc dán link YouTube để phát luôn.</div>`; }
    if (!f || f.q !== q) return wait;
    if (f.list === false) return retry('research');
    return f.list.length ? `<div style="margin-top:16px" class="${U.kind === 'songs' ? 'vg' : 'gr'}">${f.list.map(x => U.kind === 'songs' ? card(x) : big(x)).join('')}</div>` : `<div class="nil">Không thấy gì cho “${esc(q)}”. Thử gõ ít chữ hơn xem sao.</div>`;
  },
  liked: () => head({ title: 'Bài đã thích', sub: L.liked.length + ' bài', cover: L.liked[0]?.cover }, L.liked) + `<div style="margin-top:20px">${L.liked.length ? list(L.liked) : '<div class="nil">Bấm hình trái tim ở bài bạn thích, bài sẽ nằm ở đây.</div>'}</div>`,
  recent: () => `<h2 style="font-size:28px">Nghe gần đây ${L.recent.length ? '<button data-a="wipe">Xóa lịch sử</button>' : ''}</h2>${L.recent.length ? list(L.recent) : '<div class="nil">Bài bạn nghe quá 30 giây sẽ nằm ở đây.</div>'}`,
  list() {
    const p = L.playlists.find(x => x.id === U.arg); if (!p) return '<div class="nil">Playlist này không còn nữa.</div>';
    return head({ title: p.name, sub: p.tracks.length + ' bài', cover: p.tracks[0]?.cover }, p.tracks, `<button class="wb q" data-a="md:delete">${i('trash')}Xóa</button>`) + `<div style="margin-top:20px">${p.tracks.length ? list(p.tracks) : `<div class="nil">Playlist đang trống.<br><button class="wb" data-a="v:search">Tìm bài để thêm</button></div>`}</div>`;
  },
  page() {
    const p = U.pages[U.arg], c = things.get(U.arg);
    if (!p) { U.pages[U.arg] = {}; const id = U.arg; host.ask('open', { id }).then(r => { U.pages[id] = r?.ok ? { data: r.data } : { bad: true }; draw(); }); }
    if (p?.bad) return retry('repage');
    const d = p?.data, l = d?.tracks || [];
    return head({ title: d?.title || c?.title || '', sub: d?.subtitle || c?.subtitle || KIND[c?.kind || 0], cover: d?.cover || c?.cover, round: c?.kind === 2 }, l, l.length && c?.kind !== 2 ? `<button class="wb q" data-a="save">${i('plus')}Lưu thành playlist</button>` : '') +
      (d ? `<div style="margin-top:20px">${list(l)}</div>` + (d.more.length ? `<h2>Xem thêm</h2><div class="gr">${d.more.slice(0, 30).map(big).join('')}</div>` : '') : wait);
  },
  settings() {
    const s = E.settings, y = sys || {};
    const pick = (k, now, o) => `<div class="chips">${o.map(([v, l]) => `<button data-a="set:${k}:${v}" class="${now === v ? 'on' : ''}">${l}</button>`).join('')}</div>`;
    const r = (t, sub, e) => `<div class="ro" style="flex-wrap:wrap"><span class="g" style="flex:1 1 200px">${t}${sub ? `<small>${sub}</small>` : ''}</span>${e}</div>`;
    return `<div class="set"><h2 style="font-size:28px">Cài đặt</h2><h2>Thanh trên taskbar</h2>` +
      r('Thanh nhạc nằm', '', pick('barLeft', !!s.barLeft, [[false, 'Cạnh đồng hồ'], [true, 'Bên trái']])) +
      (y.monitors > 1 ? r('Hiện ở màn hình', '', pick('monitor', s.monitor, Array.from({ length: y.monitors }, (_, k) => [k, k + 1]))) : '') +
      r('Lấy màu từ ảnh bìa', '', sw('flip:coverColors', s.coverColors, 'Lấy màu từ ảnh bìa')) +
      `<h2>Phát nhạc</h2>` + r('Âm lượng của nhot', '', range('vol', s.volume, 1, 'Âm lượng của nhot')) +
      r('Tự hòa bài sau vào bài này', s.crossfade ? s.crossfade + ' giây cuối bài' : 'Đang tắt', pick('crossfade', s.crossfade, [[0, 'Tắt'], [4, '4 giây'], [8, '8 giây'], [12, '12 giây']])) +
      r('Tài khoản YouTube', E.signedIn ? (E.adsAnyway ? 'Đã đăng nhập nhưng vẫn có quảng cáo. Xem lại có đúng tài khoản Premium không.' : 'Đã đăng nhập.') : (E.signedIn === false ? 'Chưa đăng nhập. ' : '') + 'Có Premium thì đăng nhập để nghe không quảng cáo.', `<button class="bt q" data-a="login">${E.signedIn ? 'Đổi tài khoản' : 'Đăng nhập'}</button>`) +
      r('Nền sáng', '', sw('theme', !s.dark, 'Nền sáng')) +
      `<h2>Thông báo</h2>` + r('Hiện thông báo trên thanh', y.notifications === 'denied' ? 'Windows đang chặn nhot đọc thông báo của app khác.' : y.notifications === 'none' ? 'Máy này không cho đọc thông báo của app khác. Báo thức, pin, mưa, lịch họp vẫn hiện.' : 'Popup của Windows vẫn hiện như thường', (y.notifications === 'denied' ? '<button class="bt q" data-a="allowNotifications">Cho phép</button>' : '') + sw('flip:notifications', s.notifications, 'Hiện thông báo')) +
      r('Im lặng', 'Tin nhắn chỉ hiện bong bóng nhỏ trong 5 giây', sw('flip:quiet', s.quiet, 'Im lặng')) +
      r('Báo khi tải xong', 'Theo dõi thư mục Tải xuống', sw('flip:downloads', s.downloads, 'Báo khi tải xong')) +
      r('Thành phố để báo mưa', s.city && s.lat ? 'Đang theo dõi ' + esc(s.city) : 'Để trống nếu không cần', `<form data-f="city" class="ac"><input class="fld" id="city" style="width:170px" aria-label="Thành phố" placeholder="Đà Nẵng" value="${esc(s.city)}"><button class="bt q">Lưu</button></form>`) +
      r('Lịch để nhắc họp', 'Dán link ICS từ Google Calendar hoặc Outlook', `<form data-f="cal" class="ac"><input class="fld" id="cal" style="width:230px" aria-label="Link lịch ICS" placeholder="https://…/basic.ics" value="${esc(s.calendarUrl)}"><button class="bt q">Lưu</button></form>`) +
      `<h2>Máy tính</h2>` + r('Nhớ những gì đã sao chép', 'Giữ tới khi tắt nhot, không lưu ra file', sw('flip:clipboard', s.clipboard, 'Bộ nhớ tạm')) +
      r('Mic', 'Tắt hoặc bật nhanh: Ctrl + Alt + M', sw('mic', y.mic, 'Mic')) + r('Mở cùng Windows', '', sw('startup', y.startup, 'Mở cùng Windows')) +
      `<p style="color:var(--mu);font-size:13px;margin-top:22px">Lịch sử nghe chỉ nằm trên máy này.</p><p style="color:var(--mu);font-size:13px;margin-top:6px"><button data-a="credit" style="font-weight:600;text-decoration:underline;text-underline-offset:3px">@phamtrieuhai_</button></p></div>`;
  },
};

// ---------------------------------------------------------------- the window over the taskbar
function drawPop() {
  const t = E.track;
  const card = U.card && t && !U.tool;
  if (drawPop.card && !t && !U.tool) host.send('hide'); // its song is gone
  drawPop.card = !!card;
  set($('cd'), card ? `<div class="card">${backdrop(t)}${cover(t.cover, 544)}<div class="t"><b class="el">${esc(t.title)}</b><span class="el" style="opacity:.8">${esc(E.external ? [t.artist, 'từ ' + E.external].filter(Boolean).join(' · ') : E.ad ? 'Quảng cáo YouTube' : E.loading ? 'Đang mở bài' : t.artist)}</span></div><div class="ct">${E.external ? '' : heart(keep(t))}${A('previous', 'Bài trước', 'cb', i('prev', 1))}${A('toggle', E.on ? 'Tạm dừng' : 'Phát', 'cb big', i(E.on ? 'pause' : 'play', 1))}${A('next', 'Bài tiếp', 'cb', i('next', 1))}${A('openApp', 'Mở app nhạc', 'cb', i('expand'))}</div><div class="seek">${range('sk1', 0, E.dur, 'Tua bài', 'data-seek')}<div><span data-pos></span><span>${clock(E.dur)}</span></div></div></div>` : '');
  document.body.classList.toggle('tall', !!U.tool);
  const cols = U.tool === 'menu' ? ['setup', 'tools'].filter(k => U.cols[k]) : [];
  set($('tool'), U.tool ? cols.length ? `<div class="pan cols"><div class="col">${TOOL.menu()}</div>${cols.map(k => `<div class="col" id="col-${k}">${COL[k]()}</div>`).join('')}</div>` : `<div class="pan">${TOOL[U.tool]()}</div>` : '');
  const h = Math.ceil($('pop').getBoundingClientRect().height), w = U.tool === 'place' ? 650 : U.tool ? 324 + cols.length * 314 : 392;
  if (h && h + w !== drawPop.h) { drawPop.h = h + w; host.send('popSize', { v: h, w, s: U.tool + ':' + cols }); }
}
const tint = n => ['#2A7AB8', '#2C8F5B', '#B36A1C', '#8A4FB0', '#C94C7C', '#33474F'][[...n].reduce((a, c) => a + c.charCodeAt(), 0) % 6];
const title = (t, back = 'tools') => `<h2>${A('tool:' + back, 'Quay lại', 'cb back', i('left'))}${t}${A('hide', 'Đóng', 'cb', i('x'))}</h2>`;
const sleepChips = () => `<div class="chips">${[15, 30, 45, 60].map(m => `<button data-a="sleep:${m}">${m} phút</button>`).join('')}<button data-a="sleep:-1" class="${E.sleep === -1 ? 'on' : ''}">Hết bài này</button></div>${E.sleep ? `<p style="margin-top:12px">${E.sleep > 0 ? `Còn khoảng ${Math.ceil(E.sleep / 60)} phút` : 'Tắt khi hết bài này'}</p><button class="lk2" data-a="sleep:0">Bỏ hẹn giờ</button>` : ''}`;
const app = (v, k) => `<div class="li"><span class="ap" style="background:${v.id ? tint(v.name) : '#48484a'}">${v.icon ? `<img src="${esc(v.icon)}" alt="">` : v.id ? esc(v.name[0].toUpperCase()) : i('volume')}</span><span class="el nme">${esc(v.name)}</span>${range('v' + k, v.volume, 100, v.name, `data-vol="${esc(v.id)}"`)}<span class="n">${Math.round(v.volume)}%</span></div>`;
const out = o => `<button class="li" data-a="output:${esc(o.id)}"><span class="rd ${o.on ? 'on' : ''}">${i('speaker')}</span><span class="g"><b class="el">${esc(o.name)}</b><small class="el">${esc(o.sub)}</small></span>${o.on ? `<span style="color:var(--ac)">${i('check')}</span>` : ''}</button>`;
/** Hidden for now: "show: true" brings it back. Where a coffee can be paid: a picture in this folder, a link, or both. With neither, the menu does not offer it. */
const COFFEE = { show: false, image: 'coffee.png', bank: 'Techcombank', name: 'PHAM TRIEU HAI', note: 'Bố em Nhót', account: '19036733476015', link: '' };
/** The pets are drawn and can hop on the bar, but are not offered yet. */
const PETS = false;
/** The two columns the menu opens to its right. On their own they are pages. */
/** Where the sound goes: the one in use, and with the arrow all of them. */
const outs = all => `<button class="sec in ${U.outs ? 'dn' : ''}" data-a="outs" aria-expanded="${!!U.outs}">Phát ra<span>${i('down')}</span></button>` + ((U.outs ? all : all.filter((o, k) => all.some(x => x.on) ? o.on : !k)).map(out).join('') || '<small>Không thấy loa nào</small>') + (U.outs ? `<button class="li" data-a="bluetooth">${i('plus')}<span class="g">Ghép tai nghe, loa mới</span></button>` : '');
const COL = {
  setup() {
    const s = E.settings, r = (k, ic, l, sub, on = s[k], a = 'flip:' + k) => `<div class="li">${i(ic)}<span class="g">${l}${sub ? `<small>${sub}</small>` : ''}</span>${sw(a, on, l)}</div>`;
    const go = (a, ic, l) => `<button class="li" data-a="${a}">${i(ic)}<span class="g">${l}</span>${i('right')}</button>`;
    return `<div class="box"><small>Lyrics</small><div class="li">${i('timer')}<span class="g">Độ lệch lời</span>${A('lo:-0.5', 'Trễ hơn', 'cb', i('minus'))}<b class="n">${s.lyricOffset.toFixed(1).replace('.', ',')}s</b>${A('lo:0.5', 'Sớm hơn', 'cb', i('plus'))}</div>${r('', 'music', 'Chỉ hiện tên bài', '', !s.barLyrics, 'title0')}${r('barDisc', 'disc', 'Chỉ hiện đĩa nhạc')}${r('coverColors', 'palette', 'Nền màu ảnh bìa')}${go('tool:place', 'smile', 'Chủ đề Giáng sinh, Tết')}</div>
      <div class="box"><small>Thông báo</small>${sys?.notifications === 'denied' ? '<button class="bt w" data-a="allowNotifications">Cho nhot đọc thông báo</button>' : ''}${r('notifications', 'bell', 'Hiện thông báo', 'Tự tắt sau 5 giây')}${r('noticeApp', 'tag', 'Hiện tên app')}${r('noticePicture', 'picture', 'Hiện hình của app gửi')}${r('noticeText', 'message', 'Hiện đoạn tin nhắn')}${r('noticeReply', 'reply', 'Nút trả lời nhanh', 'Mở ngay app đó để trả lời')}${r('hideBanners', 'bellOff', 'Ẩn popup của Windows', 'Từ tin thứ hai của mỗi app')}${go('sample', 'play', 'Xem thử thông báo')}</div>
      <div class="box"><small>Báo của máy</small>${r('noticeSystem', 'battery', 'Pin, mạng, CPU, mic')}${r('downloads', 'download', 'Tải xong file')}${r('noticeVolume', 'volume', 'Âm lượng, độ sáng')}${r('noticeCopy', 'clipboard', 'Chép, dán, chụp màn hình')}${r('noticeBuds', 'headphones', 'Nối tai nghe')}${r('clipboard', 'layers', 'Nhớ những gì đã chép')}</div>
      <div class="box"><small>Khác</small>${go('sampleBuds', 'headphones', 'Thử popup tai nghe')}${go('openData', 'file', 'Mở thư mục cài đặt')}</div>`;
  },
  tools() {
    const a = E.settings.alarms[0], [h, m] = (a?.at || '07:00').split(':'), y = sys;
    const wheel = (v, k, l) => `<span class="wh">${A(`al:${k}:1`, l + ' tăng', '', i('up'))}${A(`al:${k}:-1`, l + ' giảm', '', i('down'))}</span>`;
    const c = (k, l, now) => `<button data-a="${k}" class="${now ? 'on' : ''}">${l}</button>`;
    const li = (ic, l) => `<div class="li">${i(ic)}<span class="g">${l}</span></div>`;
    const use = (ic, l, v) => `<div class="li">${i(ic)}<span class="nme">${l}</span><span class="us" role="meter" aria-label="${l}" aria-valuemin="0" aria-valuemax="100" aria-valuenow="${v}"><i style="width:${Math.min(100, Math.max(0, v))}%"></i></span><span class="n">${v}%</span></div>`;
    const kb = v => v >= 1048576 ? (v / 1048576).toFixed(1).replace('.', ',') + ' MB/s' : Math.round(v / 1024) + ' KB/s';
    return `<div class="box"><div class="li">${i('alarm')}<span class="g">Báo thức</span>${sw('alarm1', a?.on, 'Báo thức')}</div><div class="tm ${a?.on ? 'on' : ''}">${wheel(h, 'h', 'Giờ')}<b>${h}</b><b>:</b><b>${m}</b>${wheel(m, 'm', 'Phút')}</div><button class="li" data-a="tool:clock">${i('plus')}<span class="g">${E.settings.alarms.length > 1 ? `Xem cả ${E.settings.alarms.length} báo thức` : 'Thêm báo thức khác'}</span>${i('right')}</button></div>
      <div class="box"><small>Hẹn giờ${E.timer > 0 ? `<i>còn ${Math.ceil(E.timer / 60)} phút</i>` : ''}</small><div class="chips">${[5, 10, 15, 30].map(v => c('timer:' + v, v + ' ph')).join('')}${E.timer > 0 ? c('timer:0', 'Hủy', 1) : c('timer:60', '1 giờ')}</div></div>
      <div class="box"><small>Tập trung<i>${E.focus ? 'còn ' + clock(E.focus.left) : '25 phút làm · 5 phút nghỉ'}</i></small>${E.focus ? `<div class="ac" style="margin:0"><button class="bt q" data-a="focusPause">${E.focus.paused ? 'Tiếp tục' : 'Tạm dừng'}</button><button class="bt" data-a="focus:0">Kết thúc</button></div>` : `<button class="bt w" data-a="focus:25">Bắt đầu</button>`}</div>
      <div class="box"><small>Tắt nhạc sau${E.sleep ? `<i>${E.sleep > 0 ? `còn ${Math.ceil(E.sleep / 60)} phút` : 'khi hết bài này'}</i>` : ''}</small><div class="chips">${[15, 30, 45].map(v => c('sleep:' + v, v + ' ph')).join('')}${E.sleep ? c('sleep:0', 'Hủy', 1) : c('sleep:60', '1 giờ')}${c('sleep:-1', 'Hết bài', E.sleep === -1)}</div></div>
      <div class="box"><small>Task Manager<i>${esc(E.weather || '')}</i></small>${y ? use('cpu', 'CPU', y.cpu) + use('memory', 'RAM', y.ram) + (y.disk >= 0 ? use('disk', 'Disk', y.disk) : '') + (y.battery >= 0 ? use('battery', 'Pin', y.battery) : '') + li('wifi', y.net ? esc(y.net.name) + (y.net.down >= 0 ? ` · ↓${kb(y.net.down)} ↑${kb(y.net.up)}` : '') : 'Không có mạng') + `<button class="li" data-a="mic">${i(y.mic === false ? 'micOff' : 'mic')}<span class="g">${y.mic === false ? 'Mic đang tắt' : 'Mic đang bật'} · Ctrl + Alt + M</span></button>` + (y.meeting ? li('calendar', esc(y.meeting)) : '') : wait}</div>
      <div class="box sp"><small>Cấu hình máy</small>${y?.specs ? y.specs.map(p => `<div class="li">${i(p.icon)}<span class="g"><b>${esc(p.title)}</b><small>${esc(p.text)}</small></span></div>`).join('') || '<small>Windows không cho đọc cấu hình máy này</small>' : wait}</div>`;
  },
};
const TOOL = {
  menu() {
    const t = E.track, s = E.settings, y = sys, c = y?.clips[0];
    const sec = (l, go) => `<button class="sec ${U.cols[go] ? 'on' : ''}" data-a="col:${go}" aria-expanded="${!!U.cols[go]}">${l}<span>${i(U.cols[go] ? 'left' : 'right')}</span></button>`;
    const tile = (a, ic, l, on, sub) => `<button class="box tg ${on ? 'on' : ''}" data-a="${a}"><span class="rd">${i(ic)}</span><span><b>${l}</b><small>${sub || (on ? 'Đang bật' : 'Đang tắt')}</small></span></button>`;
    const none = v => y && v == null ? 'Máy không có' : '';
    const dot = (k, ic, l) => `<button data-a="flip:${k}" aria-pressed="${!!s[k]}" class="${s[k] ? 'on' : ''}"><span class="rd">${i(ic)}</span>${l}</button>`;
    const fat = (id, ic, v, l, x = '') => `<label class="fat" style="--v:${v}">${i(ic)}<input type="range" id="${id}" min="0" max="100" value="${v}" aria-label="${l}" ${x}><b class="n">${Math.round(v)}%</b></label>`;
    return `<div class="np">${t ? backdrop(t) : ''}<button class="np0" data-a="openApp" title="Mở app nhạc">${cover(t?.cover, 226)}<span><b class="el">${esc(t?.title || 'Chưa phát nhạc')}</b><span class="el">${esc(t ? t.artist : 'Bấm để mở app nhạc')}</span></span></button>${t ? A('toggle', E.on ? 'Tạm dừng' : 'Phát', 'cb', i(E.on ? 'pause' : 'play', 1)) : ''}</div>` +
      sec('Tiện ích', 'tools') + `<div class="t2">${tile('flip:quiet', 'bellOff', 'Im lặng', s.quiet)}${tile('tool:focus', 'moon', 'Tập trung', E.focus, E.focus ? 'Còn ' + clock(E.focus.left) : '')}${tile('air', 'plane', 'Chế độ bay', y?.radio?.air, none(y?.radio?.air))}${tile('bt', 'bluetooth', 'Bluetooth', y?.radio?.bt, none(y?.radio?.bt))}</div>` +
      sec('Thiết lập nhot', 'setup') + `<div class="box t3">${dot('barLyrics', 'music', 'Lời nhạc')}${dot('notifications', 'bell', 'Thông báo')}${dot('noticeBuds', 'headphones', 'Tai nghe')}</div>` +
      (y ? `<div class="box">${y.volumes.length ? `<button class="sec in ${U.apps ? 'dn' : ''}" data-a="apps" aria-expanded="${!!U.apps}">Âm lượng${y.brightness >= 0 ? ', độ sáng' : ''}<span>${i('down')}</span></button>` : ''}${fat('v0', 'volume', y.master, 'Âm lượng chung', 'data-vol=""')}${y.brightness >= 0 ? fat('bri', 'sun', y.brightness, 'Độ sáng màn hình') : ''}${U.apps ? y.volumes.map((v, k) => app(v, k + 1)).join('') : ''}</div>
      <div class="box ou">${outs(y.outputs)}</div>` : wait) +
      (s.clipboard ? `<div class="box"><button class="sec in" data-a="tool:clips">Bộ nhớ tạm<span>${i('right')}</span></button>${c ? `<button class="li" data-a="copy:0" title="Chép lại">${c.image ? `<img class="pic" src="${esc(c.image)}" alt=""><span class="g">Ảnh <small class="sz">${esc(c.text)}</small></span>` : `${i('clipboard')}<span class="g el">${esc(c.text)}</span>`}</button>` : '<small>Chưa chép gì</small>'}</div>` : '') +
      `<div class="box"><button class="li" data-a="settings">${i('settings')}<span class="g">Cài đặt</span>${i('right')}</button><button class="li" data-a="tool:place">${i('panel')}<span class="g">Dọn taskbar, dời lyrics</span>${i('right')}</button><div class="li">${i('power')}<span class="g">Khởi động cùng Windows</span>${sw('startup', y?.startup, 'Khởi động cùng Windows')}</div><button class="li" data-a="update">${i('download')}<span class="g">${y?.update === 'found' ? 'Có bản mới, bấm để cài' : y?.update === 'busy' ? 'Đang kiểm tra...' : 'Kiểm tra cập nhật'}${y?.version ? ' · bản ' + esc(y.version) : ''}</span></button>${COFFEE.show && (COFFEE.image || COFFEE.link) ? `<button class="li" data-a="tool:coffee">${i('milk')}<span class="g">Ủng hộ em Nhót hộp sữa nhé</span>${i('right')}</button>` : ''}<button class="li red" data-a="quit">${i('logout')}<span class="g">Thoát</span></button></div>`;
  },
  tools: () => title('Tiện ích', 'menu') + COL.tools(),
  setup: () => title('Thiết lập nhot', 'menu') + COL.setup(),
  place() {
    const s = E.settings, w = sys?.taskbar, t = E.track, pv = U.pv || 'play';
    const r = (a, ic, l, on, sub) => `<div class="li">${i(ic)}<span class="g">${l}${sub ? `<small>${sub}</small>` : ''}</span>${sw(a, on, l)}</div>`;
    const seg = (o, now, k) => `<div class="seg">${o.map(([v, l]) => `<button data-a="${k}:${v}" class="${String(now) === String(v) ? 'on' : ''}">${l}</button>`).join('')}</div>`;
    const spot = `${s.barLeft ? 'left' : 'right'}:${(s.barLeft ? 12 : 82) + s.barShift / 1920 * 606}px`;
    const mini = `<span class="mb1 ${s.barDisc ? 'dc' : ''}">${cover(t?.cover)}${s.barDisc ? '' : `<b class="el">${s.barLyrics ? 'Nhạc lên <i>rồi</i>' : esc(t?.title || 'Tên bài hát')}</b>${eq}`}</span>`;
    return title('Thanh taskbar', 'menu') +
      `<div class="pv ${E.season}"><div class="tb ${w?.center ? 'mid' : ''}"><span class="ic"><i style="background:#3b9cf5"></i>${w?.search !== false ? i('search') : ''}${w?.view ? i('layers') : ''}<i style="background:#f4b942"></i><i style="background:#2fae7a"></i><i style="background:#e0567f"></i></span><span class="tr">10:54<br>1/1</span>${w?.widgets ? `<span class="wd">${i('sun')}</span>` : ''}${s.barOn ? `<div id="pvb" style="${spot}" title="Kéo để dời">${s.pet !== 'none' ? `<img src="pets/${s.pet}${pv === 'play' ? '' : '-z'}.png" alt="">` : ''}${mini}${pv === 'msg' ? `<span class="mb2"><u>M</u><b>Minh</b></span>` : ''}</div>` : ''}</div></div>` +
      seg([['play', 'Đang phát nhạc'], ['msg', 'Có tin nhắn']], pv, 'pv') +
      `<div class="c2"><div class="box"><h3>${i('panel')}Nút trên taskbar</h3>${w ? r('tbar:search', 'search', 'Tìm kiếm', w.search) + r('tbar:view', 'layers', 'Task View', w.view) + r('tbar:widgets', 'sun', 'Thời tiết, widget', w.widgets) : wait}</div>
      <div class="box"><h3>${i('swap')}Vị trí icon</h3>${w ? seg([[true, 'Ở giữa'], [false, 'Bên trái']], w.center, 'tcen') : wait}${r('flip:barOn', 'music', 'Thanh lyrics của nhot', s.barOn)}<button class="bt w" data-a="tidy">Dọn gọn</button></div></div>
      <div class="box"><h3>${i('move')}Thanh lyrics<small>Kéo thanh trong hình ở trên, thanh thật chạy theo</small><button class="q2" data-a="home0">Về vị trí mặc định</button></h3>
      <div class="c2 f">${r('flip:barDrag', 'grip', 'Kéo ngay trên taskbar', s.barDrag, 'Bật thì kéo để dời, không tua nhạc')}${r('title0', 'music', 'Chỉ hiện tên bài', !s.barLyrics)}${r('flip:barHide', 'down', 'Ẩn theo taskbar', s.barHide, 'Taskbar tự ẩn thì lyrics ẩn cùng')}${r('flip:barDisc', 'disc', 'Chỉ hiện đĩa nhạc', s.barDisc)}</div>
      <div class="c2 f"><div><small>Nằm ở</small>${seg([[false, 'Cạnh đồng hồ'], [true, 'Bên trái']], s.barLeft, 'set:barLeft')}</div><div><small>Độ dài, hoặc lăn chuột trên thanh</small><input type="range" id="bw" min="200" max="640" value="${s.barWidth}" step="4" aria-label="Độ dài thanh" style="--v:${(s.barWidth - 200) / 4.4}"></div>${sys?.monitors > 1 ? `<div><small>Màn hình</small>${seg(Array.from({ length: sys.monitors }, (_, k) => [k, k + 1]), s.monitor, 'set:monitor')}</div>` : ''}</div>
      <div class="c2 f"><div><small>Chủ đề · Tháng 12 và dịp Tết tự đổi</small>${seg([['auto', 'Theo mùa'], ['noel', 'Giáng sinh'], ['tet', 'Tết'], ['none', 'Không']], s.theme, 'word:theme')}</div>${PETS ? `<div><small>Thú cưng</small><div class="seg pt">${[['none', 'Không'], ['cat', 'Mèo'], ['dog', 'Cún'], ['goat', 'Dê'], ['dragon', 'Rồng']].map(([v, l]) => `<button data-a="word:pet:${v}" class="${s.pet === v ? 'on' : ''}" aria-label="${l}" title="${l}">${v === 'none' ? l : `<img src="pets/${v}.png" alt="">`}</button>`).join('')}</div></div>` : ''}</div></div>`;
  },
  coffee: () => title('Ủng hộ em Nhót', 'menu') + `<p style="margin-bottom:12px">Ủng hộ em Nhót hộp sữa nhé, em Nhót cảm ơn cô chú và các bác ạ!</p>${COFFEE.image ? `<img src="${esc(COFFEE.image)}" alt="Mã QR ủng hộ" style="width:100%;border-radius:14px;background:#fff">` : ''}<div class="box pay"><div><small>Ngân hàng</small><b>${esc(COFFEE.bank)}</b></div><div><small>Chủ tài khoản</small><b>${esc(COFFEE.name)}</b><small>(${esc(COFFEE.note)})</small></div><div><small>Số tài khoản</small><b>${esc(COFFEE.account)}</b>${A('account', 'Sao chép số tài khoản', 'cb', i('copy'))}</div></div>${COFFEE.link ? '<button class="bt w" data-a="coffee">Mở trang ủng hộ</button>' : ''}`,
  mix: () => title('Âm lượng', 'menu') + (!sys ? wait : `<div class="box">${[{ id: '', name: 'Âm lượng chung', volume: sys.master }, ...sys.volumes].map(app).join('')}</div>`),
  buds: () => { const b = sys?.buds; const ring = (v, l) => v >= 0 ? `<div><span class="ring" style="--v:${v}"></span><span><b>${v}%</b><small>${l}</small></span></div>` : ''; return title('Tai nghe') + (b ? `<div style="text-align:center"><b>${esc(b.name)}</b><small>Đã kết nối</small>${buds}</div><div class="b3">${ring(b.left, 'Tai trái') + ring(b.right, 'Tai phải') + ring(b.case, 'Hộp sạc') + ring(b.single, 'Pin') || '<small>Tai nghe này không báo pin cho Windows</small>'}</div>` : '<small style="margin-bottom:14px">Chưa nối tai nghe Bluetooth nào.</small>') + '<button class="bt q w" data-a="bluetooth">Mở Bluetooth của Windows</button>'; },
  clips: () => title('Bộ nhớ tạm', 'menu') + (!E.settings.clipboard ? '<small style="margin-bottom:12px">Đang tắt. Bật lên thì chữ và ảnh bạn sao chép sẽ nằm ở đây.</small><button class="bt w" data-a="flip:clipboard">Bật</button>' : sys?.clips.length ? sys.clips.map((c, k) => `<div style="display:flex;gap:4px"><button class="clip" data-a="copy:${k}">${c.image ? `<img src="${esc(c.image)}" alt="" style="height:54px;max-width:120px;object-fit:cover;border-radius:6px">Ảnh` : `<span class="el">${esc(c.text)}</span>`}</button>${A('deleteClip:' + k, 'Xóa', 'cb', i('trash'))}</div>`).join('') + '<button class="lk2" data-a="clearClips">Xóa hết</button>' : '<small>Chưa có gì. Chữ và ảnh bạn sao chép sẽ nằm ở đây.</small>'),
  focus: () => title('Tập trung', 'menu') + (E.focus ? `<p style="margin-bottom:12px">Còn ${clock(E.focus.left)}. Tin nhắn được giữ lại tới khi xong.</p><div class="ac"><button class="bt q" data-a="focusPause">${E.focus.paused ? 'Tiếp tục' : 'Tạm dừng'}</button><button class="bt" data-a="focus:0">Kết thúc phiên</button></div>` : `<p style="margin-bottom:12px">Đếm ngược ngay trên taskbar, tin nhắn chờ tới khi xong.</p><div class="chips">${[15, 25, 45, 60].map(m => `<button data-a="focus:${m}">${m} phút</button>`).join('')}</div>`),
  clock: () => title('Báo thức, hẹn giờ') + E.settings.alarms.map((a, k) => `<div class="ro"><span class="g"><b style="font-size:20px">${esc(a.at)}</b><small>${esc(a.label || 'Hằng ngày')}</small></span>${A('deleteAlarm:' + k, 'Xóa báo thức', 'cb', i('trash'))}${sw('flipAlarm:' + k, a.on, 'Báo thức ' + a.at)}</div>`).join('') + `<form data-f="alarm" class="ro"><input class="fld" type="time" id="at" value="07:00" aria-label="Giờ báo thức" required><input class="fld" id="al" placeholder="Nhắc gì" aria-label="Lời nhắc" maxlength="40"><button class="bt">Thêm</button></form><div class="hr"></div><small style="margin-bottom:8px">${E.timer > 0 ? 'Hẹn giờ còn khoảng ' + Math.ceil(E.timer / 60) + ' phút' : 'Hẹn giờ'}</small><div class="chips">${[1, 5, 10, 30].map(m => `<button data-a="timer:${m}">${m} phút</button>`).join('')}${E.timer > 0 ? '<button data-a="timer:0">Hủy</button>' : ''}</div>`,
  sleep: () => title('Tắt nhạc sau') + sleepChips(),
};
const buds = `<svg viewBox="0 0 300 150" style="width:100%;max-height:140px" aria-hidden="true"><ellipse cx="150" cy="80" rx="130" ry="58" fill="#FFE3DB"/>${[[1, 0], [-1, 300]].map(([k, x]) => `<g transform="translate(${x} 0) scale(${k} 1)"><circle cx="72" cy="48" r="15" fill="#26343A"/><path d="M84 60L96 134Q104 142 112 132L118 62Z" fill="#DDE4E7"/><path d="M104 62L107 134Q112 134 112 130L118 62Z" fill="#BFCACF"/><circle cx="98" cy="48" r="29" fill="#F6F9FA"/><path d="M124 36A29 29 0 0 1 86 74A34 34 0 0 0 124 36Z" fill="#D2DBDF"/></g>`).join('')}</svg>`;

// ---------------------------------------------------------------- dialogs
const MD = {
  import: () => `<h2>Lấy playlist</h2><p>Dán link YouTube là nhot lưu cả danh sách và phát luôn. Ngoài ra lấy được playlist công khai từ Spotify, Apple Music, NhacCuaTui, Deezer, hoặc danh sách “Ca sĩ - Tên bài”, mỗi dòng một bài.</p><textarea class="fld" id="it" rows="4" aria-label="Link hoặc danh sách" placeholder="https://"></textarea><p id="iw" role="alert" style="color:#B23318;margin:8px 0 0"></p><div class="ac"><button class="bt q" data-a="md:">Hủy</button><button class="bt" data-a="import">Lấy về</button></div>`,
  importing: () => `<h2>Đang tìm từng bài</h2><p>${U.imp ? `${U.imp.done} trên ${U.imp.of} bài` : 'Đang đọc danh sách'}</p><div class="bar"><i style="width:${U.imp ? U.imp.done / U.imp.of * 100 : 0}%"></i></div><div class="ac"><button class="bt q" data-a="stopImport">Dừng</button></div>`,
  new: () => `<form data-f="new"><h2>Playlist mới</h2><input class="fld" id="nn" maxlength="80" aria-label="Tên playlist" placeholder="Tên playlist" required><div class="ac"><button type="button" class="bt q" data-a="md:">Hủy</button><button class="bt">Tạo</button></div></form>`,
  addTo: () => `<h2>Thêm vào playlist</h2>${L.playlists.map(p => `<button class="clip" data-a="addTo:${p.id}"><span style="width:34px">${cover(p.tracks[0]?.cover)}</span>${esc(p.name)}</button>`).join('')}<div class="ac"><button class="bt q" data-a="md:">Hủy</button><button class="bt" data-a="md:new">Playlist mới</button></div>`,
  delete: () => `<h2>Xóa playlist này?</h2><p>“${esc(L.playlists.find(p => p.id === U.arg)?.name)}” sẽ mất khỏi thư viện. Các bài đã thích vẫn còn.</p><div class="ac"><button class="bt q" data-a="md:">Giữ lại</button><button class="bt" data-a="deleteList">Xóa playlist</button></div>`,
  sleep: () => `<h2>Tắt nhạc sau</h2>${sleepChips()}<div class="ac"><button class="bt q" data-a="md:">Đóng</button></div>`,
};

function draw() {
  document.body.style.setProperty('--c1', E.c1 || '#3C4D54'); document.body.style.setProperty('--c2', E.c2 || '#1D2A2F');
  document.body.classList.toggle('play', !!E.on);
  mode === 'app' ? drawApp() : drawPop();
  reveal($('md'), !!U.md, { transform: 'none', opacity: 0 }); if (U.md) set($('md'), `<div class="pan" role="dialog" aria-modal="true">${MD[U.md]()}</div>`); travel();
  frame();
}

// ---------------------------------------------------------------- every frame: time, and the words being sung
let seeking = false;
function sung(l, t) { // how many letters of a line have been sung
  let n = 0;
  for (const [at, len, s, e] of l.w) { if (t >= e) { n = at + len; continue; } if (t > s) n = at + len * (t - s) / Math.max(.01, e - s); break; }
  return Math.min(n, l.x.length);
}
function frame() {
  const t = now(), w = E.dur ? t / E.dur * 100 : 0;
  document.querySelectorAll('[data-run]').forEach(e => e.style.transform = `translateX(${Math.min(0, w - 100)}%)`);
  if (!seeking) { document.querySelectorAll('[data-pos]').forEach(e => { const x = clock(t); if (e.textContent !== x) e.textContent = x; }); document.querySelectorAll('[data-seek]').forEach(e => { e.value = t; e.style.setProperty('--v', w); }); }
  if (mode !== 'app' || !lyrics || !(U.full || U.panel === 'lyrics')) return;
  const at = t + (E.settings.lyricOffset || 0); let k = -1; while (k + 1 < lyrics.length && lyrics[k + 1].s <= at) k++;
  for (const box of document.querySelectorAll('#fl,.pl2')) {
    const line = box.querySelector(`[data-l="${k}"]`);
    if (box._now !== line) {
      box.querySelectorAll('.now').forEach(e => { e.classList.remove('now'); e.firstElementChild?.classList.remove('ly'); });
      if (line) { line.classList.add('now'); line.firstElementChild.classList.add('ly'); if (box.id === 'fl') box.style.transform = `translateY(${-line.offsetTop}px)`; else $('sp').scrollTo({ top: line.offsetTop - 160, behavior: 'smooth' }); } else if (box.id === 'fl') box.style.transform = '';
      box._now = line;
    }
    if (line && lyrics[k].x) line.firstElementChild.style.setProperty('--p', sung(lyrics[k], at) / lyrics[k].x.length * 100);
  }
}
(function loop() { if (!document.hidden) frame(); requestAnimationFrame(loop); })();

let toastTimer;
const toast = s => { $('toast').textContent = s; $('toast').classList.add('s'); clearTimeout(toastTimer); toastTimer = setTimeout(() => $('toast').classList.remove('s'), 2600); };

// ---------------------------------------------------------------- searching, as you type
let typing, turn = 0;
const LINK = /^(https?:\/\/)?(www\.|m\.|music\.)?(youtu\.be\/|youtube\.com\/)\S*([?&](v|list)=[\w-]+|(\.be|shorts|live)\/[\w-]{11})/i;
/** A link to YouTube pasted where one searches: it is played, with the whole list it belongs to. */
let following;
function follow(box) {
  clearTimeout(typing); turn++; clearTimeout(following);
  following = setTimeout(async () => {
    const text = box.value.trim(); if (!LINK.test(text)) return;
    toast('Đang mở link YouTube'); const r = await host.ask('link', { text });
    if (!r?.ok) return toast(r?.why || 'Không mở được link này.');
    if (box.value.trim() === text) box.value = '';
    toast(r.count > 1 ? `Đang phát ${r.count} bài` : 'Đang phát'); if (mode === 'app') go('watch'); draw();
  }, 250); // it may still be being typed
}
function search(kind, q, after = 350) {
  clearTimeout(typing); const mineTurn = ++turn;
  if (!q || U.found[kind]?.q === q && U.found[kind].list) return draw();
  draw();
  typing = setTimeout(async () => { const r = await host.ask('search', { q, kind }); if (mineTurn !== turn) return; U.found[kind] = { q, list: r?.ok ? r.data : false }; draw(); }, after);
}

// ---------------------------------------------------------------- what the buttons do
const fresh = async () => { sys = await host.ask('system'); draw(); };
/** The switch shows what was asked at once; Windows needs a moment to do it. */
const radio = (k, a) => { const r = sys?.radio; if (r && r[k] != null) { r[k] = !r[k]; if (k === 'air' && r.air && r.bt != null) r.bt = false; draw(); } host.send(a); setTimeout(fresh, 1500); };
const refresh = () => setTimeout(fresh, 120);
const go = (v, arg = '', keep = true) => { if (keep && (v !== U.view || arg !== U.arg)) U.trail = v === 'home' ? [] : [...U.trail, [U.view, U.arg]].slice(-30); U.view = v; U.arg = arg; U.full = false; if (!wide()) { U.panel = ''; U.menu = false; } $('mn').scrollTop = 0; if (v === 'settings') fresh(); };
const T = id => tracks.get(id);
const ACT = {
  col: k => turnTo('col', () => { const on = !U.cols[k]; if (on && U.wide && U.wide < 324 + 2 * 314) U.cols = {}; /* no room for both */ U.cols[k] = on; U.last = on ? k : ''; }),
  alarm1: () => { const a = E.settings.alarms[0]; host.send('setAlarm', { at: a?.at || '07:00', on: !a?.on }); },
  al: (k, d) => { const a = E.settings.alarms[0], [h, m] = (a?.at || '07:00').split(':').map(Number), p = n => String(n).padStart(2, '0'); host.send('setAlarm', { at: k === 'h' ? p((h + +d + 24) % 24) + ':' + p(m) : p(h) + ':' + p((m + d * 5 + 60) % 60), on: !!a?.on }); },
  credit: () => host.send('credit'), sampleBuds: () => host.send('sampleBuds'), openData: () => host.send('openData'),
  v: v => { go(v); if (v === 'search') setTimeout(() => $('q').focus(), 30); }, open: id => go('page', id), list: id => go('list', id),
  retalk: () => { U.cm = null; }, moreTalk: () => { say(U.cm); }, about: () => { U.ds = U.ds === E.track.id ? '' : E.track.id; }, youtube: () => host.send('youtube', { id: E.track.id }),
  answers: k => { const x = U.cm.list[k]; x.open = !x.open; x.failed = false; if (x.open && !x.said) answers(x); }, moreAnswers: k => { answers(U.cm.list[k]); },
  song: id => host.send('play', { track: T(id) }), feed: k => { U.feed = k; $('mn').scrollTop = 0; }, rehome: () => { U.home = undefined; U.anew = true; },
  watch: id => { if (id && (id !== E.track?.id || E.external)) host.send('play', { track: T(id) }); else if (!E.on) host.send('toggle'); go('watch'); }, at: (k, id) => host.send('playAll', { tracks: current(), at: +k }),
  all: () => host.send('playAll', { tracks: current() }), mix: () => host.send('playAll', { tracks: current(), shuffle: true }),
  add: id => host.send('add', { track: T(id) }), like: id => { toast(liked(id) ? 'Đã bỏ thích' : 'Đã thích ' + T(id).title); host.send('like', { track: T(id) }); },
  again: () => { if (U.dust) return; U.dust = true; setTimeout(() => { U.dust = false; host.send('again'); }, 750); },
  panel: p => { U.panel = U.panel === p && !U.full ? '' : p; U.full = false; }, full: () => { U.full = !U.full; U.off = false; if (U.full) U.panel = ''; },
  off: () => { U.off = !U.off; }, lo: x => host.send('set', { k: 'lyricOffset', v: +x ? E.settings.lyricOffset + +x : 0 }),
  line: k => { const s = lyrics[k].s + .02 - E.settings.lyricOffset; E.pos = s; heard = performance.now(); late = 0; host.send('seek', { v: Math.max(0, s) }); },
  crossfade: () => { const v = E.settings.crossfade ? 0 : 8; toast(v ? 'Bài sau sẽ hòa vào 8 giây cuối' : 'Đã tắt tự hòa bài'); host.send('set', { k: 'crossfade', v }); },
  theme: () => host.send('set', { k: 'dark', v: !E.settings.dark }), flip: k => host.send('set', { k, v: !E.settings[k] }),
  set: (k, v) => host.send('set', { k, v: JSON.parse(v) }),
  kind: k => { U.kind = k; search(k, $('q').value.trim(), 0); }, research: () => { U.found = {}; search(U.kind, $('q').value.trim(), 0); }, retop: () => { U.topAt = 0; U.top = undefined; }, front: k => show(+k), slide: (id, d) => { const e = $('sh-' + id); e.scrollBy({ left: d * (e.clientWidth - 120), behavior: calm.matches ? 'auto' : 'smooth' }); },
  pv: v => { U.pv = v; }, home0: () => { host.send('set', { k: 'barShift', v: 0 }); host.send('set', { k: 'barLeft', v: false }); }, title0: () => host.send('set', { k: 'barLyrics', v: !E.settings.barLyrics }),
  word: (k, v) => host.send('set', { k, v }), tbar: k => { const v = !sys.taskbar[k]; sys.taskbar[k] = v; host.send('taskbar', { k, v }); setTimeout(fresh, 400); }, tcen: v => { sys.taskbar.center = v === 'true'; host.send('taskbar', { k: 'center', v: v === 'true' }); setTimeout(fresh, 400); },
  tidy: () => { host.send('tidy'); setTimeout(fresh, 400); }, update: () => { host.send('update'); setTimeout(fresh, 300); }, coffee: () => host.send('coffee', { v: COFFEE.link }), account: () => { navigator.clipboard.writeText(COFFEE.account).then(() => toast('Đã sao chép số tài khoản'), () => {}); },
  menu: () => { U.menu = !U.menu; }, outs: () => { U.outs = !U.outs; }, apps: () => { U.apps = !U.apps; }, back: () => { const [v, a] = U.trail.pop(); go(v, a, false); }, repage: () => { delete U.pages[U.arg]; },
  md: k => { U.md = k; setTimeout(() => ($('nn') || $('it'))?.focus(), 30); },
  async import() {
    const text = $('it').value; if (!text.trim()) { $('iw').textContent = 'Dán link hoặc danh sách trước nhé.'; return; }
    U.md = 'importing'; U.imp = null; draw();
    const r = await host.ask('import', { text });
    if (r.ok) { U.md = ''; go('list', r.id); toast(r.plays ? (r.count > 1 ? `Đang phát ${r.count} bài` : 'Đang phát') : `Đã lấy về ${r.count} bài`); } else if (U.md === 'importing') { U.md = 'import'; draw(); $('it').value = text; $('iw').textContent = r.why; return; }
    draw();
  },
  stopImport: () => { host.send('stopImport'); U.md = ''; },
  addTo: list => { host.send('addTo', { list, track: U.more }); U.md = ''; U.more = null; }, deleteList: () => { host.send('deleteList', { list: U.arg }); U.md = ''; go('home'); },
  save: async () => { const d = U.pages[U.arg].data; host.send('saveList', { name: d.title, tracks: d.tracks }); toast('Đã lưu ' + d.title); },
  playNext: () => host.send('addNext', { track: U.more }), toList: () => { U.md = L.playlists.length ? 'addTo' : 'new'; }, unlist: () => host.send('removeFrom', { list: U.arg, id: U.more.id }),
  // the little window
  tool: k => turnTo('tool', () => { U.tool = k; }),
  output: (...id) => { host.send('output', { id: id.join(':') }); refresh(); }, mic: () => { host.send('mic'); refresh(); },
  air: () => radio('air', 'flipAirplane'), bt: () => radio('bt', 'flipBluetooth'), startup: () => { host.send('startup'); refresh(); },
  copy: k => { host.send('copy', { v: +k }); toast('Đã sao chép lại'); }, deleteClip: k => { host.send('deleteClip', { v: +k }); refresh(); }, clearClips: () => { host.send('clearClips'); refresh(); },
  sleep: m => { host.send('sleep', { v: +m }); if (U.md) U.md = ''; }, focus: m => host.send('focus', { v: +m }), timer: m => host.send('timer', { v: +m }), settings: () => { host.send('openApp', { view: 'settings' }); },
  allowNotifications: () => { host.send('allowNotifications'); setTimeout(fresh, 1500); },
};
for (const a of ['flipAlarm', 'deleteAlarm', 'jump', 'up', 'remove']) ACT[a] = k => host.send(a, { v: +k });

document.addEventListener('click', e => {
  const b = e.target.closest('[data-a]');
  if (b) { const r = b.getBoundingClientRect(); pressed = [r.x, r.y, r.width, r.height]; }
  if (!b) { $('ctx').hidden = true; if (e.target.id === 'md' && U.md !== 'importing') { U.md = ''; draw(); } return; }
  const [a, ...r] = b.dataset.a.split(':');
  if (a === 'more') {
    U.more = T(r[0]); const c = $('ctx');
    c.innerHTML = [['playNext', 'next', 'Phát ngay sau bài này'], ['add:' + r[0], 'list', 'Thêm vào danh sách phát'], ['toList', 'plus', 'Thêm vào playlist'], ...(U.view === 'list' ? [['unlist', 'trash', 'Bỏ khỏi playlist này']] : [])].map(([x, ic, l]) => `<button data-a="${esc(x)}">${i(ic)}${l}</button>`).join('');
    c.hidden = false; c.style.left = Math.max(8, Math.min(e.clientX - 200, innerWidth - 244)) + 'px'; c.style.top = Math.max(8, Math.min(e.clientY, innerHeight - c.offsetHeight - 8)) + 'px'; return;
  }
  $('ctx').hidden = true;
  ACT[a] ? ACT[a](...r) : host.send(a); // whatever has no answer here is the engine's or the window's
  draw();
});
document.addEventListener('submit', async e => {
  e.preventDefault(); const f = e.target.dataset.f;
  if (f === 'new') { const name = $('nn').value.trim(); if (!name) return; U.md = ''; const id = await host.ask('newList', { name, ...(U.more ? { track: U.more } : {}) }); U.more = null; if (mode === 'app') go('list', id); }
  if (f === 'alarm') host.send('addAlarm', { at: $('at').value, label: $('al').value.trim() });
  if (f === 'city') host.send('set', { k: 'city', v: $('city').value });
  if (f === 'cal') { host.send('set', { k: 'calendarUrl', v: $('cal').value }); toast('Đã lưu lịch'); }
  draw();
});
document.addEventListener('input', e => {
  const t = e.target;
  if (t.type === 'range') t.style.setProperty('--v', t.value / t.max * 100);
  if ('seek' in t.dataset) { seeking = true; document.querySelectorAll('[data-pos]').forEach(x => x.textContent = clock(t.value)); }
  else if ('vol' in t.dataset) { const n = Math.round(t.value); const box = t.closest('.li,.fat'); box.querySelector('.n').textContent = n + '%'; box.style.setProperty('--v', n); host.send('setVolume', { id: t.dataset.vol, v: n }); const v = sys.volumes.find(x => x.id === t.dataset.vol); if (v) v.volume = n; else sys.master = n; }
  else if (t.id === 'bw') { t.style.setProperty('--v', (t.value - 200) / 4.4); host.send('set', { k: 'barWidth', v: +t.value }); }
  else if (t.id === 'bs') host.send('set', { k: 'barShift', v: +t.value });
  else if (t.id === 'bri') { const box = t.closest('.fat'); box.style.setProperty('--v', t.value); box.querySelector('.n').textContent = Math.round(t.value) + '%'; sys.brightness = +t.value; host.send('brightness', { v: Math.round(t.value) }); }
  else if (t.id === 'vol' || t.id === 'vol2') host.send('set', { k: 'volume', v: +t.value });
  else if (t.id === 'q') LINK.test(t.value.trim()) ? follow(t) : search(U.kind, t.value.trim());
});
document.addEventListener('change', e => { if ('seek' in e.target.dataset) { seeking = false; E.pos = +e.target.value; heard = performance.now(); late = 0; host.send('seek', { v: E.pos }); } });
document.addEventListener('keydown', e => {
  const field = /INPUT|TEXTAREA/.test(e.target.tagName) && e.target.type !== 'range';
  if (e.key === 'Escape') {
    if (U.md) { if (U.md !== 'importing') U.md = ''; } else if (!$('ctx').hidden) $('ctx').hidden = true; else if (mode === 'pop') { if (U.tool && U.tool !== 'menu') ACT.tool(/focus|tools|setup|mix|buds|clips|place/.test(U.tool) ? 'menu' : 'tools'); else host.send('hide'); } else if (U.full) U.full = false; else if (U.panel) U.panel = '';
    draw();
  }
  else if (!field && e.key === ' ' && !e.target.closest('button')) { e.preventDefault(); host.send('toggle'); }
  else if (e.ctrlKey && e.key.toLowerCase() === 'f' && mode === 'app') { e.preventDefault(); ACT.v('search'); draw(); }
});
document.addEventListener('contextmenu', e => { if (!/INPUT|TEXTAREA/.test(e.target.tagName)) e.preventDefault(); });

// The video itself is YouTube's page, in a window of its own that lies over this place. It would cover whatever opens above it, so then it goes.
let staged = '';
function stage() {
  if (mode !== 'app') return;
  const v = U.view === 'watch' && !U.full && !U.md && !document.hidden && E?.track && !E.external && $('vd'), r = v && v.getBoundingClientRect();
  const over = r && [['ctx', $('ctx')], ['sp', $('sp')], ['sd', $('sd')]].some(([, e]) => { if (e.hidden) return false; const o = e.getBoundingClientRect(); return o.width && o.left < r.right - 2 && o.right > r.left + 2 && o.top < r.bottom - 2 && o.bottom > r.top + 2; });
  const k = devicePixelRatio, at = r && !over && r.width > 40 ? { x: Math.round(r.left * k), y: Math.round(r.top * k), w: Math.round(r.width * k), h: Math.round(r.height * k) } : { w: 0 }, said = JSON.stringify(at);
  if (said !== staged) { staged = said; host.send('stage', at); }
}
if (mode === 'app') { addEventListener('resize', stage); setInterval(stage, 120); }
// ---------------------------------------------------------------- what arrives
let first = false;
host.start(m => {
  if (m.t === 'state') { if (E && U.home !== null && (m.account !== E.account || m.signedIn !== E.signedIn && m.signedIn !== null)) U.home = undefined; const was = now(), same = E.track?.id === m.track?.id; E = m; heard = performance.now(); late = 0; if (same && Math.abs(was - now()) < 1.2) late = was - now(); }
  else if (m.t === 'library') L = m;
  else if (m.t === 'lyrics') lyrics = m.lines || null;
  else if (m.t === 'import') U.imp = m;
  else if (m.t === 'toast') return toast(m.text);
  else if (m.t === 'show') { // the window was opened at some place
    if (mode === 'pop') { after = null; document.body.classList.toggle('hold', !!m.grow); clearTimeout(entering); if (m.grow) entering = setTimeout(entered, 2500); else move($('pop'), [{ opacity: 0, transform: 'translateY(14px)' }, { opacity: 1, transform: 'none' }], 480, '--smooth'); seen = {}; U.tool = m.tool || ''; U.cols = {}; U.wide = m.wide || 0; drawPop.h = 0; if (U.tool) fresh(); }
    else if (m.view) go(m.view);
  }
  else if (m.t === 'enter') { if (mode === 'pop') { drawPop.h = 0; draw(); entered(); } painted(); return; }
  draw();
  if (m.t === 'state' && !first) { first = true; painted(); }
});
$('qi').innerHTML = i('search');
$(mode).hidden = false; document.body.classList.add(mode); if (/[?&]glass=1/.test(location.search)) document.body.classList.add('glass');
if (mode === 'app' && window.chrome?.webview) for (const d of ['n', 's', 'e', 'w', 'ne', 'nw', 'se', 'sw']) { const x = document.createElement('div'); x.className = 'edge to-' + d; x.onmousedown = e => { if (e.button === 0) host.send('resize', { edge: d }); }; $('app').append(x); }
setInterval(() => { if (!document.hidden && mode === 'pop' && (U.tool) && !document.querySelector('input:active')) fresh(); }, 2000);

// The little bar in the picture is dragged, and the real one follows.
addEventListener('pointerdown', e => {
  const el = e.target.closest?.('#pvb'); if (!el) return;
  const s = E.settings, x = e.clientX, from = s.barShift; let last = 0, v = from; e.preventDefault();
  const go = m => { v = Math.min(1600, Math.max(0, from + (m.clientX - x) * (s.barLeft ? 1 : -1) * 1920 / 606)); s.barShift = v; $('pvb').style[s.barLeft ? 'left' : 'right'] = (s.barLeft ? 12 : 82) + v / 1920 * 606 + 'px'; if (performance.now() - last > 60) { last = performance.now(); host.send('set', { k: 'barShift', v }); } };
  const end = () => { removeEventListener('pointermove', go); host.send('set', { k: 'barShift', v }); };
  addEventListener('pointermove', go); addEventListener('pointerup', end, { once: true });
});
// While the panel is open its numbers go on, unless something in it is being dragged or typed.
if (mode === 'pop') setInterval(() => { if (U.tool === 'menu' && (U.cols.tools || !sys) && !document.hidden && !document.querySelector('input:active, #tool input:focus:not([type=range])')) fresh(); }, 3000);

// The bar that shows how far something is scrolled lies over the page, is there only while it scrolls, and goes a second later.
{
  const bar = document.createElement('div'); bar.id = 'bar'; bar.setAttribute('aria-hidden', 'true'); document.body.append(bar);
  let el = null, gone = 0, grip = null;
  const rest = () => { clearTimeout(gone); gone = setTimeout(() => { if (!grip) bar.classList.remove('on'); }, 1000); };
  const lay = () => {
    const root = el === document.scrollingElement || el === document.body, r = root ? { top: 0, right: innerWidth, height: innerHeight } : el.getBoundingClientRect();
    const long = Math.max(32, r.height * r.height / el.scrollHeight), way = r.height - 12 - long, most = el.scrollHeight - r.height;
    bar.style.cssText = `height:${long}px;left:${r.right - 9}px;top:${r.top + 6 + (most > 0 ? Math.min(1, el.scrollTop / most) : 0) * way}px`;
    return most / way;
  };
  addEventListener('scroll', e => {
    const t = e.target === document ? document.scrollingElement : e.target;
    if (t.scrollHeight <= t.clientHeight + 1 || t.scrollTop === (t._top ?? 0)) return; // sideways, or nothing to scroll
    t._top = t.scrollTop; el = t; lay(); bar.classList.add('on'); rest();
  }, true);
  bar.onpointerenter = () => clearTimeout(gone); bar.onpointerleave = () => grip || rest();
  bar.onpointerdown = e => { bar.setPointerCapture(e.pointerId); grip = { y: e.clientY, from: el.scrollTop, by: lay() }; e.preventDefault(); };
  bar.onpointermove = e => { if (grip) el.scrollTop = grip.from + (e.clientY - grip.y) * grip.by; };
  bar.onpointerup = bar.onpointercancel = () => { grip = null; rest(); };
}
