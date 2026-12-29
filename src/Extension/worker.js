// Links Noteleaf on this PC to ChatGPT and Claude. The link starts with Chrome. A chat is touched only when the user sends something from Noteleaf, other tabs only when they take a screenshot there.
const HOST = 'com.noteleaf.link';
const SITES = { chatgpt: 'https://chatgpt.com', claude: 'https://claude.ai' };
let port = null, linkError = '', appOpen = false;
const pending = new Map();
// Each running request: its tab, whether the chat took it, and the request itself until then
const running = new Map();
// Answers that came while Noteleaf could not be reached
let unsent = [];
const wait = ms => new Promise(done => setTimeout(done, ms));

const siteOf = url => Object.keys(SITES).find(site => url && (url === SITES[site] || url.startsWith(SITES[site] + '/')));
const openTab = id => chrome.tabs.get(id).then(tab => tab, () => null);
const addressOf = tab => tab.url || tab.pendingUrl || '';

// The open tabs of a site, the one used last first
async function siteTabs(site) {
  return (await chrome.tabs.query({ url: SITES[site] + '/*' })).sort((a, b) => (b.lastAccessed || 0) - (a.lastAccessed || 0));
}

async function sameChat(url) {
  const key = chatKey(url);
  return (await siteTabs(siteOf(url))).find(tab => siteOf(addressOf(tab)) && chatKey(addressOf(tab)) === key);
}

// Pages with a message box. Settings, libraries and shared pages have none.
const canWrite = tab => /^\/(?:$|new$|c\/|g\/|chat\/|project\/)/.test(new URL(addressOf(tab)).pathname);

function post(message) {
  if (port) try { port.postMessage(message); return; } catch (error) { linkError = String(error.message || error); }
  if (message.type !== 'state') unsent.push(message);
}

// Tells Noteleaf which sites have a chat open, so it can pick the right Chrome profile.
let told = '';
async function announce(always) {
  const open = {};
  for (const site of Object.keys(SITES)) open[site] = (await siteTabs(site)).some(canWrite);
  if (!appOpen || !always && told === JSON.stringify(open)) return;
  told = JSON.stringify(open);
  post({ type: 'state', version: chrome.runtime.getManifest().version, ...open });
}

function connect() {
  if (port) return;
  linkError = '';
  const opened = port = chrome.runtime.connectNative(HOST);
  opened.onMessage.addListener(receive);
  opened.onDisconnect.addListener(() => {
    linkError = chrome.runtime.lastError ? chrome.runtime.lastError.message : 'The link closed.';
    if (port === opened) { port = null; appOpen = false; }
    pending.clear();
    // Without Noteleaf's link on this PC, asking once a minute is enough.
    if (!/not found|forbidden/i.test(linkError)) setTimeout(keepLinked, 3000);
  });
}

function keepLinked() { if (!port) connect(); }

// Without a chat linked to the section: the chat used last, or a new one.
async function anyTab(site) {
  const find = async () => (await siteTabs(site)).find(canWrite);
  return (await find() || await settled(find) || await openPage(SITES[site] + '/')).id;
}

async function receive(message) {
  if (message.type === 'app') {
    appOpen = message.open;
    if (!appOpen) { pending.clear(); return; }
    await announce(true);
    const late = unsent;
    unsent = [];
    late.forEach(post);
  } else if (message.type === 'update') {
    // Noteleaf wrote newer extension files. Chrome reads them again after a reload, tried once per version.
    if (message.version === chrome.runtime.getManifest().version || running.size) return;
    if ((await chrome.storage.local.get('updatedTo')).updatedTo === message.version) return;
    await chrome.storage.local.set({ updatedTo: message.version });
    chrome.runtime.reload();
  } else if (message.type === 'ask') {
    pending.set(message.id, { ...message, data: new Array(message.parts) });
  } else if (message.type === 'part') {
    const job = pending.get(message.id);
    if (!job) return;
    job.data[message.index] = message.data;
    if (message.index === job.parts - 1) {
      pending.delete(message.id);
      run({ ...job, data: job.data.join('') });
    }
  } else if (message.type === 'placed') {
    const shot = shots.get(message.id);
    if (!shot) return;
    shots.delete(message.id);
    say(shot.home, message.text);
  } else if (message.type === 'cancel') {
    pending.delete(message.id);
    if (running.has(message.id)) chrome.tabs.sendMessage(running.get(message.id).tabId, { type: 'cancel', id: message.id }).catch(() => {});
    if (running.has(message.id)) keepAwake(running.get(message.id).tabId, false);
    running.delete(message.id);
  }
}

