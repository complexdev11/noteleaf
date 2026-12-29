// Lets the user drag a box over a still picture of the page. Runs only after the user asked for a screenshot in that tab.
(() => {
  const make = (tag, css, text) => {
    const part = document.createElement(tag);
    part.style.cssText = 'all:initial;' + css;
    if (text) part.textContent = text;
    return part;
  };
  const NOTE = 'position:fixed;left:50%;top:20px;transform:translateX(-50%);max-width:80vw;padding:9px 15px;border-radius:9px;background:#22262b;color:#fff;font:600 13px/1.4 "Segoe UI",sans-serif;box-shadow:0 4px 18px rgba(0,0,0,.35);pointer-events:none;';
  const send = message => chrome.runtime.sendMessage(message);
  let close = null, noteTimer = 0, note = null;

  function say(text) {
    clearTimeout(noteTimer);
    if (note) note.remove();
    note = make('div', NOTE + 'z-index:2147483647;', text);
    note.setAttribute('role', 'status');
    document.documentElement.append(note);
    noteTimer = setTimeout(() => note.remove(), 3200);
  }

  async function start(id, image, zoom) {
    if (close) close();
    const bytes = Uint8Array.from(atob(image.slice(image.indexOf(',') + 1)), one => one.charCodeAt(0));
    const picture = await createImageBitmap(new Blob([bytes], { type: 'image/png' }));
    const fit = Math.min(innerWidth / picture.width, innerHeight / picture.height);
    const width = picture.width * fit, height = picture.height * fit;

    // A dialog stands above everything else on the page, also above its own dialogs.
    const dialog = make('dialog', 'position:fixed;inset:0;display:block;width:100vw;height:100vh;max-width:none;max-height:none;margin:0;padding:0;border:0;overflow:hidden;background:#111;cursor:crosshair;touch-action:none;user-select:none;outline:none;');
    dialog.setAttribute('aria-label', 'Screenshot to Noteleaf');
    const still = make('canvas', `position:absolute;left:0;top:0;width:${width}px;height:${height}px;cursor:crosshair;`);
    still.width = picture.width;
    still.height = picture.height;
    still.getContext('2d').drawImage(picture, 0, 0);
    const shade = make('div', 'position:absolute;inset:0;background:rgba(0,0,0,.38);cursor:crosshair;');
    const box = make('div', 'position:absolute;display:none;box-sizing:border-box;outline:2px solid #fff;box-shadow:0 0 0 3px #2f6b5a,0 0 0 9999px rgba(0,0,0,.38);cursor:crosshair;');
    const size = make('div', 'position:absolute;display:none;padding:3px 8px;border-radius:6px;background:#22262b;color:#fff;font:600 12px/1.4 "Segoe UI",sans-serif;white-space:nowrap;');
    const hint = make('div', NOTE, 'Drag over what you want. Enter takes the whole view, Esc cancels.');
    dialog.append(still, shade, box, size, hint);
    document.documentElement.append(dialog);
    dialog.showModal();
    dialog.focus();

    let from = null, area = null, done = false;
    const end = () => {
      done = true;
      close = null;
      removeEventListener('keydown', key, true);
      dialog.close();
      dialog.remove();
      picture.close();
    };
    const cancel = () => { if (done) return; end(); send({ type: 'shot', id, cancelled: true }).catch(() => {}); };
    close = cancel;
    const finish = async rect => {
      if (done) return;
      const x = Math.round(rect.x / fit), y = Math.round(rect.y / fit);
      const cut = document.createElement('canvas');
      cut.width = Math.max(1, Math.min(picture.width - x, Math.round(rect.width / fit)));
      cut.height = Math.max(1, Math.min(picture.height - y, Math.round(rect.height / fit)));
      cut.getContext('2d').drawImage(picture, -x, -y);
      end();
      try {
        const data = cut.toDataURL('image/png');
        // How many picture dots make one point on the screen, without the zoom of the page
        const answer = await send({ type: 'shot', id, data: data.slice(data.indexOf(',') + 1), scale: devicePixelRatio / zoom });
        if (answer && answer.problem) say(answer.problem);
      } catch (error) { say('The extension was updated. Reload this page and try again.'); }
    };
    function key(event) {
      event.stopImmediatePropagation();
      event.preventDefault();
      if (event.key === 'Escape') cancel();
      else if (event.key === 'Enter') finish({ x: 0, y: 0, width, height });
    }
    const place = event => ({ x: Math.max(0, Math.min(width, event.clientX)), y: Math.max(0, Math.min(height, event.clientY)) });
    addEventListener('keydown', key, true);
    dialog.addEventListener('cancel', event => { event.preventDefault(); cancel(); });
    dialog.addEventListener('wheel', event => event.preventDefault(), { passive: false });
    dialog.addEventListener('contextmenu', event => { event.preventDefault(); cancel(); });
    dialog.addEventListener('pointerdown', event => {
      if (event.button !== 0 || !event.isPrimary) return;
      event.preventDefault();
      from = place(event);
      dialog.setPointerCapture(event.pointerId);
    });
    dialog.addEventListener('pointermove', event => {
      if (!from) return;
      const to = place(event);
      area = { x: Math.min(from.x, to.x), y: Math.min(from.y, to.y), width: Math.abs(to.x - from.x), height: Math.abs(to.y - from.y) };
      hint.style.display = shade.style.display = 'none';
      box.style.display = size.style.display = 'block';
      Object.assign(box.style, { left: area.x + 'px', top: area.y + 'px', width: area.width + 'px', height: area.height + 'px' });
      size.textContent = Math.round(area.width) + ' × ' + Math.round(area.height);
      size.style.left = Math.min(area.x, width - 90) + 'px';
      size.style.top = (area.y + area.height + 34 < height ? area.y + area.height + 9 : Math.max(4, area.y + area.height - 32)) + 'px';
    });
    dialog.addEventListener('pointerup', () => {
      if (!from) return;
      from = null;
      if (area && area.width >= 6 && area.height >= 6) { finish(area); return; }
      // A click without a drag starts over.
      area = null;
      hint.style.display = shade.style.display = 'block';
      box.style.display = size.style.display = 'none';
    });
    dialog.addEventListener('pointercancel', () => { from = null; });
  }

  globalThis.noteleafShot = { start, say };
  // In the extension's own page, used where Chrome allows no scripts.
  if (location.protocol === 'chrome-extension:') send({ type: 'shotpage' }).then(shot => shot ? start(shot.id, shot.image, 1) : window.close());
})();
