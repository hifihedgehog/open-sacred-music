  // The app's words in its language (sent by the app as "strings"); English is the key and the fallback.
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
  // The app's words in its language (sent by the app as "strings"); English is the key and the fallback.
  let words_ = {};
  const tr = (s, ...a) => (words_[s] || s).replace(/\{(\d+)\}/g, (_, i) => String(a[+i] ?? ""));

  const stage = $("#stage"), page = $("#page"), music = $("#music"), words = $("#words"), pdf = $("#pdf"), inkSvg = $("#ink");
  if (MODE === "present") document.body.classList.add("present");
  if (MODE === "print") document.body.classList.add("print-mode");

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
      case "strings": { words_ = m.table || {}; const pen = document.getElementById("inkRestore"); if (pen) pen.textContent = tr("Show pen marks"); return; }
      case "load": return load(m);
      case "set": return set(m);
      case "cursor": return Player.show(m.m, m.o);
      case "sing": return Follow.sing(m);
      case "stop": return Player.stop();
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
    Player.stop(); Recording.stop(); Follow.clear();
    st.song = m.song; st.play = m.play || null;
    st.view = m.view || "music"; st.size = m.size || 1; st.fit = m.fit !== false;
    st.paper = m.paper || st.paper; st.large = !!m.large;
    st.verseSel = m.verseSel || [];
    st.layoutKey = m.layoutKey || "";
    st.printWidth = m.printWidth || 0;
    st.fitHeight = m.fitHeight || 0;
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
    // (The same verses again needn't redraw: a highlighted syllable would be lost for nothing.)
    if (m.verseSel && m.verseSel.join() !== st.verseSel.join()) { st.verseSel = m.verseSel; rerender = true; }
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
    // Notes printed with the song (an optional descant's words, alternate words, how to sing it), below the
    // music and the verses, as in the hymnbook: an italic heading, then the lines.
    const n = $("#notes");
    n.replaceChildren();
    for (const block of s.notes || []) {
      const b = el("div", { class: "note" });
      for (const l of block) b.append(el("div", l.i ? { class: "nh" } : {}, l.i ? el("i", {}, l.t) : el("span", {}, l.t)));
      n.append(b);
    }
    n.hidden = !(s.notes && s.notes.length);
  }

  function buildWords() {
    words.replaceChildren();
    const all = (st.song && st.song.verses) || [];
    const main = all.filter((v) => !v.chorus), chorus = all.filter((v) => v.chorus);
    if (!all.length) { words.append(el("p", { class: "none" }, tr("No words are stored for this song."))); return; }
    const sel = st.verseSel.length ? st.verseSel.filter((i) => i < main.length) : main.map((_, i) => i);
    const line = (t) => el("div", {}, el("span", {}, t));
    if (sel.length === 1) {
      const v = main[sel[0]] || main[0];
      const d = el("div", { class: "verse single", "data-v": String(main[sel[0]] ? sel[0] : 0) });
      if (main.length > 1) d.append(el("div", { class: "vn" }, el("span", {}, tr("Verse {0} of {1}", sel[0] + 1, main.length))));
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
      const d = el("div", { class: "verse", "data-v": String(i) });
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
  /** An optional descant (or obbligato) is shown only in the lines of music where it sings, as in the
      hymnbook: once OSMD has laid out its lines, a descant staff holding only rests in a line takes no
      room (it sits where the next staff is, and the staves below move up) and isn't drawn. It stays in
      the line's list of staves, because OSMD finds staves by their position in that list.
      (OSMD has no setting for this.) */
  const isDescant = (instrument) => /descant|obbligato/i.test((instrument && (instrument.Name || instrument.NameLabel?.text)) || "");
  function onlyRests(staffLine) {
    for (const m of staffLine.Measures || [])
      for (const se of m.staffEntries || [])
        for (const ve of se.sourceStaffEntry?.VoiceEntries || [])
          for (const n of ve.Notes || []) if (!n.isRest()) return false;
    return true;
  }
  (function hideEmptyDescantStaves() {
    const B = opensheetmusicdisplay.MusicSystemBuilder;
    if (!B || B.prototype.__hymnsDescant) return;
    const build = B.prototype.buildMusicSystems;
    B.prototype.buildMusicSystems = function () {
      const systems = build.apply(this, arguments);
      try {
        const rules = this.rules;
        for (const sys of systems) {
          const lines = sys.StaffLines;
          if (!lines.some((l) => isDescant(l.ParentStaff?.ParentInstrument))) continue;
          const keep = lines.filter((l) => !(isDescant(l.ParentStaff?.ParentInstrument) && onlyRests(l)));
          if (keep.length === lines.length || keep.length === 0) continue;
          sys.__hiddenLines = lines.filter((l) => !keep.includes(l));
          for (const l of sys.__hiddenLines) l.__hidden = true;
          // Re-stack the staves that are shown, with the spacing OSMD itself uses.
          let y = 0;
          keep.forEach((l, i) => {
            l.PositionAndShape.RelativePosition.y = y;
            y += rules.StaffHeight;
            if (i + 1 < keep.length) y += l.ParentStaff.ParentInstrument === keep[i + 1].ParentStaff.ParentInstrument ? rules.BetweenStaffDistance : rules.StaffDistance;
          });
          // A hidden staff sits exactly where the next shown staff is (or the last one), taking no room.
          lines.forEach((l, i) => {
            if (!l.__hidden) return;
            const next = lines.slice(i + 1).find((x) => !x.__hidden) || keep[keep.length - 1];
            l.PositionAndShape.RelativePosition.y = next.PositionAndShape.RelativePosition.y;
          });
          sys.PositionAndShape.BorderBottom = y;
        }
      } catch (e) { post({ type: "log", message: "descant layout: " + e.message }); }
      return systems;
    };
    B.prototype.__hymnsDescant = true;
    // OSMD later spaces the staves of each line from their sky and bottom lines: it sees only the staves
    // that are shown, and a hidden staff then takes the position of the next one again.
    const optimize = B.prototype.optimizeDistanceBetweenStaffLines;
    if (optimize) B.prototype.optimizeDistanceBetweenStaffLines = function (sys) {
      if (!sys || !sys.__hiddenLines) return optimize.apply(this, arguments);
      const all = sys.StaffLines.slice();
      const shown = all.filter((l) => !l.__hidden);
      sys.StaffLines.length = 0; sys.StaffLines.push(...shown);
      try { optimize.apply(this, arguments); }
      finally {
        sys.StaffLines.length = 0; sys.StaffLines.push(...all);
        all.forEach((l, i) => {
          if (!l.__hidden) return;
          const next = all.slice(i + 1).find((x) => !x.__hidden) || shown[shown.length - 1];
          l.PositionAndShape.RelativePosition.y = next.PositionAndShape.RelativePosition.y;
        });
      }
    };
    // Hidden staves still get their sky and bottom lines, which later layout steps read.
    const C = opensheetmusicdisplay.VexFlowMusicSheetCalculator;
    if (C) {
      const sky = C.prototype.calculateSkyBottomLines;
      C.prototype.calculateSkyBottomLines = function () {
        sky.apply(this, arguments);
        for (const sys of this.musicSystems || [])
          for (const l of sys.__hiddenLines || []) {
            try { l.SkyBottomLineCalculator.calculateLines(); } catch { }
            // Markings OSMD puts on the (hidden) top staff, such as the tempo mark, are placed above the
            // staff shown in its place: the hidden staff shares that staff's sky line (the same array, so
            // what's placed there also keeps later markings, such as chord symbols, clear of it).
            const i = sys.StaffLines.indexOf(l);
            const shown = sys.StaffLines.slice(i + 1).find((x) => !x.__hidden);
            if (shown && shown.SkyBottomLineCalculator && l.SkyBottomLineCalculator)
              l.SkyBottomLineCalculator.mSkyLine = shown.SkyBottomLineCalculator.mSkyLine;
          }
      };
    }
    // Hidden staves aren't drawn, except the song's markings OSMD keeps on the top staff (such as the tempo
    // mark), which then appear above the staff that's shown in its place.
    const D = opensheetmusicdisplay.VexFlowMusicSheetDrawer;
    if (D) {
      const drawLine = D.prototype.drawStaffLine;
      D.prototype.drawStaffLine = function (line) {
        if (!line.__hidden) return drawLine.apply(this, arguments);
        // Not drawn, but placed (where the staff below is), so the line joining the staves at the left
        // edge, which starts from the top staff, starts at the right height.
        const unit = opensheetmusicdisplay.unitInPixels || 10;
        for (const m of line.Measures) {
          try { m.setAbsoluteCoordinates(m.PositionAndShape.AbsolutePosition.x * unit, m.PositionAndShape.AbsolutePosition.y * unit); } catch { }
        }
        try { this.drawExpressions(line); } catch { }
      };
    }
  })();

  function ensureOsmd() {
    if (osmd) return;
    osmd = new opensheetmusicdisplay.OpenSheetMusicDisplay(music, {
      backend: "svg", autoResize: false, pageFormat: "Endless",
      drawTitle: false, drawSubtitle: false, drawComposer: false, drawLyricist: false, drawCredits: false,
      drawPartNames: false, drawPartAbbreviations: false, drawMeasureNumbers: false, drawMetronomeMarks: true,
      followCursor: false, cursorsOptions: [{ type: 0, color: "#006184", alpha: 0.35, follow: false }],
    });
    // Words must never collide. Each syllable stays inside its measure (never across a barline); otherwise
    // OSMD's own lyric spacing is used, so measures stay as compact as the hymnbook's, and renderAt checks
    // every drawn line of words and gives the notes more room only where it's needed.
    osmd.EngravingRules.LyricOverlapAllowedIntoNextMeasure = false;
  }

  function stageBox() {
    const cs = getComputedStyle(stage);
    return {
      w: stage.clientWidth - parseFloat(cs.paddingLeft) - parseFloat(cs.paddingRight),
      h: stage.clientHeight - parseFloat(cs.paddingTop) - parseFloat(cs.paddingBottom),
    };
  }
  const pagePad = (s) => 72 * s;

  /** Logical line width (score units at zoom 1). The music always fills the window's width; the size
      control changes only how big the notation is, so lines hold more or fewer measures (reflow).
      While showing pen marks the line width they were drawn at is used, so they stay on their notes. */
  function lineWidth(s) {
    if (MODE === "print") return (st.printWidth || 720) / s;   // the paper's printable width
    if (Ink.pinned) return Ink.lw;
    const box = stageBox();
    return Math.max(260, box.w - pagePad(s) - 6) / s;
  }

  const BASE_SPACING = 0.85;   // OSMD's default VoiceSpacingMultiplierVexflow

  function renderAt(s) {
    document.documentElement.style.setProperty("--s", s);
    if (st.view !== "music" || !osmd || !st.loadedXml) return;
    music.style.width = lineWidth(s) * s + "px";
    osmd.zoom = s;
    // Words must never collide. Short notes under long syllables can still squeeze them together, so
    // check what was drawn and, if any syllables touch, give the notes more room (fewer measures a line).
    let spacing = BASE_SPACING;
    osmd.EngravingRules.VoiceSpacingMultiplierVexflow = spacing;
    osmd.render();
    for (let i = 0; i < 6 && lyricsCollide(); i++) {
      spacing *= 1.25;
      osmd.EngravingRules.VoiceSpacingMultiplierVexflow = spacing;
      osmd.render();
    }
    // A narrow window at a large size can leave a measure no room to grow: draw the notes a little
    // smaller (the line keeps the window's width) until the words fit.
    for (let z = s * 0.88, i = 0; i < 10 && lyricsCollide(); i++, z *= 0.88) {
      osmd.zoom = z;
      osmd.render();
    }
    declutterMarkings();
  }

  /** Markings OSMD can place on top of each other (a tempo mark and "Refrain, Unison" at the same note,
      "D.S. al Fine" over a chord symbol): the longer text of an overlapping pair (the label) moves up just
      clear of the other. Up, not across, so a mark tied to a note (such as the introduction bracket) stays
      over its note. Words (lyrics) are left alone: renderAt keeps them apart by spacing the notes. */
  function declutterMarkings() {
    const svg = music.querySelector("svg");
    if (!svg) return;
    const scale = svg.getScreenCTM()?.d || 1;
    const items = [];
    for (const t of svg.querySelectorAll("text")) {
      const g = t.parentNode;
      if (g && g.classList && (g.classList.contains("lyrics") || g.classList.contains("dash"))) continue;
      const s = t.textContent.trim();
      if (s) items.push({ t, s, dy: 0 });
    }
    const box = (it) => it.t.getBoundingClientRect();
    for (let pass = 0; pass < 4; pass++) {
      let moved = false;
      for (let i = 0; i < items.length; i++) for (let j = i + 1; j < items.length; j++) {
        const a = box(items[i]), b = box(items[j]);
        if (!a.width || !b.width) continue;
        const across = Math.min(a.right, b.right) - Math.max(a.left, b.left);
        const down = Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top);
        if (across <= 1 || down <= Math.min(a.height, b.height) * 0.35) continue;
        if (items[i].s === items[j].s && Math.abs(a.left - b.left) < 1) continue;
        const mover = items[i].s.length >= items[j].s.length ? items[i] : items[j];
        const other = mover === items[i] ? b : a, mb = mover === items[i] ? a : b;
        const lift = (mb.bottom - other.top + 2) / scale;   // screen pixels to drawing units
        mover.dy -= lift;
        mover.t.setAttribute("transform", `translate(0,${mover.dy})`);
        moved = true;
      }
      if (!moved) break;
    }
  }

  /** True when any two words (or a word and its hyphen) on the same line of lyrics overlap. */
  function lyricsCollide() {
    // Words and their hyphens (OSMD draws them in groups classed "lyrics" and "dash").
    const items = [];
    for (const t of music.querySelectorAll("svg g.lyrics text, svg g.dash text")) {
      const s = t.textContent.trim();
      if (!s) continue;
      const r = t.getBoundingClientRect();
      if (r.width > 0) items.push({ s, left: r.left, right: r.right, top: r.top, bottom: r.bottom, h: r.height });
    }
    // Any two whose boxes overlap (a sliver of slack across, a third of the height down). The same
    // text drawn twice in the same place (e.g. a hyphen shared by two voices) isn't a collision.
    items.sort((a, b) => a.left - b.left);
    for (let i = 0; i < items.length; i++) {
      const a = items[i];
      for (let j = i + 1; j < items.length && items[j].left < a.right - 0.5; j++) {
        const b = items[j];
        if (a.s === b.s && Math.abs(a.left - b.left) < 1) continue;
        const down = Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top);
        if (down > Math.min(a.h, b.h) * 0.35 && Math.min(a.right, b.right) - b.left > 0.5) return true;
      }
    }
    return false;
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
    // The printed page shows when it's asked for, or in place of music the song doesn't have.
    // Words always show the words.
    const isPdf = !!s.pdfUrl && (st.view === "pdf" || (st.view === "music" && !s.xml));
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
        catch (e) { setStatus(tr("This song's music couldn't be drawn. {0}", e.message), true); st.loadedXml = null; return; }
        st.loadedXml = s.xml;
        Player.cursorSteps = null;
      }
    } else {
      buildWords();
      Follow.reapply();   // the syllable being sung stays highlighted in the redrawn words
    }
    const min = st.large ? 1.35 : 0.3;
    if (MODE === "print" && st.fitHeight > 0) {
      // Largest size that fits the printable height (e.g. one page).
      let lo = 0.2, hi = showMusic ? 1.6 : 3, best = lo;
      for (let i = 0; i < 12; i++) {
        const mid = (lo + hi) / 2;
        renderAt(mid);
        if (page.offsetHeight <= st.fitHeight) { best = mid; lo = mid; } else hi = mid;
      }
      renderAt(best);
      st.size = best;
    } else if (st.fit) {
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

  // ---------------------------------------------------------------- playback cursor
  // The app plays the music (sampled instruments); it tells the page which note is sounding.
  const Player = (() => {
    let curStep = 0, shown = false;
    const self = { cursorSteps: null };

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

    /** Shows the cursor at written measure m, offset o (quarter notes). */
    function show(m, o) {
      if (st.view !== "music" || !osmd || !st.loadedXml) return;
      if (!self.cursorSteps) buildCursorSteps();
      const steps = self.cursorSteps;
      if (!steps) return;
      let target = -1;
      for (let i = 0; i < steps.length; i++) {
        if (steps[i].m === m && steps[i].o <= o + 1e-3) target = i;
        if (steps[i].m > m && target >= 0) break;
      }
      if (target < 0) return;
      const c = osmd.cursor;
      if (target < curStep) { c.reset(); curStep = 0; }
      while (curStep < target && !c.iterator.EndReached) { c.next(); curStep++; }
      c.show(); shown = true;
      const img = c.cursorElement;
      if (img && MODE === "main") {
        const r = img.getBoundingClientRect(), sr = stage.getBoundingClientRect();
        if (r.top < sr.top + 40 || r.bottom > sr.bottom - 40) stage.scrollBy({ top: r.top - sr.top - sr.height * 0.3, behavior: "smooth" });
      }
    }

    function stop() {
      if (osmd && osmd.cursor && shown) { try { osmd.cursor.reset(); osmd.cursor.hide(); } catch { } }
      curStep = 0; shown = false;
    }

    return Object.assign(self, { show, stop, pause() { } });
  })();

  // ---------------------------------------------------------------- follow along (presenter)
  /** Highlights the syllable being sung. The app says where the music is (written measure m, offset o in
      quarter notes), which verse v is sung (-1: none, as in an introduction) and its lyric number n. The
      syllable there comes from the song's MusicXML lyrics (not a descant's). In the words view it's found
      in the verse's text by reading on from the last one; when it isn't just ahead (a repeated refrain, the
      presenter opened partway, a jump back), it's looked for together with the syllables that follow it,
      so a common word like "the" is found in the right line. In the music view the lyric under the note is
      coloured. */
  const Follow = (() => {
    let xmlOf = null, at = new Map(), order = new Map();   // "m|o" → [{ n, text }]; n → [keys in order]
    let verseOf = -1, pos = 0, marked = null, svgMarked = null, last = null;

    const keyOf = (m, o) => m + "|" + Math.round(o * 1000) / 1000;

    function load() {
      if (xmlOf === (st.song?.xml || null)) return;
      xmlOf = st.song?.xml || null; at = new Map(); order = new Map();
      if (!xmlOf) return;
      try {
        const doc = new DOMParser().parseFromString(xmlOf, "application/xml");
        // A descant (or obbligato) sings words of its own: not the verse's.
        const descants = new Set([...doc.querySelectorAll("part-list > score-part")]
          .filter((p) => /descant|obbligato/i.test(p.querySelector("part-name")?.textContent || "")).map((p) => p.getAttribute("id")));
        const found = [];
        for (const part of doc.querySelectorAll("part")) {
          if (descants.has(part.getAttribute("id"))) continue;
          let divisions = 1, mi = 0;
          for (const measure of part.querySelectorAll(":scope > measure")) {
            let t = 0, prev = 0;   // where the measure is, and where the last note began (for a chord)
            for (const e of measure.children) {
              const dur = +(e.querySelector(":scope > duration")?.textContent || 0);
              if (e.tagName === "attributes") { const d = e.querySelector("divisions"); if (d) divisions = +d.textContent || 1; }
              else if (e.tagName === "backup") t -= dur;
              else if (e.tagName === "forward") t += dur;
              else if (e.tagName === "note") {
                const chord = !!e.querySelector(":scope > chord"), grace = !!e.querySelector(":scope > grace");
                const start = chord ? prev : t;
                if (!chord && !grace) { prev = t; t += dur; }
                for (const ly of e.querySelectorAll(":scope > lyric")) {
                  // The hymnbooks put the verse number before the first syllable as a piece of its own ("1." then "The").
                  const text = [...ly.querySelectorAll(":scope > text")].map((x) => x.textContent)
                    .filter((s) => !/^\s*\d+\s*[.)]?\s*$/.test(s)).join("");
                  if (!text.trim()) continue;
                  found.push({ m: mi, o: start / divisions, n: ly.getAttribute("number") || "1", text });
                }
              }
            }
            mi++;
          }
        }
        found.sort((a, b) => a.m - b.m || a.o - b.o);
        for (const f of found) {
          const key = keyOf(f.m, f.o);
          const list = at.get(key) || []; if (!at.has(key)) at.set(key, list);
          if (list.some((x) => x.n === f.n)) continue;   // the same words in two parts
          list.push({ n: f.n, text: f.text });
          const seq = order.get(f.n) || []; if (!order.has(f.n)) order.set(f.n, seq);
          seq.push(key);
        }
      } catch { at = new Map(); order = new Map(); }
    }

    // Letters and digits only, in lower case, so "Lo," "lo" and "lo-" all match.
    const isLetter = (c) => /[\p{L}\p{N}]/u.test(c);
    const letters = (s) => [...s.normalize("NFC").toLowerCase()].filter(isLetter);

    /** The verse's text (and any refrain) as one string, the lines it came from, and where each letter is
        (positions in the string's own units, as slice() counts them). */
    function textOf(v) {
      const blocks = [...words.querySelectorAll(`.verse[data-v="${v}"]`), ...words.querySelectorAll(".verse.chorus")];
      const lines = [];
      let text = "";
      for (const b of blocks) for (const span of b.querySelectorAll("div > span")) {
        if (span.parentElement.classList.contains("vn")) continue;
        const plain = (span.dataset.plain ?? span.textContent).normalize("NFC");
        lines.push({ span, start: text.length, plain });
        text += plain + "\n";
      }
      const idx = [], chars = [];
      for (let i = 0; i < text.length; i++) {
        const c = text[i];
        if (isLetter(c)) { idx.push(i); chars.push(c.toLowerCase()); }
      }
      return { lines, idx, chars };
    }

    function find(t, syl, from, to) {
      if (!syl.length) return -1;
      for (let k = Math.max(0, from); k + syl.length <= Math.min(to, t.chars.length); k++) {
        let ok = true;
        for (let j = 0; j < syl.length && ok; j++) ok = t.chars[k + j] === syl[j];
        if (ok) return k;
      }
      return -1;
    }

    function unmark() {
      if (marked && marked.span.isConnected) marked.span.textContent = marked.plain;
      marked = null;
      if (svgMarked) {
        for (const node of svgMarked) { try { if (node.tagName === "rect") node.remove(); else node.style.fill = ""; } catch { } }
        svgMarked = null;
      }
    }

    /** The letters of the syllable sung at key and of the next ones (count in all) in this verse's lyrics. */
    function withNext(n, key, text, count) {
      const seq = order.get(n) || [];
      let s = text;
      const i = seq.indexOf(key);
      for (let j = 1; j < count && i >= 0 && i + j < seq.length; j++) {
        const next = (at.get(seq[i + j]) || []).find((x) => x.n === n);
        if (next) s += next.text;
      }
      return letters(s);
    }

    function markWords(v, n, key, text) {
      const t = textOf(v);
      if (!t.lines.length) return;
      if (v !== verseOf) { verseOf = v; pos = 0; }
      const from = pos;
      const syl = letters(text);
      if (!syl.length) return;
      // Read on from the last syllable, a little way.
      let k = find(t, syl, pos, pos + 40);
      // Else the place where it and the syllables after it are sung, anywhere in the verse.
      for (let count = 3; k < 0 && count >= 1; count--) k = find(t, withNext(n, key, text, count), 0, t.chars.length);
      if (k < 0) return;
      pos = k + syl.length;
      last = { v, n, key, text, from };
      const a = t.idx[k], b = t.idx[k + syl.length - 1] + 1;
      const line = t.lines.filter((l) => l.start <= a).pop();
      if (!line) return;
      unmark();
      const s = a - line.start, e = Math.min(b - line.start, line.plain.length);
      line.span.dataset.plain = line.plain;
      line.span.replaceChildren(line.plain.slice(0, s), el("mark", { class: "sing" }, line.plain.slice(s, e)), line.plain.slice(e));
      marked = { span: line.span, plain: line.plain };
    }

    function markMusic(m, o, n) {
      try {
        const staves = osmd?.GraphicSheet?.MeasureList?.[m];
        if (!staves) return;
        const nodes = [];
        for (const gm of staves) for (const se of gm?.staffEntries || []) {
          if (isDescant(gm?.ParentStaff?.ParentInstrument)) continue;
          if (Math.abs(se.relInMeasureTimestamp.RealValue * 4 - o) > 1e-3) continue;
          for (const le of se.LyricsEntries || []) {
            if (String(le.LyricsEntry?.VerseNumber) !== n) continue;
            const node = le.GraphicalLabel?.SVGNode;
            if (node) nodes.push(node);
          }
        }
        if (!nodes.length) return;
        unmark();
        // A box in the accent colour behind the syllable, its letters white (as in the words view). A dark
        // page draws the music inverted, which turns this into dark letters on a bright blue box.
        const box = st.paper === "dark" ? "#006CBA" : "#006184";
        svgMarked = [];
        for (const node of nodes) {
          const b = node.getBBox(), pad = b.height * 0.12;
          const rect = document.createElementNS("http://www.w3.org/2000/svg", "rect");
          rect.setAttribute("x", b.x - pad); rect.setAttribute("y", b.y - pad);
          rect.setAttribute("width", b.width + 2 * pad); rect.setAttribute("height", b.height + 2 * pad);
          rect.setAttribute("rx", pad); rect.setAttribute("fill", box);
          node.parentNode.insertBefore(rect, node);
          node.style.fill = "#FFFFFF";
          svgMarked.push(node, rect);
        }
      } catch { }
    }

    function sing(m) {
      if (m.v == null || m.v < 0) { unmark(); last = null; return; }
      load();
      const key = keyOf(m.m, m.o);
      const here = at.get(key);
      if (!here) return;
      const n = m.n != null ? String(m.n) : String(m.v + 1);
      // Its own line of words, or the one line sung there (words every verse shares, or a written-out form).
      const ly = here.find((x) => x.n === n) || (here.length === 1 ? here[0] : null);
      if (!ly) return;
      if (st.view === "words") markWords(m.v, ly.n, key, ly.text);
      else if (st.view === "music") markMusic(m.m, m.o, ly.n);
    }

    /** After the words are drawn again, the same syllable is marked again. */
    function reapply() {
      if (!last || st.view !== "words") return;
      marked = null; verseOf = last.v; pos = last.from;
      markWords(last.v, last.n, last.key, last.text);
    }

    return { sing, reapply, clear: () => { unmark(); verseOf = -1; pos = 0; last = null; } };
  })();

  // ---------------------------------------------------------------- recordings (MP3) and MIDI files
  const Recording = (() => {
    const a = $("#recording");
    // Each play the app asks for carries an id, echoed back so it can tell a late report about an earlier song.
    let playId = 0;
    a.addEventListener("ended", () => post({ type: "playstate", playing: false, ended: true, recording: true, id: playId }));
    a.addEventListener("error", () => { if (a.getAttribute("src")) post({ type: "playstate", playing: false, recording: true, id: playId, message: tr("The recording couldn't be played.") }); });
    // Where the recording is, for the app's seek bar (a few times a second while it plays).
    let lastPos = 0;
    const pos = () => post({ type: "recpos", t: a.currentTime || 0, d: isFinite(a.duration) ? a.duration : 0 });
    a.addEventListener("loadedmetadata", pos);
    a.addEventListener("seeked", pos);
    a.addEventListener("timeupdate", () => { const now = performance.now(); if (now - lastPos >= 200) { lastPos = now; pos(); } });
    const seekTo = (t) => { if (isFinite(a.duration)) a.currentTime = Math.max(0, Math.min(a.duration - 0.05, t)); };
    return {
      cmd(m) {
        if (m.cmd === "play") {
          Player.stop();
          if (a.dataset.src !== m.url) { a.src = m.url; a.dataset.src = m.url; }
          a.preservesPitch = true;
          a.playbackRate = m.tempo || 1;
          a.volume = m.volume != null ? m.volume : 0.9;
          const id = playId = m.id || 0;
          a.play().then(() => post({ type: "playstate", playing: true, recording: true, id }))
            // Stopped or paused before it began (another song opened): that's not a failure.
            .catch((e) => { if (e.name !== "AbortError") post({ type: "playstate", playing: false, recording: true, id, message: e.message }); });
        } else if (m.cmd === "pause") { a.pause(); post({ type: "playstate", playing: false, recording: true }); }
        else if (m.cmd === "stop") this.stop();
        else if (m.cmd === "rate") a.playbackRate = m.tempo || 1;
        else if (m.cmd === "seek") seekTo(m.t || 0);              // a point in seconds
        else if (m.cmd === "skip") seekTo(a.currentTime + (m.dt || 0));   // back or forward by seconds
      },
      stop() { if (!a.paused || a.currentTime) { a.pause(); a.currentTime = 0; post({ type: "playstate", playing: false, recording: true }); pos(); } },
    };
  })();

  // ---------------------------------------------------------------- pen marks
  const Ink = (() => {
    // lw: the line width (score units) the marks were drawn at. pinned: the music is laid out at lw
    // so the marks sit on their notes. Otherwise the music reflows freely and marks show only when
    // the layout happens to match; a button offers to switch to the marks' layout.
    const self = { lw: 0, pinned: false };
    let strokes = [], on = false, tool = "pen", color = "#B00504", drawing = null, saveTimer = null, unsaved = null;
    const NS = "http://www.w3.org/2000/svg";
    const widths = { pen: 2.2, highlighter: 14 };
    const restoreBtn = $("#inkRestore");
    restoreBtn.addEventListener("click", () => { self.pinned = true; restoreBtn.hidden = true; render(); });

    function load(ink) {
      flush();   // marks just made belong to the song and layout being left
      strokes = []; self.lw = 0; self.pinned = false;
      restoreBtn.hidden = true;
      if (ink && ink.json) {
        try {
          const d = JSON.parse(ink.json);
          strokes = d.strokes || []; self.lw = d.lw || 0;
        } catch { strokes = []; }
      }
      draw();
    }

    function scale() { return st.size || 1; }
    const matches = () => self.pinned || !self.lw || Math.abs(lineWidthNow() - self.lw) / self.lw < 0.01;
    function layout() {
      const show = st.view === "music" && !music.hidden && st.song && st.song.xml;
      const visible = show && matches();
      inkSvg.style.display = visible ? "" : "none";
      restoreBtn.hidden = !(show && strokes.length && !visible && MODE === "main");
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
    // Saved a moment after the last change, for the song and layout they were made on.
    function save() {
      clearTimeout(saveTimer);
      unsaved = { type: "ink", songId: st.song ? st.song.id : "", layoutKey: st.layoutKey, json: strokes.length ? JSON.stringify({ lw: self.lw, strokes }) : "" };
      saveTimer = setTimeout(flush, 400);
    }
    function flush() {
      clearTimeout(saveTimer);
      if (unsaved) { post(unsaved); unsaved = null; }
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
      if (!self.lw || !strokes.length) { self.lw = lineWidthNow(); }   // marks belong to this layout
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
      if (typeof m.on === "boolean") {
        on = m.on; document.body.classList.toggle("inking", on);
        // Writing more marks: switch to the layout the existing marks were made on.
        if (on && strokes.length && !matches()) { self.pinned = true; restoreBtn.hidden = true; render(); }
      }
      if (m.tool) { tool = m.tool; document.body.classList.toggle("erasing", tool === "eraser"); }
      if (m.color) color = m.color;
      if (m.clear) { strokes = []; self.lw = 0; self.pinned = false; draw(); save(); render(); }
      if (m.undo && on && strokes.length) { strokes.pop(); if (!strokes.length) self.lw = 0; draw(); save(); }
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

  /** The written measure under a point on the music, or -1. */
  function measureAt(clientX, clientY) {
    if (!osmd || !osmd.GraphicSheet || music.hidden) return -1;
    const svg = music.querySelector("svg");
    if (!svg) return -1;
    const r = svg.getBoundingClientRect(), unit = 10 * osmd.zoom;
    const x = (clientX - r.left) / unit, y = (clientY - r.top) / unit;
    const list = osmd.GraphicSheet.MeasureList;
    for (let i = 0; i < list.length; i++) {
      const col = (list[i] || []).filter(Boolean);
      if (!col.length) continue;
      const a = col[0].PositionAndShape, b = col[col.length - 1].PositionAndShape;
      const x1 = a.AbsolutePosition.x + a.BorderLeft, x2 = a.AbsolutePosition.x + a.BorderRight;
      const y1 = a.AbsolutePosition.y + a.BorderTop - 3, y2 = b.AbsolutePosition.y + b.BorderBottom + 3;
      if (x >= x1 && x <= x2 && y >= y1 && y <= y2) return i;
    }
    return -1;
  }

  // Click the music to play from that measure (the app decides what that means).
  music.addEventListener("click", (e) => {
    if (document.body.classList.contains("inking")) return;
    const m = measureAt(e.clientX, e.clientY);
    if (m < 0) return;
    Player.show(m, 0);
    post({ type: "seek", m });
  });

  let resizeTimer;
  addEventListener("resize", () => { clearTimeout(resizeTimer); resizeTimer = setTimeout(() => { if (st.song) render(); }, 120); });

  // For trying the viewer in a plain browser: window.viewer.handle({ type: "load", ... }).
  if (!wv) window.viewer = { handle, state: st, player: Player, get osmd() { return osmd; } };

  post({ type: "ready", mode: MODE });
})();