// The part of an address that names one chat or project. The rest can change while the chat stays the same.
function chatKey(url) {
  const path = new URL(url).pathname.replace(/\/+$/, '');
  const chat = path.match(/\/(?:c|chat)\/([\w-]+)/);
  if (chat) return 'chat ' + chat[1].toLowerCase();
  const project = path.match(/\/g\/(g-p-[0-9a-z]+)/i) || path.match(/\/project\/([\w-]+)/);
  return project ? 'project ' + project[1].toLowerCase() : path.toLowerCase();
}

// While Chrome starts, last time's tabs come back one by one. Looking too early would open a chat twice.
let booted = 0;
async function settled(find) {
  for (let tab; Date.now() - booted < 5000; ) {
    await wait(250);
    if (tab = await find()) return tab;
  }
}

async function openPage(url) {
  const windows = await chrome.windows.getAll({ windowTypes: ['normal'] });
  if (!windows.length) return (await chrome.windows.create({ url })).tabs[0];
  const last = await chrome.windows.getLastFocused({ windowTypes: ['normal'] });
  return chrome.tabs.create({ url, windowId: last.id });
}

// One request looks at a time, so two of them cannot open the same chat twice.
let looking = Promise.resolve();
const findTab = job => looking = looking.catch(() => {}).then(() => job.link ? linkedTab(job.link) : anyTab(job.site));

// The tab a linked chat was opened in, by number until Chrome closes
const readUsed = async () => (await chrome.storage.session.get('used')).used || {};
// The chat that writing in a project started, by address
const readBorn = async () => (await chrome.storage.local.get('born')).born || {};

// Finds the linked chat among the open tabs. A new tab opens only when it is in none of them.
async function linkedTab(link) {
  const site = siteOf(link), key = chatKey(link), project = key.startsWith('project ') ? key.slice(8) : '';
  const find = async () => {
    const same = await sameChat(link);
    if (same || !project) return same;
    // Writing in a project starts a chat with its own address. ChatGPT keeps the project in it, Claude does not.
    if (site === 'chatgpt') return (await siteTabs(site)).find(tab => new URL(addressOf(tab)).pathname.toLowerCase().includes('/g/' + project));
    const before = (await readUsed())[key], tab = before === undefined ? null : await openTab(before);
    if (tab && siteOf(addressOf(tab)) === site) return tab;
    const born = (await readBorn())[key];
    return born && siteOf(born) === site ? sameChat(born) : undefined;
  };
  let tab = await find() || await settled(find);
  if (!tab) {
    // The tab opened for this chat earlier can stand on the start page, for example after signing in.
    const before = (await readUsed())[key], old = before === undefined ? null : await openTab(before);
    if (old && siteOf(addressOf(old)) === site && /^\/(?:new)?$/.test(new URL(addressOf(old)).pathname)) tab = await chrome.tabs.update(old.id, { url: link }) || old;
    else tab = await openPage(link);
  }
  await chrome.storage.session.set({ used: { ...await readUsed(), [key]: tab.id } });
  return tab.id;
}

// Remembers the chat a Claude project turned into, for the next start of Chrome.
async function rememberBorn(tab) {
  if (siteOf(tab.url) !== 'claude' || !chatKey(tab.url).startsWith('chat ')) return;
  const used = await readUsed(), key = Object.keys(used).find(name => name.startsWith('project ') && used[name] === tab.id);
  if (key) await chrome.storage.local.set({ born: { ...await readBorn(), [key]: tab.url } });
}

async function ready(tabId, site) {
  let fresh = false;
  for (const end = Date.now() + 30000; ; await wait(250)) {
    const tab = await chrome.tabs.get(tabId);
    if (tab.status === 'complete' && siteOf(tab.url) === site) {
      // A page that just loaded needs a moment before its message box works.
      if (fresh) await wait(2500);
      return tab;
    }
    fresh = true;
    if (Date.now() > end) throw new Error('The chat did not open. Check your connection and sign in.');
  }
}

