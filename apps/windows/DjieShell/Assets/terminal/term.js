// Terminal Djie Shell (Windows): xterm.js + jembatan WebView2 ke ConPTY di C#.
// Autocomplete diporting dari Autocomplete.swift (versi macOS).
(() => {
  const host = window.chrome.webview;
  const post = (o) => host.postMessage(o);
  const el = document.getElementById('term');
  const acEl = document.getElementById('ac');

  const term = new Terminal({
    // Ikon prompt (Oh My Posh, Starship, …) diambil dari Symbols Nerd Font bawaan app
    fontFamily: '"Cascadia Mono", "Cascadia Code", Consolas, "Symbols Nerd Font Mono", monospace',
    fontSize: 13.5, lineHeight: 1.12, cursorBlink: true, scrollback: 10000,
    allowProposedApi: true, macOptionIsMeta: false, rightClickSelectsWord: false,
    // Tautan OSC 8: bawaan xterm memakai window.open() kosong → WebView2 hanya melihat "about:blank".
    // Diarahkan ke C# yang membukanya di browser default.
    linkHandler: {
      activate: (e, uri) => activateLink(e, uri),
      hover: (_e, uri) => { hovered = uri; },
      leave: () => { hovered = null; },
      allowNonHttpProtocols: false,
    },
  });
  // Tautan yang sedang ditunjuk mouse (untuk menu klik kanan "Buka / Salin link")
  let hovered = null;
  const openLink = (url) => post({ t: 'open', url });
  // Klik biasa membuka tautan, kecuali saat sedang memblok teks (agar link tetap bisa disalin)
  function activateLink(e, uri) {
    if (e.button !== 0) return;
    if (e.ctrlKey || !term.hasSelection()) openLink(uri);
  }
  const fit = new FitAddon.FitAddon();
  term.loadAddon(fit);
  term.open(el);

  // ---- URL biasa di output (bukan OSC 8): dideteksi, digarisbawahi saat disorot, bisa diklik ----
  const urlRe = /\b(?:https?|ftp):\/\/[^\s<>"'`\u0000-\u001f]+|\bwww\.[^\s<>"'`\u0000-\u001f]+/gi;
  const trimUrl = (s) => {
    // Tanda baca penutup kalimat bukan bagian URL; kurung tutup hanya bila tidak berpasangan
    for (;;) {
      const last = s.slice(-1);
      if (/[.,;:!?]/.test(last)) { s = s.slice(0, -1); continue; }
      const pairs = { ')': '(', ']': '[', '}': '{' };
      if (pairs[last] && s.split(pairs[last]).length <= s.split(last).length - 1) { s = s.slice(0, -1); continue; }
      return s;
    }
  };
  term.registerLinkProvider({
    provideLinks(y, callback) {
      const b = term.buffer.active;
      // Baris logis utuh: URL panjang sering terlipat ke beberapa baris layar
      let start = y - 1;
      while (start > 0 && b.getLine(start)?.isWrapped) start--;
      let end = y - 1;
      while (b.getLine(end + 1)?.isWrapped) end++;
      let text = '';
      const pos = []; // indeks karakter → sel {x, y} (1-based), aman untuk karakter lebar
      for (let row = start; row <= end; row++) {
        const line = b.getLine(row);
        if (!line) break;
        for (let x = 0; x < term.cols; x++) {
          const cell = line.getCell(x);
          if (!cell || cell.getWidth() === 0) continue;
          const ch = cell.getChars() || ' ';
          for (let k = 0; k < ch.length; k++) pos.push({ x: x + 1, y: row + 1, w: cell.getWidth() });
          text += ch;
        }
      }
      const links = [];
      for (const m of text.matchAll(urlRe)) {
        const raw = trimUrl(m[0]);
        if (raw.length < 8) continue;
        const a = pos[m.index], z = pos[m.index + raw.length - 1];
        if (!a || !z || z.y < y || a.y > y) continue;
        const url = /^www\./i.test(raw) ? 'http://' + raw : raw;
        links.push({
          text: raw,
          range: { start: { x: a.x, y: a.y }, end: { x: z.x + z.w - 1, y: z.y } },
          decorations: { underline: true, pointerCursor: true },
          activate: (e) => activateLink(e, url),
          hover: () => { hovered = url; },
          leave: () => { hovered = null; },
        });
      }
      callback(links);
    },
  });
  // Font ikon dimuat async: gambar ulang setelah siap agar ikon di layar pertama tidak tetap kotak
  document.fonts.load('13.5px "Symbols Nerd Font Mono"', '\ue5ff').then(() => term.refresh(0, term.rows - 1)).catch(() => {});

  let lastSize = '';
  const refit = () => {
    try { fit.fit(); } catch (_) {}
    const s = term.cols + 'x' + term.rows;
    if (s !== lastSize) { lastSize = s; post({ t: 'resize', cols: term.cols, rows: term.rows }); }
  };
  // Ukuran berubah terus saat pemisah panel diseret / jendela diubah: fit & kirim cols×rows ke PTY setelah tenang 100 ms
  let refitTimer = 0;
  new ResizeObserver(() => { clearTimeout(refitTimer); refitTimer = setTimeout(refit, 100); }).observe(el);

  // ---- Autocomplete ----
  const ac = {
    enabled: true, hostId: '', history: [], snippets: [], common: [],
    buffer: '', tracking: true, dismissed: false, items: [], index: 0, timer: 0,
  };

  const isAlt = () => term.buffer.active.type === 'alternate';

  // ---- Password sudo: tawarkan password tersimpan host saat prompt sudo muncul ----
  // Password tidak pernah masuk ke halaman ini: C# yang menulisnya langsung ke shell (tanpa broadcast).
  const sudo = { user: null, labels: {}, offer: null, dismissed: false, lastCommand: '', timer: 0 };
  const sudoNamed = /^\[sudo\] (?:password|kata sandi|sandi) (?:for|untuk) (\S+?)\s*:\s*$/i;
  const sudoPlain = /^(?:\[sudo\] )?(?:password|kata sandi)\s*:\s*$/i;
  const isReply = (t) => /^(\x1b\[\??[\d;]*[Rcn]|\x1b\[[IO]|\x1b\][^\x07]*\x07)+$/.test(t);

  function promptUser(line) {
    const text = line.trim();
    const m = sudoNamed.exec(text);
    if (m) return m[1];
    const cmd = sudo.lastCommand.trim();
    if (sudoPlain.test(text) && (cmd === 'sudo' || cmd.startsWith('sudo '))) return sudo.user;
    return null;
  }

  function checkPrompt() {
    const b = term.buffer.active;
    const line = isAlt() ? null : b.getLine(b.baseY + b.cursorY);
    const user = line ? promptUser(line.translateToString(false, 0, b.cursorX)) : null;
    if (!user) { sudo.dismissed = false; setSudo(null); return; }
    if (!ac.enabled || sudo.dismissed || !sudo.user || user !== sudo.user) { setSudo(null); return; }
    ac.items = [];
    setSudo(user);
  }

  function setSudo(user) {
    if (sudo.offer === user) return;
    sudo.offer = user;
    render();
  }

  function fillSudo() {
    if (!sudo.offer) return;
    post({ t: 'sudoFill', user: sudo.offer });
    sudo.dismissed = true;
    setSudo(null);
    term.focus();
  }

  // Ketikan benar-benar tampil di layar? Prompt password tidak meng-echo → tidak ada saran & tidak disimpan.
  function isEchoed(typed) {
    if (!typed) return false;
    const b = term.buffer.active;
    const line = b.getLine(b.baseY + b.cursorY);
    if (!line) return false;
    const before = line.translateToString(false, 0, b.cursorX);
    const n = Math.max(1, Math.min(typed.length, b.cursorX));
    return before.endsWith(typed.slice(-n));
  }

  function consume(data) {
    let text = data;
    // Balasan otomatis terminal (laporan posisi kursor, atribut perangkat, fokus) bukan ketikan
    if (isReply(text)) return;
    // Mengetik sendiri di prompt password → tawaran ditutup
    if (sudo.offer) { sudo.dismissed = true; setSudo(null); }
    if (text.includes('\x1b[200~') || text.includes('\x1b[201~')) {
      text = text.replaceAll('\x1b[200~', '').replaceAll('\x1b[201~', '');
    } else if (text.startsWith('\x1b')) {
      // Panah, Home/End, dsb.: isi baris tidak bisa dipastikan lagi sampai Enter
      ac.tracking = false; hide(); return;
    }
    for (const ch of text) {
      const c = ch.codePointAt(0);
      if (c === 0x0d || c === 0x0a) commit();
      else if (c === 0x7f || c === 0x08) ac.buffer = Array.from(ac.buffer).slice(0, -1).join('');
      else if (c === 0x03 || c === 0x15 || c === 0x04) reset();
      else if (c === 0x17) { ac.buffer = ac.buffer.replace(/\s+$/, '').replace(/\S+$/, ''); }
      else if (c === 0x09) ac.tracking = false;
      else if (c < 0x20) ac.tracking = false;
      else ac.buffer += ch;
    }
    ac.dismissed = false;
    clearTimeout(ac.timer);
    ac.timer = setTimeout(refresh, 70);
  }

  function reset() { ac.buffer = ''; ac.tracking = true; ac.dismissed = false; hide(); }

  function commit() {
    if (ac.tracking && isEchoed(ac.buffer) && !isAlt()) {
      const cmd = ac.buffer.trim();
      if (cmd.length >= 2 && !ac.buffer.startsWith(' ')) {
        ac.history = [cmd, ...ac.history.filter((h) => h !== cmd)].slice(0, 500);
        post({ t: 'hist', cmd: ac.buffer });
      }
    }
    sudo.lastCommand = ac.tracking ? ac.buffer : '';
    sudo.dismissed = false;
    reset();
  }

  function suggestions(typed) {
    const pool = [
      ...ac.history.map((t) => ({ text: t, kind: 'history' })),
      ...ac.snippets.map((s) => ({ text: s.command, kind: 'snippet', label: s.label })),
      ...ac.common.map((t) => ({ text: t, kind: 'command' })),
    ];
    const seen = new Set(), out = [];
    const take = (s) => { if (out.length < 6 && s.text !== typed && !seen.has(s.text)) { seen.add(s.text); out.push(s); } };
    const low = typed.toLowerCase();
    pool.filter((s) => s.text.startsWith(typed)).forEach(take);
    pool.filter((s) => s.text.toLowerCase().startsWith(low)).forEach(take);
    if (typed.length >= 3) {
      pool.filter((s) => s.text.toLowerCase().includes(low)).forEach(take);
      pool.filter((s) => s.kind === 'snippet' && (s.label || '').toLowerCase().includes(low)).forEach(take);
    }
    return out;
  }

  function refresh() {
    if (!ac.enabled || !ac.tracking || ac.dismissed || !ac.buffer.trim() || isAlt() || !isEchoed(ac.buffer)) { hide(); return; }
    const next = suggestions(ac.buffer);
    if (next.map((s) => s.kind + s.text).join('\n') !== ac.items.map((s) => s.kind + s.text).join('\n')) ac.index = 0;
    ac.items = next;
    render();
  }

  function hide() {
    clearTimeout(ac.timer);
    if (ac.items.length) { ac.items = []; render(); }
  }

  const esc = (s) => s.replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));
  const kindIcon = { history: '', snippet: '', command: '' };
  const kindColor = { history: '#5B9CF5', snippet: '#9D7CF2', command: '#3FD0B4' };

  function render() {
    if (sudo.offer) { renderSudo(); place(); return; }
    if (!ac.items.length) { acEl.style.display = 'none'; return; }
    const typed = ac.buffer;
    acEl.innerHTML = ac.items.map((s, i) => {
      const match = s.text.startsWith(typed) ? `<b>${esc(typed)}</b>${esc(s.text.slice(typed.length))}` : esc(s.text);
      const label = s.kind === 'snippet' ? (s.label || 'Snippet') : s.kind === 'history' ? 'Riwayat' : '';
      return `<div class="row${i === ac.index ? ' sel' : ''}" data-i="${i}">
        <span class="ico" style="color:${kindColor[s.kind]};background:${kindColor[s.kind]}26">${kindIcon[s.kind]}</span>
        <span class="txt">${match}</span><span class="lbl">${esc(label)}</span></div>`;
    }).join('') + `<div class="foot"><span><kbd>Tab</kbd>terima</span><span><kbd>↑↓</kbd>pilih</span><span><kbd>Esc</kbd>tutup</span></div>`;
    acEl.style.display = 'block';
    place();
  }

  function renderSudo() {
    const l = sudo.labels;
    acEl.innerHTML = `<div class="row sel sudo" data-sudo="1">
        <span class="ico" style="color:#5B9CF5;background:#5B9CF526">\uE192</span>
        <span class="txt"><b>${esc(l.fill || 'Isi password tersimpan')}</b><br><span class="lbl">${esc(sudo.offer + '@' + (l.host || ''))}</span></span></div>`
      + `<div class="foot"><span><kbd>Tab</kbd>${esc(l.accept || 'isi password')}</span><span><kbd>Esc</kbd>${esc(l.close || 'tutup')}</span></div>`;
    acEl.style.display = 'block';
  }

  function place() {
    // Posisi di bawah kursor; naik ke atas jika mepet bawah
    const screen = el.querySelector('.xterm-screen');
    const cw = screen.clientWidth / term.cols, ch = screen.clientHeight / term.rows;
    const b = term.buffer.active;
    const pane = document.body.getBoundingClientRect();
    const h = acEl.offsetHeight, w = 440;
    const x = Math.min(Math.max(10, 10 + b.cursorX * cw - 14), Math.max(10, pane.width - w - 12));
    const below = 6 + (b.cursorY + 1) * ch + 4;
    const y = below + h > pane.height - 8 ? Math.max(4, 6 + b.cursorY * ch - h - 4) : below;
    acEl.style.left = x + 'px';
    acEl.style.top = y + 'px';
  }

  acEl.addEventListener('mousedown', (e) => {
    if (e.target.closest('[data-sudo]')) { e.preventDefault(); fillSudo(); return; }
    const row = e.target.closest('.row');
    if (row) { e.preventDefault(); accept(+row.dataset.i); }
  });
  acEl.addEventListener('mousemove', (e) => {
    if (sudo.offer) return;
    const row = e.target.closest('.row');
    if (row && +row.dataset.i !== ac.index) { ac.index = +row.dataset.i; render(); }
  });

  function accept(i) {
    const s = ac.items[i];
    if (!s) return;
    const typed = ac.buffer;
    hide();
    // Ctrl-U kosongkan baris, lalu ketik saran lengkap (jika bukan lanjutan ketikan)
    term.input(s.text.startsWith(typed) ? s.text.slice(typed.length) : '\x15' + s.text, true);
    term.focus();
  }

  // ---- Keyboard ----
  term.attachCustomKeyEventHandler((e) => {
    if (e.type !== 'keydown') return true;
    const mod = e.ctrlKey || e.altKey || e.metaKey;
    if (sudo.offer && !mod && !e.shiftKey) {
      if (e.key === 'Tab') { e.preventDefault(); fillSudo(); return false; }
      if (e.key === 'Escape') { e.preventDefault(); sudo.dismissed = true; setSudo(null); return false; }
    }
    if (ac.items.length && !mod && !e.shiftKey) {
      if (e.key === 'Tab' || e.key === 'ArrowRight') { e.preventDefault(); accept(ac.index); return false; }
      if (e.key === 'ArrowDown') { e.preventDefault(); ac.index = (ac.index + 1) % ac.items.length; render(); return false; }
      if (e.key === 'ArrowUp') { e.preventDefault(); ac.index = (ac.index - 1 + ac.items.length) % ac.items.length; render(); return false; }
      if (e.key === 'Escape') { e.preventDefault(); ac.dismissed = true; hide(); return false; }
    }
    // Salin / tempel ala Windows Terminal
    if (e.ctrlKey && !e.altKey && (e.key === 'c' || e.key === 'C') && (e.shiftKey || term.hasSelection())) {
      if (term.hasSelection()) { post({ t: 'copy', s: term.getSelection() }); term.clearSelection(); }
      e.preventDefault(); return false;
    }
    if (e.ctrlKey && !e.altKey && (e.key === 'v' || e.key === 'V')) { e.preventDefault(); post({ t: 'paste' }); return false; }
    if (e.ctrlKey && e.key === 'Insert') { if (term.hasSelection()) post({ t: 'copy', s: term.getSelection() }); return false; }
    if (e.shiftKey && e.key === 'Insert') { post({ t: 'paste' }); return false; }
    // Pintasan app (diteruskan ke C#)
    if (e.ctrlKey && e.key === 'Tab') { e.preventDefault(); post({ t: 'key', k: e.shiftKey ? 'prevTab' : 'nextTab' }); return false; }
    if (e.ctrlKey && e.shiftKey && /^Digit[0-9]$/.test(e.code)) { e.preventDefault(); post({ t: 'key', k: 'tab' + e.code.slice(5) }); return false; }
    if (e.ctrlKey && e.shiftKey && (e.key === 'W' || e.key === 'w')) { e.preventDefault(); post({ t: 'key', k: 'close' }); return false; }
    if (e.ctrlKey && e.shiftKey && (e.key === 'L' || e.key === 'l')) { e.preventDefault(); post({ t: 'key', k: 'lock' }); return false; }
    if (e.ctrlKey && e.shiftKey && (e.key === 'D' || e.key === 'd')) { e.preventDefault(); post({ t: 'key', k: 'split' }); return false; }
    if (e.ctrlKey && e.shiftKey && (e.key === 'B' || e.key === 'b')) { e.preventDefault(); post({ t: 'key', k: 'broadcast' }); return false; }
    // Workspace: bagi ke bawah, maksimalkan panel, pindah fokus antar panel (Alt+panah)
    if (e.ctrlKey && e.shiftKey && (e.key === 'E' || e.key === 'e')) { e.preventDefault(); post({ t: 'key', k: 'splitDown' }); return false; }
    if (e.ctrlKey && e.shiftKey && e.key === 'Enter') { e.preventDefault(); post({ t: 'key', k: 'maximize' }); return false; }
    if (e.altKey && !e.ctrlKey && !e.shiftKey && !e.metaKey && /^Arrow(Left|Right|Up|Down)$/.test(e.key)) { e.preventDefault(); post({ t: 'key', k: 'pane' + e.key.slice(5) }); return false; }
    if (e.ctrlKey && (e.key === '=' || e.key === '+')) { e.preventDefault(); zoom(1); return false; }
    if (e.ctrlKey && e.key === '-') { e.preventDefault(); zoom(-1); return false; }
    if (e.ctrlKey && e.key === '0') { e.preventDefault(); zoom(0); return false; }
    return true;
  });

  let baseFont = 13.5;
  function zoom(d) {
    term.options.fontSize = d === 0 ? baseFont : Math.min(28, Math.max(9, term.options.fontSize + d));
    refit();
  }

  // Broadcast aktif di panel ini: Enter (atau tempelan berisi baris baru) ditahan dulu — aplikasi memeriksa baris
  // yang tampil di layar (termasuk perintah dari riwayat) dan meminta konfirmasi untuk perintah berisiko
  let guard = false;
  const lineAtCursor = () => {
    const b = term.buffer.active;
    let y = b.baseY + b.cursorY, s = '', line = b.getLine(y);
    while (line) { s = line.translateToString(true) + s; if (!line.isWrapped) break; line = b.getLine(--y); }
    return s;
  };
  term.onData((d) => {
    if (guard && /[\r\n]/.test(d) && !isReply(d)) { post({ t: 'enter', d, line: lineAtCursor() }); return; }
    post({ t: 'in', d }); consume(d);
  });
  term.onTitleChange((s) => post({ t: 'title', s }));
  term.onScroll(() => { if (ac.items.length) render(); });

  // Mouse ala PuTTY (issue #2, bisa dimatikan): blok teks = langsung tersalin;
  // klik kanan = salin bila ada blokan, tempel bila tidak. Shift + klik kanan selalu membuka menu.
  const mouse = { putty: true };
  el.addEventListener('mouseup', (e) => {
    if (!mouse.putty || e.button !== 0) return;
    setTimeout(() => { if (term.hasSelection()) post({ t: 'copy', s: term.getSelection() }); }, 0);
  });
  el.addEventListener('contextmenu', (e) => {
    e.preventDefault();
    // Klik kanan tepat di tautan → selalu menu (Buka / Salin link), juga di mode PuTTY
    if (!mouse.putty || e.shiftKey || (hovered && !term.hasSelection())) {
      post({ t: 'menu', x: e.clientX, y: e.clientY, sel: term.hasSelection(), link: hovered });
      return;
    }
    if (term.hasSelection()) { post({ t: 'copy', s: term.getSelection() }); term.clearSelection(); }
    else post({ t: 'paste' });
    term.focus();
  });

  function applyTheme(m) {
    term.options.theme = m.theme;
    const r = document.documentElement.style;
    r.setProperty('--bg', m.theme.background);
    r.setProperty('--fg', m.theme.foreground);
    r.setProperty('--accent', m.theme.cursor);
    r.setProperty('--panel', m.light ? 'rgba(255,255,255,.96)' : 'rgba(22,26,34,.96)');
    r.setProperty('--stroke', m.light ? 'rgba(0,0,0,.09)' : 'rgba(255,255,255,.09)');
    r.setProperty('--sel', m.light ? 'rgba(0,0,0,.07)' : 'rgba(255,255,255,.08)');
  }

  host.addEventListener('message', (e) => {
    const m = e.data;
    switch (m.t) {
      case 'out':
        term.write(m.d);
        if (ac.items.length) setTimeout(render, 0);
        clearTimeout(sudo.timer);
        sudo.timer = setTimeout(checkPrompt, 60);
        break;
      case 'theme': applyTheme(m); break;
      case 'cfg':
        ac.enabled = m.enabled; ac.hostId = m.hostId; ac.history = m.history || []; ac.snippets = m.snippets || [];
        if (m.common) ac.common = m.common;
        sudo.user = m.sudoUser || null;
        sudo.labels = m.sudoLabels || {};
        if (!ac.enabled) hide();
        mouse.putty = m.puttyMouse !== false;
        if (m.fontSize && m.fontSize !== baseFont) { baseFont = m.fontSize; term.options.fontSize = baseFont; refit(); }
        break;
      case 'input': term.input(m.d, true); break;
      case 'paste': if (m.d) term.paste(m.d); term.focus(); break;
      case 'selectAll': term.selectAll(); break;
      case 'copySel': if (term.hasSelection()) post({ t: 'copy', s: term.getSelection() }); break;
      case 'reset': term.reset(); reset(); sudo.lastCommand = ''; setSudo(null); break;
      case 'focus': term.focus(); refit(); break;
      case 'fit': refit(); break;
      case 'guard': guard = !!m.on; break;
      case 'consume': consume(m.d); break;
      case 'acceptAc': if (ac.items.length) accept(ac.index); break;
    }
  });

  requestAnimationFrame(() => {
    refit();
    post({ t: 'ready', cols: term.cols, rows: term.rows });
    term.focus();
  });
})();
