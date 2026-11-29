/* Hymns score viewer. The Windows app owns all data; this page only draws, plays and takes pen marks.
   Messages from the app:  load, set, play, pause, stop, seek, export, ink, recording
   Messages to the app:    ready, rendered, size, playstate, ink, key, result, error */
(() => {
  "use strict";
  const $ = (s) => document.querySelector(s);
  const params = new URLSearchParams(location.search);
  const MODE = params.get("mode") || "main";           // main | present
  const wv = window.chrome && window.chrome.webview;
  const post = (m) => { if (wv) wv.postMessage(m); else console.log("→ app", m); };

  const stage = $("#stage"), page = $("#page"), music = $("#music"), words = $("#words"), pdf = $("#pdf"), inkSvg = $("#ink");
  if (MODE === "present") document.body.classList.add("present");

  const st = {
    song: null,            // { title, number, credits:[{label,text}], scriptures:[], verses:[{n,chorus,lines}], xml, pdfUrl }
    play: null,            // { events:[{t,d,m,p,ms,mo}], measures:[{i,s,l}], intro:[{a,b}], bpm, pulse:[n,len], layout }
    view: "music",         // music | words | pdf
    size: 1, fit: true, paper: "light", large: false,
    verseSel: [],          // verse indexes shown in the words view
    layoutKey: "",
    loadedXml: null,
  };
  let osmd = null;

  function el(tag, attrs = {}, ...kids) {
    const e = document.createElement(tag);
    for (const [k, v] of Object.entries(attrs)) e.setAttribute(k, v);
    for (const k of kids) if (k != null) e.append(k);
    return e;
  }

  // ---------------------------------------------------------------- messages
  if (wv) wv.addEventListener("message", (e) => handle(e.data).catch((err) => { console.error(err); post({ type: "error", message: String(err && err.message || err) }); }));

  async function handle(m) {
    switch (m.type) {
      case "load": return load(m);
      case "set": return set(m);
      case "play": return Player.play(m);
      case "pause": return Player.pause();
      case "stop": return Player.stop();
      case "mix": return Player.mix(m);
      case "recording": return Recording.cmd(m);
      case "ink": return Ink.cmd(m);
      case "export": {
        const base64 = await exportPng(m.scale || 2);
        post({ type: "result", id: m.id, base64 });
        return;
      }
      case "scrollTop": stage.scrollTo({ top: 0, behavior: "instant" }); return;
    }
  }

  async function load(m) {
    Player.stop(); Recording.stop();
    st.song = m.song; st.play = m.play || null;
    st.view = m.view || "music"; st.size = m.size || 1; st.fit = m.fit !== false;
    st.paper = m.paper || st.paper; st.large = !!m.large;
    st.verseSel = m.verseSel || [];
    st.layoutKey = m.layoutKey || "";
    applyPaper();
    fillPage();
    Ink.load(m.ink || null);
    await render(true);
    stage.scrollTo({ top: 0, behavior: "instant" });
  }

  async function set(m) {
    let rerender = false, reload = false;
    if (m.paper && m.paper !== st.paper) { st.paper = m.paper; applyPaper(); }
    if (m.view && m.view !== st.view) { st.view = m.view; rerender = true; Player.stop(); }
    if (typeof m.size === "number") { st.size = m.size; st.fit = false; rerender = true; }
    if (typeof m.fit === "boolean" && m.fit !== st.fit) { st.fit = m.fit; rerender = true; }
    if (typeof m.large === "boolean" && m.large !== st.large) { st.large = m.large; rerender = true; }
    if (m.verseSel) { st.verseSel = m.verseSel; rerender = true; }
    if (typeof m.black === "boolean") $("#black").hidden = !m.black;
    if (m.xml) { st.song.xml = m.xml; st.play = m.play || st.play; st.layoutKey = m.layoutKey || st.layoutKey; Ink.load(m.ink || null); reload = true; Player.stop(); }
    if (rerender || reload) await render(reload);
  }

  function applyPaper() {
    document.body.classList.remove("paper-light", "paper-sepia", "paper-dark");
    document.body.classList.add("paper-" + st.paper);
  }

  // ---------------------------------------------------------------- page text
  function fillPage() {
    const s = st.song;
    $("#title").textContent = s ? s.title : "";
    $("#number").textContent = s && s.number ? s.number : "";
    const c = $("#credits"), r = $("#scriptures");
    c.replaceChildren(); r.replaceChildren();
    if (!s) return;
    for (const cr of s.credits || []) c.append(el("div", {}, cr.label ? el("i", {}, cr.label + " ") : null, el("span", {}, cr.text)));
    for (const x of s.scriptures || []) r.append(el("div", {}, el("span", {}, x)));
  }

  function buildWords() {
    words.replaceChildren();
    const all = (st.song && st.song.verses) || [];
    const main = all.filter((v) => !v.chorus), chorus = all.filter((v) => v.chorus);
    if (!all.length) { words.append(el("p", { class: "none" }, "No words are stored for this song.")); return; }
    const sel = st.verseSel.length ? st.verseSel.filter((i) => i < main.length) : main.map((_, i) => i);
    const line = (t) => el("div", {}, el("span", {}, t));
    if (sel.length === 1) {
      const v = main[sel[0]] || main[0];
      const d = el("div", { class: "verse single" });
      if (main.length > 1) d.append(el("div", { class: "vn" }, el("span", {}, `Verse ${sel[0] + 1} of ${main.length}`)));
      for (const t of v.lines) d.append(line(t));
      words.append(d);
      for (const ch of chorus) {
        const cd = el("div", { class: "verse single chorus" });
        for (const t of ch.lines) cd.append(line(t));
        words.append(cd);
      }
      return;
    }
    for (const i of sel) {
      const v = main[i]; if (!v) continue;
      const d = el("div", { class: "verse" });
      d.append(el("div", { class: "vn" }, el("span", {}, main.length > 1 ? `${i + 1}.` : "")));
      const body = el("div"); for (const t of v.lines) body.append(line(t));
      d.append(body); words.append(d);
    }
    for (const ch of chorus) {
      const d = el("div", { class: "verse chorus" });
      d.append(el("div", { class: "vn" }, el("span", {}, "")));
      const body = el("div"); for (const t of ch.lines) body.append(line(t));
      d.append(body); words.append(d);
    }
  }

  function setStatus(msg, err = false) {
    const s = $("#status");
    s.hidden = !msg; s.textContent = msg || ""; s.classList.toggle("err", !!err);
  }

  // ---------------------------------------------------------------- drawing
  function ensureOsmd() {
    if (osmd) return;
    osmd = new opensheetmusicdisplay.OpenSheetMusicDisplay(music, {
      backend: "svg", autoResize: false, pageFormat: "Endless",
      drawTitle: false, drawSubtitle: false, drawComposer: false, drawLyricist: false, drawCredits: false,
      drawPartNames: false, drawPartAbbreviations: false, drawMeasureNumbers: false, drawMetronomeMarks: true,
      followCursor: false, cursorsOptions: [{ type: 0, color: "#006184", alpha: 0.35, follow: false }],
    });
  }

  function stageBox() {
    const cs = getComputedStyle(stage);
    return {
      w: stage.clientWidth - parseFloat(cs.paddingLeft) - parseFloat(cs.paddingRight),
      h: stage.clientHeight - parseFloat(cs.paddingTop) - parseFloat(cs.paddingBottom),
    };
  }
  const pagePad = (s) => 72 * s;

  /** Logical line width (score units at zoom 1). Fixed while pen marks exist so the layout never changes under them. */
  function lineWidth(s) {
    if (Ink.lw) return Ink.lw;
    const box = stageBox();
    return Math.max(260, Math.min(box.w - pagePad(s) - 6, 1350 * s)) / s;
  }

  function renderAt(s) {
    document.documentElement.style.setProperty("--s", s);
    if (st.view !== "music" || !osmd || !st.loadedXml) return;
    music.style.width = lineWidth(s) * s + "px";
    osmd.zoom = s;
    osmd.render();
  }

  function fits() {
    const box = stageBox();
    return page.offsetHeight <= box.h + 0.5 && page.scrollWidth <= box.w + 0.5;
  }

  let chain = Promise.resolve();
  function render(reload = false) {
    chain = chain.then(() => doRender(reload), () => doRender(reload));
    return chain;
  }

  async function doRender(reload) {
    const s = st.song;
    if (!s) return;
    const isPdf = st.view === "pdf" || (!s.xml && s.pdfUrl);
    page.hidden = !!isPdf;
    pdf.hidden = !isPdf;
    document.body.classList.toggle("words-view", st.view === "words");
    if (isPdf) {
      if (pdf.dataset.src !== s.pdfUrl) { pdf.src = s.pdfUrl + "#view=FitH&toolbar=0&navpanes=0"; pdf.dataset.src = s.pdfUrl; }
      post({ type: "rendered", size: st.size, fit: st.fit, view: "pdf" });
      return;
    }
    const showMusic = st.view === "music" && !!s.xml;
    music.hidden = !showMusic; words.hidden = showMusic;
    setStatus(null);
    if (showMusic) {
      ensureOsmd();
      if (reload || st.loadedXml !== s.xml) {
        try { await osmd.load(s.xml); }
        catch (e) { setStatus("This song's music couldn't be drawn. " + e.message, true); st.loadedXml = null; return; }
        st.loadedXml = s.xml;
        Player.cursorSteps = null;
      }
    } else {
      buildWords();
    }
    const min = st.large ? 1.35 : 0.3;
    if (st.fit) {
      let lo = min, hi = showMusic ? 4 : 8, best = lo;
      for (let i = 0; i < (showMusic ? 9 : 14); i++) {
        const mid = (lo + hi) / 2;
        renderAt(mid);
        if (fits()) { best = mid; lo = mid; } else hi = mid;
      }
      // A long song in a short window would shrink past reading size: use a comfortable size
      // and let it scroll instead (the presenter always fits the whole page).
      const readable = showMusic ? 0.75 : 0.9;
      if (best < readable && MODE === "main") {
        const box = stageBox();
        best = Math.min(showMusic ? 1.25 : 1.6, Math.max(readable, box.w / (showMusic ? 1000 : 720)));
      }
      renderAt(best);
      st.size = best;
    } else {
      st.size = Math.max(min, st.size);
      renderAt(st.size);
    }
    Ink.layout();
    post({ type: "rendered", size: st.size, fit: st.fit, view: showMusic ? "music" : "words" });
  }

  // ---------------------------------------------------------------- picture export
  async function exportPng(k) {
    const pr = page.getBoundingClientRect();
    const cs = getComputedStyle(page);
    const canvas = document.createElement("canvas");
    canvas.width = Math.ceil(pr.width * k); canvas.height = Math.ceil(pr.height * k);
    const ctx = canvas.getContext("2d");
    ctx.scale(k, k);
    ctx.fillStyle = cs.backgroundColor === "rgba(0, 0, 0, 0)" ? "#fff" : cs.backgroundColor;
    ctx.fillRect(0, 0, pr.width, pr.height);
    const leaves = [...page.querySelectorAll("h1, #number, span, i")].filter((e) => !e.closest("#music") && !e.closest("#ink") && e.offsetParent && [...e.childNodes].some((n) => n.nodeType === 3 && n.textContent.trim()));
    for (const e of leaves) {
      const s = getComputedStyle(e);
      ctx.font = `${s.fontStyle} ${s.fontWeight} ${s.fontSize} ${s.fontFamily}`;
      ctx.fillStyle = s.color;
      ctx.textBaseline = "alphabetic";
      const text = [...e.childNodes].filter((n) => n.nodeType === 3).map((n) => n.textContent).join("");
      const r = e.getClientRects()[0];
      if (!r) continue;
      const mt = ctx.measureText("Hg");
      let x = r.left - pr.left;
      if (s.textAlign === "center") { ctx.textAlign = "center"; x = r.left - pr.left + r.width / 2; }
      else if (s.textAlign === "right") { ctx.textAlign = "right"; x = r.right - pr.left; }
      else ctx.textAlign = "left";
      ctx.fillText(text, x, r.top - pr.top + (r.height + mt.fontBoundingBoxAscent - mt.fontBoundingBoxDescent) / 2);
    }
    const svgs = [...(music.hidden ? [] : music.querySelectorAll("svg")), ...(inkSvg.childElementCount ? [inkSvg] : [])];
    for (const svg of svgs) {
      const sr = svg.getBoundingClientRect();
      const clone = svg.cloneNode(true);
      clone.setAttribute("xmlns", "http://www.w3.org/2000/svg");
      clone.setAttribute("width", sr.width); clone.setAttribute("height", sr.height);
      const src = "data:image/svg+xml;charset=utf-8," + encodeURIComponent(new XMLSerializer().serializeToString(clone));
      const img = new Image();
      await new Promise((res, rej) => { img.onload = res; img.onerror = rej; img.src = src; });
      ctx.filter = getComputedStyle(svg).filter || "none";
      ctx.drawImage(img, sr.left - pr.left, sr.top - pr.top, sr.width, sr.height);
      ctx.filter = "none";
    }
    return canvas.toDataURL("image/png").split(",")[1];
  }

  // ---------------------------------------------------------------- playback (Web Audio)
  const Player = (() => {
    let ctx = null, master = null, timer = null;
    let playing = false, startAt = 0, segs = [], segIdx = 0, segStartAt = 0, evIdx = 0;
    let opt = { tempo: 1, mute: 0, solo: 0, instrument: "organ", countIn: false, metronome: false, loop: false, volume: 0.8 };
    let lastBeat = -1, clicks = [], visTimers = [], curStep = 0;
    const self = { cursorSteps: null };

    function audio() {
      if (!ctx) {
        ctx = new AudioContext({ latencyHint: "interactive" });
        master = ctx.createGain(); master.gain.value = opt.volume;
        const comp = ctx.createDynamicsCompressor();
        comp.threshold.value = -14; comp.ratio.value = 4;
        master.connect(comp).connect(ctx.destination);
      }
      if (ctx.state === "suspended") ctx.resume();
      return ctx;
    }
    const qSec = () => 60 / ((st.play ? st.play.bpm : 90) * opt.tempo);
    const freq = (m) => 440 * Math.pow(2, (m - 69) / 12);
    const audible = (p) => { const allow = opt.solo ? opt.solo : (0xFF & ~opt.mute); return (p & allow) !== 0; };

    function voice(midi, t0, dur, vel) {
      const f = freq(midi);
      const g = ctx.createGain();
      g.connect(master);
      const end = t0 + Math.max(0.06, dur);
      if (opt.instrument === "piano") {
        const peak = 0.22 * vel;
        g.gain.setValueAtTime(0, t0);
        g.gain.linearRampToValueAtTime(peak, t0 + 0.006);
        g.gain.setTargetAtTime(peak * 0.25, t0 + 0.01, 0.35 + 220 / f * 0.4);
        g.gain.setTargetAtTime(0, end, 0.06);
        for (const [h, a, type] of [[1, 1, "triangle"], [2, 0.35, "sine"], [3, 0.12, "sine"]]) {
          const o = ctx.createOscillator(); o.type = type; o.frequency.value = f * h;
          const og = ctx.createGain(); og.gain.value = a; o.connect(og).connect(g);
          o.start(t0); o.stop(end + 0.4);
        }
      } else {
        // Organ: principal 8′ + 4′ + 2′ with a little 16′, gentle chiff-free attack.
        const peak = 0.11 * vel;
        g.gain.setValueAtTime(0, t0);
        g.gain.linearRampToValueAtTime(peak, t0 + 0.035);
        g.gain.setValueAtTime(peak, end);
        g.gain.linearRampToValueAtTime(0, end + 0.07);
        for (const [h, a] of [[1, 1], [2, 0.55], [4, 0.22], [0.5, 0.18], [3, 0.12]]) {
          const o = ctx.createOscillator(); o.type = "sine"; o.frequency.value = f * h;
          o.detune.value = (h === 2 ? 2 : h === 4 ? -2 : 0);
          const og = ctx.createGain(); og.gain.value = a; o.connect(og).connect(g);
          o.start(t0); o.stop(end + 0.1);
        }
      }
    }

    function click(t0, accent) {
      const o = ctx.createOscillator(), g = ctx.createGain();
      o.frequency.value = accent ? 1760 : 1175; o.type = "square";
      g.gain.setValueAtTime(0.0001, t0);
      g.gain.exponentialRampToValueAtTime(accent ? 0.25 : 0.15, t0 + 0.002);
      g.gain.exponentialRampToValueAtTime(0.0001, t0 + 0.05);
      o.connect(g).connect(master); o.start(t0); o.stop(t0 + 0.06);
      clicks.push(o);
    }

    /** Segments of score time (quarters) to play in order. */
    function plan(m) {
      const p = st.play;
      const end = p.measures.length ? p.measures[p.measures.length - 1].s + p.measures[p.measures.length - 1].l : 0;
      if (m.from === "intro" && p.intro && p.intro.length) return p.intro.map((x) => ({ a: x.a, b: x.b }));
      let a = 0;
      if (m.from === "cursor" && typeof self.pos === "number") a = self.pos;
      if (typeof m.at === "number") a = m.at;
      if (m.loopFrom != null && m.loopTo != null) {
        const ma = p.measures.find((x) => x.i === m.loopFrom), mb = [...p.measures].reverse().find((x) => x.i === m.loopTo);
        if (ma && mb && mb.s + mb.l > ma.s) return [{ a: ma.s, b: mb.s + mb.l }];
      }
      return [{ a: Math.min(a, end), b: end }];
    }

    function play(m) {
      if (!st.play || !st.play.events.length) { post({ type: "playstate", playing: false, message: "There are no notes to play." }); return; }
      Recording.stop();
      stopNow(false);
      Object.assign(opt, pick(m, ["tempo", "mute", "solo", "instrument", "countIn", "metronome", "volume"]));
      opt.loop = !!m.loop || (m.loopFrom != null);
      audio();
      master.gain.value = opt.volume;
      segs = plan(m); segIdx = 0;
      let t = ctx.currentTime + 0.12;
      if (opt.countIn && m.from !== "intro") {
        const [n, len] = st.play.pulse;
        for (let i = 0; i < n; i++) click(t + i * len * qSec(), i === 0);
        t += n * len * qSec();
      }
      startSeg(t);
      playing = true;
      if (!self.cursorSteps) buildCursorSteps();
      if (osmd && osmd.cursor && st.view === "music") osmd.cursor.show();
      timer = setInterval(tick, 25);
      tick();
      post({ type: "playstate", playing: true });
    }

    function startSeg(t) {
      const s = segs[segIdx];
      segStartAt = t;
      evIdx = st.play.events.findIndex((e) => e.t >= s.a - 1e-6);
      if (evIdx < 0) evIdx = st.play.events.length;
      lastBeat = -1;
      self.segStartQ = s.a;
    }

    function tick() {
      if (!playing) return;
      const now = ctx.currentTime, horizon = now + 0.2, q = qSec();
      const s = segs[segIdx];
      const ev = st.play.events;
      while (evIdx < ev.length) {
        const e = ev[evIdx];
        if (e.t >= s.b - 1e-6) break;
        const when = segStartAt + (e.t - s.a) * q;
        if (when > horizon) break;
        if (audible(e.p)) voice(e.m, Math.max(when, now), Math.min(e.d, s.b - e.t) * q * 0.97, (e.p & 1) ? 1.0 : 0.85);
        scheduleVisual(e, when);
        evIdx++;
      }
      if (opt.metronome) {
        const len = st.play.pulse[1];
        for (;;) {
          const beat = lastBeat + 1;
          const bq = Math.ceil(s.a / len - 1e-6) * len + beat * len;
          if (bq >= s.b - 1e-6) break;
          const when = segStartAt + (bq - s.a) * q;
          if (when > horizon) break;
          const meas = st.play.measures.find((x) => bq >= x.s - 1e-6 && bq < x.s + x.l - 1e-6);
          click(Math.max(when, now), meas && Math.abs(bq - meas.s) < 1e-6);
          lastBeat = beat;
        }
      }
      const segEnd = segStartAt + (s.b - s.a) * q;
      self.pos = Math.min(s.b, s.a + (now - segStartAt) / q);
      if (now >= segEnd) {
        segIdx++;
        if (segIdx >= segs.length) {
          if (opt.loop) { segIdx = 0; startSeg(segEnd + 0.05); return; }
          stopNow(true); return;
        }
        startSeg(segEnd + (segs.length > 1 ? 0.35 : 0));
      }
    }

    function scheduleVisual(e, when) {
      if (st.view !== "music" || !osmd || !self.cursorSteps) return;
      const delay = Math.max(0, (when - ctx.currentTime) * 1000);
      visTimers.push(setTimeout(() => moveCursor(e.ms, e.mo), delay));
    }

    function buildCursorSteps() {
      if (!osmd || !osmd.cursor || st.view !== "music" || !st.loadedXml) { self.cursorSteps = null; return; }
      const steps = [];
      const c = osmd.cursor;
      c.reset();
      let guard = 0;
      while (!c.iterator.EndReached && guard++ < 20000) {
        const it = c.iterator;
        const mi = it.CurrentMeasureIndex;
        const meas = osmd.Sheet.SourceMeasures[mi];
        const off = (it.currentTimeStamp.RealValue - meas.AbsoluteTimestamp.RealValue) * 4;
        steps.push({ m: mi, o: Math.round(off * 1000) / 1000 });
        c.next();
      }
      c.reset(); c.hide();
      curStep = 0;
      self.cursorSteps = steps;
    }

    function moveCursor(m, o) {
      const steps = self.cursorSteps;
      if (!steps || !osmd || !playing) return;
      let target = -1;
      for (let i = 0; i < steps.length; i++) {
        if (steps[i].m === m && steps[i].o <= o + 1e-3) target = i;
        if (steps[i].m > m && target >= 0) break;
      }
      if (target < 0) return;
      const c = osmd.cursor;
      if (target < curStep) { c.reset(); curStep = 0; }
      while (curStep < target && !c.iterator.EndReached) { c.next(); curStep++; }
      c.show();
      const img = c.cursorElement;
      if (img && MODE === "main") {
        const r = img.getBoundingClientRect(), sr = stage.getBoundingClientRect();
        if (r.top < sr.top + 40 || r.bottom > sr.bottom - 40) stage.scrollBy({ top: r.top - sr.top - sr.height * 0.3, behavior: "smooth" });
      }
    }

    function stopNow(ended) {
      const was = playing;
      playing = false;
      clearInterval(timer); timer = null;
      for (const t of visTimers) clearTimeout(t);
      visTimers = [];
      if (master && ctx) {
        // Fade out whatever is sounding, then start a fresh output stage.
        const old = master;
        old.gain.setTargetAtTime(0, ctx.currentTime, 0.03);
        setTimeout(() => { try { old.disconnect(); } catch { } }, 300);
        master = ctx.createGain(); master.gain.value = opt.volume;
        const comp = ctx.createDynamicsCompressor(); comp.threshold.value = -14; comp.ratio.value = 4;
        master.connect(comp).connect(ctx.destination);
      }
      clicks = [];
      if (was || ended) post({ type: "playstate", playing: false, ended: !!ended, pos: self.pos || 0 });
    }

    function stop() {
      stopNow(false);
      self.pos = 0;
      if (osmd && osmd.cursor) { try { osmd.cursor.reset(); osmd.cursor.hide(); } catch { } }
      curStep = 0;
    }

    function pause() { stopNow(false); }

    function mix(m) {
      Object.assign(opt, pick(m, ["tempo", "mute", "solo", "instrument", "countIn", "metronome", "volume"]));
      if (master) master.gain.value = opt.volume;
      if (playing && m.tempo != null) {
        // Re-anchor the timeline at the current position so the tempo change is smooth.
        const pos = self.pos;
        segs[segIdx] = { a: pos, b: segs[segIdx].b };
        startSeg(ctx.currentTime + 0.05);
      }
    }

    function pick(o, keys) { const r = {}; for (const k of keys) if (o[k] !== undefined && o[k] !== null) r[k] = o[k]; return r; }

    return Object.assign(self, { play, pause, stop, mix, get playing() { return playing; } });
  })();

  // ---------------------------------------------------------------- recordings (MP3) and MIDI files
  const Recording = (() => {
    const a = $("#recording");
    a.addEventListener("ended", () => post({ type: "playstate", playing: false, ended: true, recording: true }));
    a.addEventListener("error", () => post({ type: "playstate", playing: false, recording: true, message: "The recording couldn't be played." }));
    return {
      cmd(m) {
        if (m.cmd === "play") {
          Player.stop();
          if (a.dataset.src !== m.url) { a.src = m.url; a.dataset.src = m.url; }
          a.preservesPitch = true;
          a.playbackRate = m.tempo || 1;
          a.volume = m.volume != null ? m.volume : 0.9;
          a.play().then(() => post({ type: "playstate", playing: true, recording: true })).catch((e) => post({ type: "playstate", playing: false, recording: true, message: e.message }));
        } else if (m.cmd === "pause") { a.pause(); post({ type: "playstate", playing: false, recording: true }); }
        else if (m.cmd === "stop") this.stop();
        else if (m.cmd === "rate") a.playbackRate = m.tempo || 1;
      },
      stop() { if (!a.paused || a.currentTime) { a.pause(); a.currentTime = 0; post({ type: "playstate", playing: false, recording: true }); } },
    };
  })();

  // ---------------------------------------------------------------- pen marks
  const Ink = (() => {
    const self = { lw: 0 };
    let strokes = [], on = false, tool = "pen", color = "#B00504", drawing = null, saveTimer = null, pendingRestore = null;
    const NS = "http://www.w3.org/2000/svg";
    const widths = { pen: 2.2, highlighter: 14 };

    function load(ink) {
      strokes = []; self.lw = 0; pendingRestore = null;
      $("#inkRestore").hidden = true;
      if (ink && ink.json) {
        try {
          const d = JSON.parse(ink.json);
          strokes = d.strokes || []; self.lw = d.lw || 0;
        } catch { strokes = []; }
      }
      draw();
    }

    function scale() { return st.size || 1; }
    function layout() {
      const show = st.view === "music" && !music.hidden && st.song && st.song.xml;
      inkSvg.style.display = show ? "" : "none";
      inkSvg.setAttribute("width", page.offsetWidth); inkSvg.setAttribute("height", page.offsetHeight);
      draw();
    }
    function origin() {
      const pr = page.getBoundingClientRect(), mr = music.getBoundingClientRect();
      return { x: mr.left - pr.left, y: mr.top - pr.top };
    }
    function pathFor(s) {
      const k = scale(), o = origin(), p = s.pts;
      if (p.length < 2) return "";
      let d = `M${(o.x + p[0] * k).toFixed(1)},${(o.y + p[1] * k).toFixed(1)}`;
      for (let i = 2; i < p.length; i += 2) d += `L${(o.x + p[i] * k).toFixed(1)},${(o.y + p[i + 1] * k).toFixed(1)}`;
      return d;
    }
    function draw() {
      inkSvg.replaceChildren();
      for (const s of strokes) inkSvg.append(makePath(s));
    }
    function makePath(s) {
      const p = document.createElementNS(NS, "path");
      p.setAttribute("d", pathFor(s));
      p.setAttribute("stroke", s.c);
      p.setAttribute("stroke-width", (widths[s.t] || 2.2) * scale());
      if (s.t === "highlighter") p.setAttribute("stroke-opacity", "0.35");
      return p;
    }
    function toLocal(e) {
      const pr = page.getBoundingClientRect(), o = origin(), k = scale();
      return [Math.round(((e.clientX - pr.left - o.x) / k) * 10) / 10, Math.round(((e.clientY - pr.top - o.y) / k) * 10) / 10];
    }
    function save() {
      clearTimeout(saveTimer);
      saveTimer = setTimeout(() => post({ type: "ink", layoutKey: st.layoutKey, json: strokes.length ? JSON.stringify({ lw: self.lw, strokes }) : "" }), 400);
    }
    function eraseAt(x, y) {
      const r = 8 / scale();
      const before = strokes.length;
      strokes = strokes.filter((s) => { for (let i = 0; i < s.pts.length; i += 2) if (Math.hypot(s.pts[i] - x, s.pts[i + 1] - y) < r + (widths[s.t] || 2) / 2) return false; return true; });
      if (strokes.length !== before) { draw(); save(); }
    }

    inkSvg.addEventListener("pointerdown", (e) => {
      if (!on || (e.pointerType === "touch")) return;
      e.preventDefault();
      try { inkSvg.setPointerCapture(e.pointerId); } catch { /* synthetic or already released */ }
      const [x, y] = toLocal(e);
      if (tool === "eraser" || e.button === 5 || (e.buttons & 32)) { drawing = { erase: true }; eraseAt(x, y); return; }
      if (!self.lw) { self.lw = Math.round(lineWidthNow()); }   // pin the layout from the first mark
      drawing = { t: tool, c: tool === "highlighter" ? "#FFD400" : color, pts: [x, y] };
      drawing.el = makePath(drawing); inkSvg.append(drawing.el);
    });
    inkSvg.addEventListener("pointermove", (e) => {
      if (!drawing) return;
      const [x, y] = toLocal(e);
      if (drawing.erase) { eraseAt(x, y); return; }
      const p = drawing.pts;
      if (Math.hypot(p[p.length - 2] - x, p[p.length - 1] - y) < 0.8) return;
      p.push(x, y);
      drawing.el.setAttribute("d", pathFor(drawing));
    });
    const end = () => {
      if (!drawing) return;
      if (!drawing.erase && drawing.pts.length >= 4) { delete drawing.el; strokes.push({ t: drawing.t, c: drawing.c, pts: drawing.pts }); save(); }
      drawing = null; draw();
    };
    inkSvg.addEventListener("pointerup", end);
    inkSvg.addEventListener("pointercancel", end);

    function lineWidthNow() { return parseFloat(music.style.width) / (st.size || 1); }

    self.load = load; self.layout = layout;
    self.cmd = (m) => {
      if (typeof m.on === "boolean") { on = m.on; document.body.classList.toggle("inking", on); }
      if (m.tool) { tool = m.tool; document.body.classList.toggle("erasing", tool === "eraser"); }
      if (m.color) color = m.color;
      if (m.clear) { strokes = []; self.lw = 0; draw(); save(); render(); }
      if (m.undo) { strokes.pop(); if (!strokes.length) self.lw = 0; draw(); save(); }
    };
    return self;
  })();

  // ---------------------------------------------------------------- input
  stage.addEventListener("wheel", (e) => {
    if (!e.ctrlKey) return;
    e.preventDefault();
    const s = Math.min(4, Math.max(0.3, st.size * (e.deltaY < 0 ? 1.08 : 1 / 1.08)));
    st.size = s; st.fit = false;
    render().then(() => post({ type: "size", size: st.size, fit: false }));
  }, { passive: false });

  // Keys typed while the score has focus go to the app (shortcuts live there).
  addEventListener("keydown", (e) => {
    const k = e.key;
    if (["Tab"].includes(k)) return;
    if (k === " " || k.startsWith("Arrow") || k === "PageUp" || k === "PageDown" || k === "Home" || k === "End") {
      if (!(k === "ArrowUp" || k === "ArrowDown") || e.ctrlKey) e.preventDefault();
    }
    if (e.ctrlKey && ["=", "+", "-", "0", "p", "P"].includes(k)) e.preventDefault();
    post({ type: "key", key: k, ctrl: e.ctrlKey, shift: e.shiftKey, alt: e.altKey });
  });
  stage.addEventListener("dblclick", () => post({ type: "key", key: "dblclick" }));
  $("#inkRestore").addEventListener("click", () => post({ type: "key", key: "inkRestore" }));

  let resizeTimer;
  addEventListener("resize", () => { clearTimeout(resizeTimer); resizeTimer = setTimeout(() => { if (st.song) render(); }, 120); });

  // For trying the viewer in a plain browser: window.viewer.handle({ type: "load", ... }).
  if (!wv) window.viewer = { handle, state: st, player: Player };

  post({ type: "ready", mode: MODE });
})();