async function run(job) {
  const fail = text => { running.delete(job.id); post({ type: 'status', id: job.id, state: 'error', text }); };
  try {
    if (job.link && siteOf(job.link) !== job.site) return fail('The chat link is not a ' + job.site + ' address.');
    const tabId = await findTab(job);
    running.set(job.id, { tabId, job, sent: false, again: 0, busy: true });
    await deliver(job, tabId);
  } catch (error) { fail(String(error.message || error)); }
}

// Runs inside the chat page. Chrome stops drawing a page that is covered or in a background tab, and ChatGPT then stops showing its answer.
// During a request, drawing goes on by timer and the page is told it is visible. Everything is put back afterwards.
function awake(on) {
  const key = Symbol.for('noteleaf.awake');
  if (!on) { if (window[key]) window[key](); return; }
  if (window[key]) return;
  const frame = window.requestAnimationFrame, cancel = window.cancelAnimationFrame, waiting = new Map();
  window.requestAnimationFrame = callback => {
    const run = time => {
      if (!waiting.has(id)) return;
      clearTimeout(waiting.get(id));
      waiting.delete(id);
      cancel.call(window, id);
      callback(time);
    };
    const id = frame.call(window, run);
    waiting.set(id, setTimeout(() => run(performance.now()), 250));
    return id;
  };
  window.cancelAnimationFrame = id => {
    clearTimeout(waiting.get(id));
    waiting.delete(id);
    cancel.call(window, id);
  };
  Object.defineProperty(document, 'hidden', { configurable: true, get: () => false });
  Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => 'visible' });
  document.dispatchEvent(new Event('visibilitychange', { bubbles: true }));
  const hold = event => event.stopImmediatePropagation();
  window.addEventListener('visibilitychange', hold, true);
  window[key] = () => {
    window.removeEventListener('visibilitychange', hold, true);
    window.requestAnimationFrame = frame;
    window.cancelAnimationFrame = cancel;
    delete document.hidden;
    delete document.visibilityState;
    delete window[key];
    document.dispatchEvent(new Event('visibilitychange', { bubbles: true }));
  };
}
const keepAwake = (tabId, on) => chrome.scripting.executeScript({ target: { tabId }, world: 'MAIN', func: awake, args: [on] }).catch(() => {});

async function deliver(job, tabId) {
  const entry = running.get(job.id);
  if (entry) entry.busy = true;
  await chrome.tabs.update(tabId, { active: true });
  const tab = await ready(tabId, job.site);
  if (!running.has(job.id)) return;
  // A minimized window does not draw the page, so it is opened even when the answer comes back by itself.
  const shown = await chrome.windows.get(tab.windowId);
  if (job.show) await chrome.windows.update(tab.windowId, { focused: true });
  else if (shown.state === 'minimized') await chrome.windows.update(tab.windowId, { state: 'normal', focused: false });
  // A page that does not answer has no working script: it is new, or the extension was updated since.
  if (!await chrome.tabs.sendMessage(tabId, { type: 'ping' }).catch(() => null)) await chrome.scripting.executeScript({ target: { tabId }, files: ['page.js'] });
  if (job.kind === 'clear') await keepAwake(tabId, true);
  await chrome.tabs.sendMessage(tabId, job);
  if (entry) entry.busy = false;
}

// A page that reloads forgets its request. It gets the request again unless the message was already sent.
async function recover(tabId) {
  for (const [id, entry] of running) {
    if (entry.tabId !== tabId || entry.checking || entry.busy) continue;
    entry.checking = true;
    const lost = text => { running.delete(id); post({ type: 'status', id, state: 'error', text }); };
    try {
      await wait(1000);
      const answer = await chrome.tabs.sendMessage(tabId, { type: 'ping', id }).catch(() => null);
      if (!running.has(id) || answer && answer.busy) continue;
      if (entry.sent) lost('The chat page was reloaded while waiting. The answer is in the chat.');
      else if (entry.again++ >= 2) lost('The chat page keeps reloading. Open the tab to see why.');
      else await deliver(entry.job, tabId);
    } catch (error) { lost(String(error.message || error)); }
    finally { entry.checking = false; }
  }
}

