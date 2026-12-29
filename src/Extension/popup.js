const title = document.getElementById('title'), detail = document.getElementById('detail');
const names = { chatgpt: 'ChatGPT', claude: 'Claude' };

async function draw() {
  const state = await chrome.runtime.sendMessage({ type: 'popup' });
  title.textContent = state.appOpen ? 'Ready' : state.linked ? 'Noteleaf is closed' : 'Noteleaf was not found';
  detail.textContent = !state.linked ? 'In Noteleaf, open Settings, ChatGPT and Claude, and turn on the Chrome link.'
    : !state.appOpen ? 'It links by itself when you open it.'
    : state.site ? 'A section without its own chat uses the ' + names[state.site] + ' chat you had open last, such as this one.'
    : 'ChatGPT and Claude are linked. There is nothing to turn on.';
}

const shot = document.getElementById('shot'), shotNote = document.getElementById('shotnote');
chrome.commands.getAll().then(all => {
  const key = (all.find(item => item.name === 'screenshot') || {}).shortcut;
  shotNote.textContent = 'Drag a box, and it goes to your open Noteleaf page.' + (key ? ' Shortcut: ' + key : ' Set a shortcut at chrome://extensions/shortcuts');
});
shot.onclick = async () => {
  shot.disabled = true;
  const answer = await chrome.runtime.sendMessage({ type: 'capture' });
  if (!answer.problem) { window.close(); return; }
  shotNote.textContent = answer.problem;
  shot.disabled = false;
};

draw();
setInterval(draw, 1000);
