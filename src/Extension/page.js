// Put into a chat tab when Noteleaf sends a request, and acts only then.
(() => {
  const wait = ms => new Promise(done => setTimeout(done, ms));
  const shown = element => { const box = element.getBoundingClientRect(); return box.width > 0 && box.height > 0 && getComputedStyle(element).visibility !== 'hidden'; };
  const plain = text => (text || '').replace(/[\s\u200b\ufeff]+/g, '');
  let active = null;
  // What an earlier request left unsent in the message box
  let leftover = null;

  const report = (job, state, text) => { if (!job.cancelled) chrome.runtime.sendMessage({ type: 'status', id: job.id, state, text }); };

  async function until(job, test, limit, problem) {
    for (const end = Date.now() + limit; ; await wait(200)) {
      if (job.cancelled) throw new Error('cancelled');
      const found = test();
      if (found) return found;
      if (Date.now() > end) throw new Error(problem);
    }
  }

  function findBox() {
    const boxes = [...document.querySelectorAll('#prompt-textarea, main [contenteditable="true"], form textarea, form [contenteditable="true"], [contenteditable="true"][role="textbox"]')];
    return boxes.reverse().find(shown);
  }
  const written = box => box.value !== undefined ? box.value : box.innerText;
  const composer = box => box.closest('form') || box.closest('fieldset') || box.parentElement.parentElement.parentElement;
  const button = (box, test) => [...composer(box).querySelectorAll('button')].filter(shown).find(test);
  const label = item => item.getAttribute('aria-label') || '';
  const stopButton = box => button(box, item => item.dataset.testid === 'stop-button' || /^stop\b(?!.*(voice|dictat|record))/i.test(label(item)) ||
    item.dataset.stopLabel && item.dataset.stopLabel === label(item));
  // Late means nothing worked for a while, so a button that only looks disabled is tried as well.
  const sendButton = (box, late) => button(box, item => !item.disabled && (late || item.getAttribute('aria-disabled') !== 'true') && !/^stop\b/i.test(label(item)) &&
    (item.dataset.testid === 'send-button' || item.id === 'composer-submit-button' || 'composerSubmit' in item.dataset || /^send\b/i.test(label(item))));

  // ChatGPT's web search switch also says remove
  const removes = item => /remove|delete/i.test(label(item)) && !/search/i.test(label(item));
  // An attached picture adds a preview and a remove button to the message box.
  const attachments = box => composer(box).querySelectorAll('img, [style*="blob:"], [style*="url("]').length +
    [...composer(box).querySelectorAll('button')].filter(removes).length;

  async function attach(job, box) {
    const bytes = Uint8Array.from(atob(job.data), letter => letter.charCodeAt(0));
    const data = new DataTransfer();
    data.items.add(new File([bytes], job.mime === 'image/jpeg' ? 'noteleaf.jpg' : 'noteleaf.png', { type: job.mime }));
    const before = attachments(box);
    const added = async limit => { for (const end = Date.now() + limit; Date.now() < end; await wait(150)) if (attachments(findBox() || box) > before) return true; return false; };
    const near = [...composer(box).querySelectorAll('input[type=file]')];
    const input = (near.length ? near : [...document.querySelectorAll('input[type=file]')])
      .find(item => !item.disabled && !item.hasAttribute('capture') && (!item.accept || /image|png/i.test(item.accept)));
    if (input) {
      input.files = data.files;
      input.dispatchEvent(new Event('input', { bubbles: true }));
      input.dispatchEvent(new Event('change', { bubbles: true }));
      if (await added(8000)) return;
    }
    box.focus();
    box.dispatchEvent(new ClipboardEvent('paste', { bubbles: true, cancelable: true, clipboardData: data }));
    if (!await added(8000)) throw new Error('The picture could not be added to the chat. Check that you are signed in.');
  }

  function empty(box) {
    box.focus();
    if (box.select) box.select();
    else getSelection().selectAllChildren(box);
    document.execCommand('delete');
  }

  // Clears only what Noteleaf itself put there. The user's own unsent words stay.
  async function clearLeftover(job, box) {
    const text = plain(written(box));
    const ours = text ? text === plain(job.prompt) || leftover !== null && text === leftover : leftover === '';
    if (!ours) { if (text) throw new Error('The chat already has an unsent message. Send or clear it first.'); return; }
    if (text) empty(box);
    for (let i = 0; i < 5; i++) {
      const remove = button(findBox() || box, removes);
      if (!remove) break;
      remove.click();
      await wait(300);
    }
    leftover = null;
  }

  async function write(job, box) {
    box.focus();
    if (box.value !== undefined) document.execCommand('insertText', false, job.prompt);
    else job.prompt.split('\n').forEach((line, index) => {
      if (index) document.execCommand('insertLineBreak');
      if (line) document.execCommand('insertText', false, line);
    });
    const right = () => plain(written(findBox() || box)) === plain(job.prompt);
    await wait(250);
    if (!right()) {
      box = findBox() || box;
      empty(box);
      const text = new DataTransfer();
      text.setData('text/plain', job.prompt);
      box.dispatchEvent(new ClipboardEvent('paste', { bubbles: true, cancelable: true, clipboardData: text }));
      await wait(400);
    }
    if (!right()) throw new Error('Your prompt could not be written into the chat.');
  }

  // Every element that holds exactly this prompt, oldest first. The same prompt may be higher up in the chat already.
  function sameMessages(job) {
    const wanted = plain(job.prompt), box = findBox();
    const walker = document.createTreeWalker(document.querySelector('main') || document.body, NodeFilter.SHOW_ELEMENT);
    const found = [];
    for (let node = walker.nextNode(); node; node = walker.nextNode())
      if (!(box && (box.contains(node) || node.contains(box))) && node.textContent.length < wanted.length * 3 + 200 && plain(node.textContent) === wanted) found.push(node);
    return found;
  }

  // ---- The picture in the answer ----

  // Finished pictures are images or backgrounds. A canvas is the animation ChatGPT shows while it is still drawing.
  const outside = item => { const box = findBox(); return !(box && composer(box).contains(item)); };
  const sourceOf = item => item.tagName === 'IMG' ? item.currentSrc || item.src : item.tagName === 'CANVAS' ? 'canvas ' + item.width + 'x' + item.height : (item.style.backgroundImage.match(/url\("?(.*?)"?\)/) || ['', ''])[1];
  const allPictures = () => [...document.querySelectorAll('img, canvas, [style*="url("]')].filter(item => outside(item) && sourceOf(item));
  const large = item => {
    if (item.tagName === 'IMG') return item.complete && item.naturalWidth >= 200 && item.naturalHeight >= 200;
    const size = item.getBoundingClientRect();
    return size.width >= 150 && size.height >= 150;
  };
  const follows = (item, earlier) => !!(earlier.compareDocumentPosition(item) & Node.DOCUMENT_POSITION_FOLLOWING);

  // What was there before sending
  function snapshot() {
    const items = allPictures();
    return { sources: new Set(items.map(sourceOf)), items: new Set(items), large: items.filter(item => large(item) && item.closest('main')) };
  }

  // A chat that was just opened shows its older messages and pictures bit by bit. They must be known before sending.
  async function settle(job) {
    if (performance.now() > 20000 || /^\/(?:new)?$/.test(location.pathname)) return;
    const begin = Date.now();
    let last = '', since = begin;
    for (; Date.now() - begin < 12000; await wait(250)) {
      if (job.cancelled) throw new Error('cancelled');
      const items = allPictures();
      const now = [(document.querySelector('main') || document.body).textContent.length, items.length, items.filter(item => item.complete === false && item.loading !== 'lazy').length].join();
      if (now !== last) { last = now; since = Date.now(); }
      // An open chat has messages. An empty one is still loading.
      else if (Date.now() - since > (items.some(item => large(item) && item.closest('main')) ? 2000 : 5000)) return;
    }
  }

  // A small gray version, to tell whether two pictures show the same thing
  // Both are first brought to the same middle size, then averaged in squares, so a smaller copy gives the same values.
  const GRID = 40, STEP = 10;
  async function sketch(blob) {
    const bitmap = await createImageBitmap(blob), side = GRID * STEP;
    let from = bitmap, width = bitmap.width, height = bitmap.height;
    // Halving in turns keeps thin lines, which one big step would drop.
    for (let last = false; !last;) {
      last = width <= side * 2 && height <= side * 2;
      width = last ? side : Math.max(side, Math.round(width / 2));
      height = last ? side : Math.max(side, Math.round(height / 2));
      const next = new OffscreenCanvas(width, height), draw = next.getContext('2d');
      draw.fillStyle = '#fff';
      draw.fillRect(0, 0, width, height);
      draw.imageSmoothingQuality = 'high';
      draw.drawImage(from, 0, 0, width, height);
      from = next;
    }
    const dots = from.getContext('2d').getImageData(0, 0, side, side).data, gray = new Array(GRID * GRID).fill(0);
    for (let y = 0; y < side; y++)
      for (let x = 0; x < side; x++) {
        const i = (y * side + x) * 4;
        gray[Math.floor(y / STEP) * GRID + Math.floor(x / STEP)] += (dots[i] * .3 + dots[i + 1] * .59 + dots[i + 2] * .11) / (STEP * STEP);
      }
    return { ratio: bitmap.width / bitmap.height, gray };
  }
  // The user's own picture comes back smaller or compressed, but no part of it changes much.
  const changed = (one, two) => one.gray.filter((value, i) => Math.abs(value - two.gray[i]) > 12).length;
  const alike = (one, two) => Math.abs(one.ratio / two.ratio - 1) < .02 && changed(one, two) < 4;

  // One even color from edge to edge
  const blank = one => Math.max(...one.gray) - Math.min(...one.gray) < 12;

  async function readPicture(item, source) {
    if (item.tagName !== 'CANVAS') {
      try {
        const answer = await fetch(source, { credentials: source.startsWith(location.origin) ? 'include' : 'omit' });
        if (answer.ok) return await answer.blob();
      } catch (error) { }
      if (/^https:/.test(source)) {
        const answer = await chrome.runtime.sendMessage({ type: 'fetch', url: source });
        if (answer && answer.data) return (await fetch('data:' + answer.mime + ';base64,' + answer.data)).blob();
      }
    }
    // The address may be used up while the picture is still on the page.
    const width = item.naturalWidth || item.width, height = item.naturalHeight || item.height;
    const surface = new OffscreenCanvas(width, height);
    surface.getContext('2d').drawImage(item, 0, 0);
    return surface.convertToBlob({ type: 'image/png' });
  }

  // New pictures that are not the one the user sent, oldest first
  async function newPictures(job, before, own) {
    const fresh = allPictures().filter(item => !before.items.has(item) && !before.sources.has(sourceOf(item)));
    // Chrome puts off loading pictures that are out of sight.
    for (const item of fresh) if (item.tagName === 'IMG' && !item.complete && item.loading === 'lazy') item.loading = 'eager';
    const drawing = fresh.some(item => item.tagName === 'CANVAS' && large(item));
    const kept = before.large.filter(item => item.isConnected), found = [], repeats = [], redrawn = [];
    // ChatGPT may draw its older pictures again as new ones. Each one that is gone accounts for one that looks the same.
    const gone = before.looks.filter(look => !look.item.isConnected);
    for (const item of fresh) {
      // Older pictures that were drawn again stand above ones that were already there, or above the user's message.
      if (item.tagName === 'CANVAS' || !large(item) || kept.some(old => !follows(item, old)) || own && own.isConnected && !follows(item, own)) continue;
      const source = sourceOf(item);
      if (!job.known.has(source)) {
        let verdict = 'unread', seen = null;
        try {
          seen = await sketch(await readPicture(item, source));
          verdict = blank(seen) && !blank(job.sketch) ? 'empty' : alike(job.sketch, seen) ? 'sent' : 'new';
        } catch (error) { }
        job.known.set(source, verdict);
        job.seen.set(source, seen);
      }
      const verdict = job.known.get(source), seen = job.seen.get(source);
      if (verdict === 'empty') continue;
      const old = seen ? gone.findIndex(look => alike(look.seen, seen)) : -1;
      if (old >= 0) gone.splice(old, 1);
      (old >= 0 ? redrawn : verdict === 'sent' ? repeats : found).push({ item, source });
    }
    return { found, repeats, redrawn, drawing };
  }

  // Describes what was on the page for the log in Noteleaf: kinds and sizes only, no text and no addresses.
  function describe(job, before, own, seconds) {
    const box = findBox(), all = allPictures();
    const seen = all.filter(item => !before.items.has(item)).slice(-12).map(item => {
      const size = item.getBoundingClientRect(), source = sourceOf(item);
      return [item.tagName.toLowerCase(), (item.naturalWidth || item.width || 0) + 'x' + (item.naturalHeight || item.height || 0), 'shown ' + Math.round(size.width) + 'x' + Math.round(size.height),
        item.complete === false ? 'loading' : '', before.sources.has(source) ? 'old' : '', job.known.get(source) || 'skipped', (source.match(/^\w+:/) || [''])[0]].filter(Boolean).join(' ');
    });
    return [seconds + 's', document.hidden ? 'hidden' : 'visible', 'own ' + (own ? own.isConnected ? 'found' : 'gone' : 'none'), box && stopButton(box) ? 'working' : 'idle',
      'frames ' + document.querySelectorAll('iframe').length, 'before ' + before.large.filter(item => item.isConnected).length + '/' + before.large.length, 'all ' + all.length, 'new: ' + seen.join(', ')].join(' | ');
  }

  async function answerPicture(job, before, older) {
    const begin = Date.now();
    let own = null, candidate = '', since = begin, idle = 0, last = begin, asked = false;
    const log = state => report(job, state, describe(job, before, own, Math.round((Date.now() - begin) / 1000)));
    for (; ; await wait(500)) {
      if (job.cancelled) throw new Error('cancelled');
      const now = Date.now(), box = findBox(), stopping = box && stopButton(box);
      if (plain(job.prompt) && !(own && own.isConnected)) own = sameMessages(job).filter(item => !older.has(item)).pop();
      const { found, repeats, redrawn, drawing } = await newPictures(job, before, own);
      const working = stopping || drawing;
      // ChatGPT may return the picture unchanged. Then it is there twice.
      let made = found.pop() || (idle > 45000 && repeats.length > 1 ? repeats.pop() : null);
      // A new result can look like an older one that is gone. It stands below the picture the user just sent.
      const again = !made && idle > 45000 && repeats.length && redrawn.length && follows(redrawn[redrawn.length - 1].item, repeats[repeats.length - 1].item) ? redrawn.pop() : null;
      made = made || again;
      const source = made ? made.source : '';
      if (source !== candidate || drawing) { candidate = source; since = now; }
      // ChatGPT shows rough versions first. The picture counts once nothing has changed for a while.
      // The stop button of a covered page can be out of date, so there it holds the picture back only for a while.
      if (candidate && now - since > (!working ? 7000 : document.hidden ? 45000 : 90000)) { log('log'); return made; }
      if (working || found.length) idle = 0;
      else idle += Math.min(now - last, 60000);
      last = now;
      // Chrome pauses a covered page, so its answer may show only once the user looks at it.
      if (document.hidden) {
        if (idle > 150000 && !asked) { asked = true; log('look'); }
        idle = Math.min(idle, 160000);
      } else if (idle > 180000) {
        log('log');
        throw new Error('ChatGPT answered without a picture. Open the tab to read its answer.');
      }
      if (now - begin > 15 * 60000) { log('log'); throw new Error('ChatGPT took too long.'); }
    }
  }

  // Presses Send until the message has really left the box. A box that is only being redrawn does not count.
  async function send(job, box, bare) {
    const begin = Date.now();
    let pressed = 0, tries = 0, gone = 0, asked = false;
    await until(job, () => {
      const now = Date.now();
      box = findBox();
      if (!box) { gone = 0; return false; }
      if (pressed && stopButton(box)) return true;
      if (plain(job.prompt) ? !plain(written(box)) : attachments(box) <= bare) {
        gone = gone || now;
        return now - gone > (pressed ? 600 : 3000);
      }
      gone = 0;
      if (document.hidden && !asked && now - begin > 6000) { asked = true; chrome.runtime.sendMessage({ type: 'show' }); }
      if (now - pressed < 2500) return false;
      const press = sendButton(box, now - begin > 12000);
      if (press && tries % 3 !== 2) press.click();
      else if (press || now - begin > 12000) {
        box.focus();
        box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', code: 'Enter', keyCode: 13, which: 13, bubbles: true, cancelable: true }));
      } else return false;
      pressed = now;
      tries++;
      return false;
    }, 90000, 'The message is in the chat but could not be sent. Press Send there.');
  }

  const readBlob = blob => new Promise((done, fail) => {
    const reader = new FileReader();
    reader.onload = () => done(reader.result.slice(reader.result.indexOf(',') + 1));
    reader.onerror = () => fail(new Error('The picture could not be read.'));
    reader.readAsDataURL(blob);
  });

  async function download(made) {
    let blob;
    try { blob = await readPicture(made.item, made.source); }
    catch (error) { throw new Error('The picture could not be downloaded. ' + (error.message || '')); }
    // Windows may not open newer formats, so those are turned into PNG here.
    if (blob.type !== 'image/png' && blob.type !== 'image/jpeg') {
      const bitmap = await createImageBitmap(blob);
      const surface = new OffscreenCanvas(bitmap.width, bitmap.height);
      surface.getContext('2d').drawImage(bitmap, 0, 0);
      blob = await surface.convertToBlob({ type: 'image/png' });
    }
    return readBlob(blob);
  }

  async function run(job) {
    if (active && active.id === job.id) return;
    if (active) { report(job, 'error', 'The last request is still running.'); return; }
    active = job;
    try {
      let box = await until(job, findBox, 20000, 'No message box was found. Sign in and open a chat.');
      await until(job, () => (box = findBox()) && !stopButton(box), 240000, 'The chat is still answering. Try again when it is done.');
      await clearLeftover(job, box);
      box = findBox() || box;
      if (job.kind === 'clear') { await settle(job); box = findBox() || box; }
      const before = snapshot();
      job.known = new Map();
      job.seen = new Map();
      before.looks = job.kind !== 'clear' ? [] : (await Promise.all(before.large.slice(-12).map(async item => {
        try { return { item, seen: await sketch(await readPicture(item, sourceOf(item))) }; } catch (error) { return null; }
      }))).filter(Boolean);
      job.sketch = await sketch(await (await fetch('data:' + job.mime + ';base64,' + job.data)).blob());
      const older = new Set(plain(job.prompt) ? sameMessages(job) : []);
      const bare = attachments(box);
      leftover = '';
      await attach(job, box);
      box = findBox() || box;
      if (plain(job.prompt)) { leftover = plain(job.prompt); await write(job, box); }
      if (!job.send) { report(job, 'filled'); return; }
      await send(job, box, bare);
      leftover = null;
      report(job, 'sent');
      if (job.kind !== 'clear') { report(job, 'done'); return; }
      const data = await download(await answerPicture(job, before, older));
      if (!job.cancelled) chrome.runtime.sendMessage({ type: 'image', id: job.id, data });
    } catch (error) { report(job, 'error', String(error.message || error)); }
    finally { active = null; }
  }

  chrome.runtime.onMessage.addListener((message, sender, reply) => {
    if (sender.id !== chrome.runtime.id) return;
    if (message.type === 'ping') { reply({ busy: !!active && active.id === message.id }); return; }
    if (message.type === 'ask') run(message);
    else if (message.type === 'cancel' && active && active.id === message.id) active.cancelled = true;
  });
})();
