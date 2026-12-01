"use strict";

(() => {
  const byId = id => document.getElementById(id);
  const viewport = byId("viewport");
  const body = byId("paragraphs");
  const flow = byId("flow");
  const note = byId("note");
  const menu = byId("selection-menu");
  const root = document.documentElement;
  let revision = 0;
  let paged = false;
  let pageKeys = [{ code: "KeyJ", modifiers: 0 }, { code: "KeyL", modifiers: 0 }];
  let anchor = { paragraph: 0, offset: 0 };
  let paragraphs = [];
  let selection = null;
  let pendingReport = 0;
  let lastPosition = "";
  let pointerDown = null;
  let noteSource = null;
  let heldAnchor = null;
  const importedFonts = new Set();

  function post(kind, fields = {}) {
    window.webkit.messageHandlers.floatLeaf.postMessage({ kind, revision, ...fields });
  }

  // EPUB offsets and DOM text offsets both count UTF-16 code units, including note markers.
  function pointAt(element, offset) {
    const walker = document.createTreeWalker(element, NodeFilter.SHOW_TEXT);
    let node;
    let previous = null;
    while ((node = walker.nextNode())) {
      if (offset < node.length) return [node, offset];
      offset -= node.length;
      previous = node;
    }
    return previous ? [previous, previous.length] : [element, 0];
  }

  function charRect(element, offset) {
    const [node, start] = pointAt(element, offset);
    const range = document.createRange();
    if (node.nodeType === Node.TEXT_NODE && node.length) {
      const index = Math.min(start, node.length - 1);
      range.setStart(node, index);
      range.setEnd(node, index + 1);
      const rects = range.getClientRects();
      if (rects.length) return rects[0];
    }
    return element.getBoundingClientRect();
  }

  const clamp = (value, min, max) => Math.max(min, Math.min(value, max));
  const gap = () => parseFloat(getComputedStyle(flow).columnGap);
  const pitch = () => paged ? viewport.clientWidth + gap() : viewport.clientHeight;
  function pageCount() {
    if (!pitch()) return 1;
    return Math.max(1, paged
      ? Math.round((viewport.scrollWidth + gap()) / pitch())
      : Math.ceil(viewport.scrollHeight / pitch()));
  }

  function currentPage() {
    if (!pitch()) return 1;
    if (!paged && viewport.scrollTop > 0 && viewport.scrollTop + viewport.clientHeight >= viewport.scrollHeight - 1)
      return pageCount();
    return (paged ? Math.round(viewport.scrollLeft / pitch()) : Math.floor(viewport.scrollTop / pitch())) + 1;
  }

  function lowerBound(count, predicate) {
    let low = 0;
    let high = count;
    while (low < high) {
      const middle = (low + high) >>> 1;
      if (predicate(middle)) high = middle;
      else low = middle + 1;
    }
    return low;
  }

  function firstVisible() {
    if (!body.children.length || (!viewport.scrollTop && !viewport.scrollLeft))
      return { paragraph: 0, offset: 0 };
    const bounds = viewport.getBoundingClientRect();
    const visible = rect => paged ? rect.right > bounds.left + .1 : rect.bottom > bounds.top + .1;
    const first = lowerBound(paragraphs.length, i => {
      return visible(charRect(body.children[i], Math.max(0, paragraphs[i].text.length - 1)));
    });
    const paragraph = Math.min(first, paragraphs.length - 1);
    const offset = lowerBound(paragraphs[paragraph].text.length,
      index => visible(charRect(body.children[paragraph], index)));
    return { paragraph, offset };
  }

  function report() {
    pendingReport = 0;
    if (!viewport.clientWidth || !viewport.clientHeight || !revision) return;
    let visible = false;
    if (heldAnchor && !heldAnchor.atEnd && body.children[heldAnchor.paragraph]) {
      const glyph = charRect(body.children[heldAnchor.paragraph], heldAnchor.offset);
      const bounds = viewport.getBoundingClientRect();
      visible = glyph.right > bounds.left && glyph.left < bounds.right && glyph.bottom > bounds.top && glyph.top < bounds.bottom;
    }
    anchor = visible ? heldAnchor : firstVisible();
    const position = { ...anchor, page: currentPage(), pages: pageCount() };
    const key = JSON.stringify(position);
    if (key !== lastPosition) {
      lastPosition = key;
      post("position", position);
    }
  }

  function queueReport() {
    if (!pendingReport) pendingReport = requestAnimationFrame(report);
  }

  function jump(location) {
    if (!viewport.clientWidth || !viewport.clientHeight) return;
    if (paged) {
      // WebKit lays out overflow columns when their width and height match the reading viewport.
      flow.style.setProperty("--page-width", viewport.clientWidth + "px");
      flow.style.setProperty("--page-height", viewport.clientHeight + "px");
    }
    if (location.atEnd) {
      viewport.scrollLeft = paged ? viewport.scrollWidth : 0;
      viewport.scrollTop = paged ? 0 : viewport.scrollHeight;
    } else if (!location.paragraph && !location.offset && !location.highlight) {
      viewport.scrollLeft = viewport.scrollTop = 0;
    } else if (body.children[location.paragraph]) {
      const rect = charRect(body.children[location.paragraph], location.offset);
      const bounds = viewport.getBoundingClientRect();
      if (paged) {
        const x = rect.left - bounds.left + viewport.scrollLeft;
        viewport.scrollLeft = Math.floor((x + .5) / pitch()) * pitch();
      } else {
        viewport.scrollTop += rect.top - bounds.top - 1;
      }
    }
    queueReport();
  }

  function closeNote(returnFocus = false) {
    note.hidden = true;
    if (returnFocus && noteSource) noteSource.focus({ preventScroll: true });
    noteSource = null;
  }

  function clearSelection() {
    menu.hidden = true;
    selection = null;
    window.getSelection().removeAllRanges();
  }

  function placePopup(element, rect) {
    element.hidden = false;
    const width = element.offsetWidth, height = element.offsetHeight;
    const left = clamp(rect.left, 4, innerWidth - width - 4);
    const top = rect.bottom + height + 6 <= innerHeight
      ? rect.bottom + 4 : Math.max(4, rect.top - height - 4);
    element.style.left = left + "px";
    element.style.top = top + "px";
  }

  function turn(direction) {
    if (!direction) return;
    direction = Math.sign(direction);
    heldAnchor = null;
    closeNote();
    clearSelection();
    const before = paged ? viewport.scrollLeft : viewport.scrollTop;
    const maximum = paged ? viewport.scrollWidth - viewport.clientWidth : viewport.scrollHeight - viewport.clientHeight;
    if ((direction < 0 && before <= 1) || (direction > 0 && before >= maximum - 1)) {
      post("boundary", { direction });
      return;
    }
    if (paged) viewport.scrollLeft = (currentPage() - 1 + direction) * pitch();
    else viewport.scrollTop += direction * viewport.clientHeight;
    queueReport();
  }

  function buildChapter(command) {
    revision = command.revision;
    paragraphs = command.paragraphs;
    byId("book-title").textContent = command.bookTitle;
    byId("chapter-title").textContent = command.chapterTitle;
    const inlineTitle = paragraphs.length > 0 && paragraphs[0].text.trim() === command.chapterTitle.trim();
    byId("chapter-title").hidden = inlineTitle;
    byId("chapter-title").parentElement.classList.toggle("with-inline-title", inlineTitle);
    closeNote();
    clearSelection();
    lastPosition = "";
    const fragment = document.createDocumentFragment();
    paragraphs.forEach((paragraph, index) => {
      const element = document.createElement("p");
      element.dataset.index = index;
      if (!index && inlineTitle) {
        element.className = "chapter-heading";
        element.setAttribute("role", "heading");
        element.setAttribute("aria-level", "1");
      }
      let consumed = 0;
      paragraph.notes.forEach(ref => {
        element.append(paragraph.text.slice(consumed, ref.start));
        const sup = document.createElement("sup");
        sup.textContent = paragraph.text.slice(ref.start, ref.start + ref.length);
        sup.dataset.note = ref.text;
        sup.tabIndex = 0;
        sup.setAttribute("role", "button");
        element.append(sup);
        consumed = ref.start + ref.length;
      });
      element.append(paragraph.text.slice(consumed));
      fragment.append(element);
    });
    body.replaceChildren(fragment);
    go(command);
  }

  function clearHighlight() {
    body.querySelectorAll("mark").forEach(mark => {
      const parent = mark.parentNode;
      mark.replaceWith(...mark.childNodes);
      parent.normalize();
    });
  }

  function highlightText(para, start, text) {
    const lines = text.split(/\r\n|\n|\r/);
    lines.forEach((line, i) => {
      const el = body.children[para + i];
      if (!el || !line.length) return;
      const from = i ? 0 : start;
      const to = from + line.length;
      const walker = document.createTreeWalker(el, NodeFilter.SHOW_TEXT);
      const ranges = [];
      let node, offset = 0;
      while ((node = walker.nextNode())) {
        const left = Math.max(from - offset, 0);
        const right = Math.min(to - offset, node.length);
        if (right > left) {
          const range = document.createRange();
          range.setStart(node, left);
          range.setEnd(node, right);
          ranges.push(range);
        }
        offset += node.length;
      }
      ranges.forEach(range => range.surroundContents(document.createElement("mark")));
    });
  }

  function go(command) {
    revision = command.revision;
    lastPosition = "";
    clearHighlight();
    closeNote();
    clearSelection();
    if (command.highlight) highlightText(command.paragraph, command.offset, command.highlight);
    heldAnchor = { paragraph: command.paragraph, offset: command.offset, atEnd: !!command.atEnd };
    anchor = heldAnchor;
    jump(command);
  }

  function color(hex, alpha) {
    const n = parseInt(hex.slice(1), 16);
    return "rgba(" + (n >> 16) + "," + (n >> 8 & 255) + "," + (n & 255) + "," + alpha + ")";
  }

  function applyStyle(style) {
    const saved = heldAnchor || anchor;
    const css = root.style;
    css.setProperty("--ink", color(style.ink, style.textOpacity));
    css.setProperty("--rule", color(style.ink, style.textOpacity * .25));
    css.setProperty("--highlight", color(style.ink, style.textOpacity * .26));
    css.setProperty("--paper", color(style.paper, style.paperOpacity));
    css.setProperty("--font-size", style.fontSize + "px");
    for (const family of [style.englishFont, style.chineseFont]) {
      if (!/^FloatLeaf-[a-f0-9]{64}$/.test(family) || importedFonts.has(family)) continue;
      const id = family.slice("FloatLeaf-".length);
      const font = new FontFace(family, "url(floatleaf-font://library/" + id + ")");
      importedFonts.add(family);
      document.fonts.add(font);
    }
    css.setProperty("--reading-font", [style.englishFont, style.chineseFont].map(name => JSON.stringify(name)).join(", ") + ", serif");
    root.classList.toggle("paged", style.paged);
    root.lang = style.english ? "en" : "zh-CN";
    byId("note-label").textContent = style.english ? "Note" : "注释";
    byId("excerpt").textContent = style.english ? "Save excerpt" : "摘抄";
    byId("copy").textContent = style.english ? "Copy" : "复制";
    byId("close-note").setAttribute("aria-label", style.english ? "Close" : "关闭");
    viewport.setAttribute("aria-label", style.english ? "Book text" : "正文");
    paged = style.paged;
    closeNote();
    menu.hidden = true;
    jump(saved);
  }

  function reflow() { jump(heldAnchor || anchor); }
  new ResizeObserver(reflow).observe(viewport);
  document.fonts.addEventListener("loadingdone", reflow);

  function selectedPassage() {
    const selected = window.getSelection();
    if (!selected.rangeCount || selected.isCollapsed || !body.children.length) return null;
    const range = selected.getRangeAt(0).cloneRange();
    if (!range.intersectsNode(body)) return null;
    // Clip header-to-body and whole-chapter selections to the same paragraphs the EPUB model stores.
    const first = body.firstElementChild, last = body.lastElementChild;
    if (range.comparePoint(first, 0) >= 0) range.setStart(first, 0);
    if (range.comparePoint(last, last.childNodes.length) <= 0) range.setEnd(last, last.childNodes.length);
    function locate(node, offset, ending) {
      let element = node.nodeType === Node.ELEMENT_NODE ? node : node.parentElement;
      const p = element.closest("p[data-index]");
      if (p) {
        const prefix = document.createRange();
        prefix.selectNodeContents(p);
        prefix.setEnd(node, offset);
        return [Number(p.dataset.index), prefix.toString().length];
      }
      if (element === body) {
        const i = clamp(ending ? offset - 1 : offset, 0, paragraphs.length - 1);
        return [i, ending ? paragraphs[i].text.length : 0];
      }
      return null;
    }
    const start = locate(range.startContainer, range.startOffset, false);
    const end = locate(range.endContainer, range.endOffset, true);
    if (!start || !end) return null;
    // When WebKit ends a triple-click selection at the following paragraph's leading edge,
    // omit the unselected paragraph so the saved excerpt ends at its last actual character.
    if (end[0] > start[0] && !end[1]) {
      end[0]--;
      end[1] = paragraphs[end[0]].text.length;
    }
    const lines = paragraphs.slice(start[0], end[0] + 1).map(p => p.text);
    if (!lines.length) return null;
    lines[lines.length - 1] = lines[lines.length - 1].slice(0, end[1]);
    lines[0] = lines[0].slice(start[1]);
    const text = lines.join("\n");
    return text.trim() ? { paragraph: start[0], offset: start[1], text } : null;
  }

  document.addEventListener("pointerdown", e => {
    if (menu.contains(e.target) || note.contains(e.target)) return;
    if (e.button !== 0) return;
    menu.hidden = true;
    selection = null;
    if (!e.target.closest("sup")) closeNote();
    pointerDown = { x: e.clientX, y: e.clientY };
  });
  document.addEventListener("pointerup", e => {
    if (!pointerDown || e.button !== 0) return;
    const dragged = Math.hypot(e.clientX - pointerDown.x, e.clientY - pointerDown.y) >= 3;
    pointerDown = null;
    // The native editor finalizes its selection after dispatching pointerup.
    requestAnimationFrame(() => {
      selection = selectedPassage();
      if (selection) {
        closeNote();
        placePopup(menu, { left: e.clientX, top: e.clientY, bottom: e.clientY });
      } else if (!dragged && paged && viewport.contains(e.target) && !e.target.closest("sup")) {
        if (e.clientX < innerWidth * .25) turn(-1);
        else if (e.clientX > innerWidth * .75) turn(1);
      }
    });
  });
  menu.addEventListener("mousedown", e => e.preventDefault());
  for (const kind of ["excerpt", "copy"]) byId(kind).addEventListener("click", () => {
    if (selection) post(kind, selection);
    clearSelection();
  });
  byId("close-note").addEventListener("click", () => closeNote(true));
  function openNote(sup) {
    clearSelection();
    if (noteSource === sup && !note.hidden) { closeNote(); return; }
    noteSource = sup;
    byId("note-text").textContent = sup.dataset.note;
    placePopup(note, sup.getBoundingClientRect());
  }
  body.addEventListener("click", e => {
    const sup = e.target.closest("sup");
    if (sup && window.getSelection().isCollapsed) openNote(sup);
  });

  viewport.addEventListener("scroll", () => {
    closeNote();
    menu.hidden = true;
    queueReport();
  });
  let wheelDistance = 0, lastWheel = 0, turnedThisGesture = false;
  viewport.addEventListener("wheel", e => {
    if (e.ctrlKey) return;
    heldAnchor = null;
    const now = performance.now();
    if (now - lastWheel > 180) { wheelDistance = 0; turnedThisGesture = false; }
    lastWheel = now;
    if (!paged) {
      const atEdge = e.deltaY < 0 ? viewport.scrollTop <= 1
        : viewport.scrollTop + viewport.clientHeight >= viewport.scrollHeight - 1;
      // Let a gesture that started inside the page finish scrolling there.
      if (!atEdge || !e.deltaY) { turnedThisGesture = true; return; }
    }
    e.preventDefault();
    if (turnedThisGesture) return;
    const delta = paged && Math.abs(e.deltaX) > Math.abs(e.deltaY) ? e.deltaX : e.deltaY;
    wheelDistance += e.deltaMode === 1 ? delta * 16 : delta;
    if (Math.abs(wheelDistance) >= 24) {
      turnedThisGesture = true;
      turn(Math.sign(wheelDistance));
    }
  }, { passive: false });

  document.addEventListener("keydown", e => {
    if (e.defaultPrevented) return;
    const target = e.target instanceof Element ? e.target : document.body;
    if (target.closest('input, textarea, [contenteditable="true"]')) return;
    if (e.key === "Escape") {
      if (!note.hidden) closeNote(true);
      else if (!menu.hidden) clearSelection();
      else post("shortcut", { name: "escape" });
      e.preventDefault();
      return;
    }
    const modifiers = Number(e.altKey) | (Number(e.ctrlKey) << 1) |
      (Number(e.shiftKey) << 2) | (Number(e.metaKey) << 3);
    if (!note.contains(target) && !menu.contains(target) &&
        !((e.code === "Space" || e.code === "Enter") && target.closest('button, [role="button"]'))) {
      const match = pageKeys.findIndex(key => key.code === e.code && key.modifiers === modifiers);
      if (match !== -1) {
        e.preventDefault();
        if (!e.repeat) turn(match === 0 ? -1 : 1);
        return;
      }
    }
    if (e.metaKey && !e.altKey && !e.shiftKey) {
      const name = { o: "open", Home: "home", f: "search", d: "toc", ",": "settings", t: "pin", b: "excerpts" }[e.key];
      if (name) { e.preventDefault(); post("shortcut", { name }); }
      return;
    }
    if (e.altKey && e.key === "ArrowLeft") {
      e.preventDefault(); post("shortcut", { name: "back" }); return;
    }
    if (e.altKey || e.metaKey || e.ctrlKey || e.shiftKey) return;
    if ((e.key === "Enter" || e.key === " ") && target.matches('sup[role="button"]')) {
      e.preventDefault(); openNote(e.target); return;
    }
    if (note.contains(e.target) || menu.contains(e.target)) return;
    const direction = { PageUp: -1, PageDown: 1, " ": 1 }[e.key];
    if (direction) { e.preventDefault(); turn(direction); }
    else if (e.key === "ArrowUp" || e.key === "ArrowDown") {
      const vertical = e.key === "ArrowUp" ? -1 : 1;
      e.preventDefault();
      if (paged) turn(vertical);
      else {
        heldAnchor = null;
        const edge = vertical < 0 ? viewport.scrollTop <= 1
          : viewport.scrollTop + viewport.clientHeight >= viewport.scrollHeight - 1;
        if (edge) turn(vertical);
        else viewport.scrollTop += vertical * parseFloat(getComputedStyle(body).lineHeight);
      }
    } else if (e.key === "Home" || e.key === "End") {
      e.preventDefault();
      heldAnchor = null;
      jump({ paragraph: 0, offset: 0, atEnd: e.key === "End" });
    }
  });

  window.reader = {
    receive(command) {
      switch (command.kind) {
        case "show": buildChapter(command); break;
        case "go": go(command); break;
        case "turn": turn(command.direction); break;
        case "pageKeys": pageKeys = [command.previous, command.next]; break;
        case "style": applyStyle(command.style); break;
      }
    }
  };
  post("ready");
})();