const toBase64 = async blob => {
  const bytes = new Uint8Array(await blob.arrayBuffer());
  let text = '';
  for (let i = 0; i < bytes.length; i += 0x8000) text += String.fromCharCode(...bytes.subarray(i, i + 0x8000));
  return btoa(text);
};

// ---- Screenshots ----

// Each screenshot: the tab it was started in, the tab where the box is drawn, and the picture for the extension's own page
const shots = new Map();
const notFound = 'Noteleaf was not found. In Noteleaf, open Settings, ChatGPT and Claude, and turn on the Chrome link.';
const inPage = (tabId, func, args) => chrome.scripting.executeScript({ target: { tabId }, func, args });

// A short message on the page. Where Chrome allows no scripts, the icon shows it.
async function say(tabId, text) {
  try {
    await chrome.scripting.executeScript({ target: { tabId }, files: ['shot.js'] });
    await inPage(tabId, words => globalThis.noteleafShot.say(words), [text]);
  } catch (error) {
    await chrome.action.setTitle({ tabId, title: text }).catch(() => {});
    await chrome.action.setBadgeText({ tabId, text: '…' }).catch(() => {});
    setTimeout(() => {
      chrome.action.setBadgeText({ tabId, text: '' }).catch(() => {});
      chrome.action.setTitle({ tabId, title: 'Noteleaf' }).catch(() => {});
    }, 5000);
  }
}

// Returns what went wrong, or nothing.
async function capture(tab) {
  if ([...shots.values()].some(shot => !shot.sent && (shot.home === tab.id || shot.tabId === tab.id))) return;
  connect();
  for (let i = 0; i < 30 && !appOpen; i++) await wait(100);
  if (!appOpen) return port ? 'Open Noteleaf first, then take the screenshot.' : notFound;
  let image;
  for (let tries = 0; !image; tries++) {
    try { image = await chrome.tabs.captureVisibleTab(tab.windowId, { format: 'png' }); }
    catch (error) {
      // Chrome allows two pictures a second.
      if (tries > 2 || !/MAX_CAPTURE/.test(error.message)) return 'Chrome does not allow a screenshot here.';
      await wait(600);
    }
  }
  const id = crypto.randomUUID(), shot = { home: tab.id, tabId: tab.id, image, sent: false };
  shots.set(id, shot);
  try {
    const zoom = await chrome.tabs.getZoom(tab.id);
    await chrome.scripting.executeScript({ target: { tabId: tab.id }, files: ['shot.js'] });
    await inPage(tab.id, (...all) => { globalThis.noteleafShot.start(...all); }, [id, image, zoom]);
    shot.image = null;
  } catch (error) {
    // Chrome's own pages and its store allow no scripts, so the box is drawn in a tab of the extension.
    shot.tabId = -1;
    const page = await chrome.tabs.create({ url: 'shot.html', windowId: tab.windowId, index: tab.index + 1 });
    shot.tabId = page.id;
  }
}

async function takeShot(message, tabId) {
  const shot = shots.get(message.id);
  if (!shot || shot.sent || shot.tabId !== tabId) return { problem: 'That screenshot is no longer open. Take it again.' };
  shot.sent = true;
  if (shot.tabId !== shot.home) {
    await chrome.tabs.update(shot.home, { active: true }).catch(() => {});
    chrome.tabs.remove(shot.tabId).catch(() => {});
  }
  if (message.cancelled) { shots.delete(message.id); return {}; }
  if (!port || !appOpen) {
    shots.delete(message.id);
    say(shot.home, 'Noteleaf was closed. Open it and take the screenshot again.');
    return {};
  }
  post({ type: 'shot', id: message.id, data: message.data, scale: message.scale });
  setTimeout(() => { if (shots.delete(message.id)) say(shot.home, 'Noteleaf did not answer. Check that the screenshot arrived.'); }, 15000);
  return {};
}

function dropShots(tabId) {
  for (const [id, shot] of shots) if (!shot.sent && shot.tabId === tabId) shots.delete(id);
}

chrome.commands.onCommand.addListener(async (command, tab) => {
  if (command !== 'screenshot') return;
  tab = tab || (await chrome.tabs.query({ active: true, lastFocusedWindow: true }))[0];
  if (!tab) return;
  const problem = await capture(tab);
  if (problem) say(tab.id, problem);
});

chrome.runtime.onMessage.addListener((message, sender, reply) => {
  if (sender.id !== chrome.runtime.id) return;
  if (message.type === 'shot') {
    if (sender.tab) { takeShot(message, sender.tab.id).then(reply); return true; }
    return;
  }
  if (message.type === 'shotpage') {
    // Only the extension's own page gets the whole picture.
    if (!sender.url || !sender.url.startsWith(chrome.runtime.getURL('shot.html'))) return;
    const found = [...shots].find(([, shot]) => shot.image && !shot.sent && (shot.tabId === -1 || shot.tabId === sender.tab.id));
    if (found) found[1].tabId = sender.tab.id;
    reply(found ? { id: found[0], image: found[1].image } : null);
    return;
  }
  if (message.type === 'status' || message.type === 'image') {
    // Only the tab that got the request may answer it.
    if (!sender.tab || !running.has(message.id) || running.get(message.id).tabId !== sender.tab.id) return;
    if (message.state === 'sent') Object.assign(running.get(message.id), { sent: true, job: null });
    post(message);
    if (message.type === 'image' || message.state === 'error' || message.state === 'filled' || message.state === 'done') {
      running.delete(message.id);
      keepAwake(sender.tab.id, false);
    }
    return;
  }
  if (message.type === 'show') {
    // Chrome slows down a page nobody can see. If sending hangs there, the window comes forward.
    if (sender.tab) chrome.windows.update(sender.tab.windowId, { focused: true }).catch(() => {});
    return;
  }
  if (message.type === 'fetch') {
    // Some finished pictures sit on ChatGPT's file server, which the page itself may not read.
    const url = new URL(message.url);
    if (url.protocol !== 'https:' || !/(^|\.)(chatgpt\.com|oaiusercontent\.com)$/.test(url.hostname)) { reply({ error: 'Unknown address' }); return; }
    fetch(url, { credentials: 'include' }).then(async answer => {
      if (!answer.ok) throw new Error('Download failed (' + answer.status + ')');
      const blob = await answer.blob();
      reply({ mime: blob.type, data: await toBase64(blob) });
    }).catch(error => reply({ error: String(error.message || error) }));
    return true;
  }
  if (sender.tab) return;
  if (message.type === 'popup') {
    chrome.tabs.query({ active: true, currentWindow: true }).then(([tab]) => {
      keepLinked();
      reply({ site: tab && siteOf(tab.url), linked: !!port, appOpen, linkError });
    });
    return true;
  }
  if (message.type === 'capture') {
    chrome.tabs.query({ active: true, currentWindow: true }).then(async ([tab]) => reply({ problem: await capture(tab) }));
    return true;
  }
});

chrome.tabs.onRemoved.addListener(tabId => {
  dropShots(tabId);
  for (const [id, entry] of running) if (entry.tabId === tabId) { running.delete(id); post({ type: 'status', id, state: 'error', text: 'The chat tab was closed.' }); }
  announce();
});
chrome.tabs.onUpdated.addListener(async (tabId, news, tab) => {
  if (news.status === 'complete') recover(tabId);
  // Leaving the page takes the box away. The extension's own page is loading for the first time.
  if (news.status === 'loading' && [...shots.values()].some(shot => shot.home === tabId)) dropShots(tabId);
  if (news.url) await rememberBorn(tab);
  if (news.url || news.status === 'complete') await announce();
});

chrome.runtime.onStartup.addListener(() => { booted = Date.now(); });
chrome.runtime.onInstalled.addListener(async () => {
  // Older versions marked one tab and remembered it.
  chrome.storage.local.remove(['chats', 'linked']).catch(() => {});
  for (const site of Object.keys(SITES)) for (const tab of await siteTabs(site)) chrome.action.setBadgeText({ tabId: tab.id, text: '' }).catch(() => {});
});
chrome.alarms.create('link', { periodInMinutes: 1 });
chrome.alarms.onAlarm.addListener(keepLinked);
keepLinked();
