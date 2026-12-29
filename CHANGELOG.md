# Changelog

Newest first.

## 5.13, 2026-12-29

- Growing under the pointer is smooth now. One wave of size follows the pointer continuously, instead of each item starting when the pointer enters it.
- Rows, names and pictures no longer shake or shift while they grow. Only opening a page or section moves rows.
- The highlight glides to the opened page together with its row. The amount of growth is smaller and calmer.

## 5.12, 2026-12-29

- The open page and section are larger than the others. Whatever the pointer is on grows, its neighbors grow a little, and the size travels along as you move.
- The same motion is used in the toolbar and pens, tabs, library covers and pages, menus, colors, paper, shape and eraser choices, settings, the color ring and the Spotify controls.
- With motion off, nothing grows under the pointer, and the open page and section still stay larger.

## 5.11, 2026-12-29

- One motion engine for the whole app. Springs keep their speed when you change your mind halfway, and nothing waits for a movement to end.
- A page grows out of its card when you open it from the library, and shrinks back onto it when you return. Putting the pen on the page ends any movement at once.
- Buttons, switches, sliders, lists, text boxes, menus, tooltips and scroll bars have softer hover, press and focus states.
- Panels sit a fixed small distance from their button, close with a movement, and change size smoothly between tabs.
- Finer pens in the toolbar, and notebook covers with cloth, a spine and pages.
- Rounded window corners and a shadow on Windows 11, and snap layouts over the maximize button.
- Fixed: the window could be made smaller than its smallest usable size. Slider tracks were invisible in some dark dialogs.

## 5.10.1, 2026-12-29

- Clear handwriting no longer takes an older picture of the chat when the chat was only just opened, or when ChatGPT draws its older pictures again.
- Extension 1.10.

## 5.10, 2026-12-29

- The Chrome link is always ready. **Use this tab** is gone: a section without its own chat uses the chat you had open last, or opens a new one.
- A linked chat that is already open is always used again, also right after Chrome starts and for chats in a project. Otherwise it opens once.
- Extension 1.9.

## 5.9, 2026-12-29

- Clicking a song in the Spotify queue or search plays it at once. A plus button beside found songs adds them to the queue.

## 5.8, 2026-12-29

- The Spotify player shows the queue, and has a quick search that adds songs to it.
- Right-clicking the Spotify player no longer opens the sidebar's menu for pages and sections.

## 5.7, 2026-12-29

- The volume can be linked to the slider inside Spotify through Spotify's official connection. Set it up once in Settings, Spotify. It needs Premium and the internet.

## 5.6.2, 2026-12-29

- Fixed: changing the volume could bring Spotify to the front. Noteleaf uses Spotify's level in Windows again, and no longer moves the slider inside Spotify.

## 5.6.1, 2026-12-29

- The volume in the Spotify controls and the slider inside Spotify now follow each other.

## 5.6, 2026-12-29

- Optional Spotify controls at the bottom of the sidebar: track, cover, previous, play, next, shuffle, repeat, mute and volume. Turn them on in Settings, General.

## 5.5, 2026-12-29

- Screenshots from Chrome: press Alt+Shift+S on any page, or use the button in the extension, drag a box, and it is added to the page open in Noteleaf.

## 5.4.1, 2026-12-29

- Pages below each other are shown with a small gap. It replaces the boundary line on continuous and endless vertical pages.

## 5.4, 2026-12-29

- A plus button under the paper's bottom right corner adds a page. Endless pages don't show it, because they grow by themselves.
- PDFs leave out every empty sheet and empty page, also in the middle, and number the rest without gaps.

## 5.3.7, 2026-12-29

- Clear handwriting waits for the finished image. It could take ChatGPT's drawing animation for the result and show an empty image.

## 5.3.6, 2026-12-29

- Clear handwriting brings the image back while the ChatGPT tab is covered. Chrome froze covered pages, so you had to open the tab first.

## 5.3.5, 2026-12-29

- Clear handwriting tells ChatGPT's picture from your own by comparing them. Before, ChatGPT's picture could be mistaken for yours and never came back.

## 5.3.4, 2026-12-29

- Clear handwriting waits longer for ChatGPT's picture, finds pictures Chrome has not loaded yet, and asks you to open the tab if Chrome paused it.
- `chrome-link.log` beside the notebook notes kinds and sizes of what the extension saw when a picture does not come back. It holds no text or images.

## 5.3.3, 2026-12-29

- Noteleaf no longer sends through an outdated extension. It says how to reload it instead.
- A second way to press Send when ChatGPT's button does not react.

## 5.3.2, 2026-12-29

- Every section row has a chat button to link, change or unlink its two chats.
- The chosen ChatGPT or Claude chat stays on after its tab or Chrome closes, and a lost link comes back by itself.
- Sending waits for a chat that is still answering, presses Send again if nothing happened, clears its own leftovers, and starts over if the page reloads.
- Newer versions of Noteleaf update the extension by themselves from now on.

## 5.3.1, 2026-12-29

- Clear handwriting and Check solution can be sent without a prompt.

## 5.3, 2026-12-29

- A Chrome extension links Noteleaf to a ChatGPT or Claude tab you choose. It is off until you turn it on in Settings, ChatGPT and Claude.
- Clear handwriting: select an image, write your own prompt, and ChatGPT's cleaned image appears in place with a check and an X. Ctrl+Z brings the original back.
- Check solution: sends the current view or the whole page with your own prompt. In Claude you press Send yourself.
- Each section can have its own chat for clearing handwriting and its own course materials chat. A chat that is already open in Chrome is used again.

## 5.2.4, 2026-12-29

- Writing with a mouse draws smooth curves instead of short straight pieces. Pen tablets write as before.

## 5.2.3, 2026-12-29

- Ctrl+S saves the notebook and opens a Save as PDF menu: this page, or the whole section in one file.

## 5.2.2, 2026-12-29

- The color ring has the eraser at the left and Select at the right. Each can be hidden in Settings, Color ring.

## 5.2.1, 2026-12-29

- Color ring settings: choose the ring's colors and their order, its pens, and its size, with a live preview.

## 5.2, 2026-12-29

- Color ring: hold the pen's side button or the right mouse button over the page, move to a pen or color, and let go. A short click keeps it open. The C key opens it too.
- Pen side button setting: color ring, eraser, undo, select, or nothing.
- Quick jump: Ctrl+K goes to a page, section, tag, or command as you type.
- Tags: label pages from their menu, filter by them in the Library, and find them in search.
- Older versions open the notebook but drop tags if they save it.

## 5.1.2, 2026-12-29

- New notebooks start with an example problem made for Noteleaf. Existing notebooks do not change.

## 5.1.1, 2026-12-28

- Pressing a button again now closes its panel or menu instead of opening it again. This covers every panel in the main window: pens, pen library, eraser, select, shapes, image, paper, zoom, appearance, page menu, and the right-click menus.

## 5.1, 2026-12-28

- The toolbar highlight glides from tool to tool, and takes a little of the pen's ink color.
- Pens rise under the pointer and spring up when chosen. Buttons spring back after a press.
- Panels grow from the button that opened them.
- The highlight glides between pages and sections in the sidebar, and is a raised card like the open tab.
- Switches, segmented choices, notices, and the selection menu use the same springs. Library cards lift under the pointer.
- The toolbar layout and the pen input code are unchanged.

## 5.0.4, 2026-12-28

- Fixed: in focus view the toolbar did not respond to clicks, so the focus button could not turn it off.

## 5.0.3, 2026-12-28

- After pressing Esc, dragging on empty paper draws a box that selects all handwriting and images inside it.
- Backspace deletes the selection or the framed image, as Delete does.
- The select tool draws a box by default. The freehand lasso is still in its menu.

## 5.0.2, 2026-12-28

- Pressing Esc now shows handles around the pasted image. Corners resize it in proportion, and sides stretch it. Before, Esc only allowed moving.
- Right-clicking in the sidebar offers New page and New section, on sections, pages, and empty space.

## 5.0.1, 2026-12-28

- Scribble to erase is much easier to trigger. Slanted strokes that move across a word now work, as do flat, small, and uneven scribbles.
- New setting, How hard to scribble: Light, Normal, Firm, or Very firm. It replaces the sensitivity slider.
- Nothing else in the app changed.

## 5.0, 2026-12-28

- New design system, light and dark palettes, icons, and illustrated pens.
- Tabs in the title bar, collapsible sidebar, focus view, and a toolbar that docks at the top or bottom or floats.
- Library with covers, thumbnails, favorites, recent pages, search, sorting, and drag to move.
- Settings window with 11 categories.
- Live previews for pens, paper, and erasers. New selection menu and color picker.
- Motion setting and theme fade. New design test group.
- Pen input and stroke drawing code unchanged from 4.2.

## 4.2, 2026-12-28

- Shift lines can start in the middle of a stroke. More shapes, page search, section management, and a shortcut list.
- Interface motion. Notice with a preview after copying.

## 4.1, 2026-12-28

- Shift lines, toolbar reordering, and image-move mode with Esc.

## 4.0, 2026-12-28

- Copy visible canvas and copy entire page. Removed the ChatGPT integration. Notebook format 8.

## 3.9, 2026-12-28

- Export review, background autosave, and crash recovery. Notebook format 7.

## 3.8, 2026-12-28

- ChatGPT integration, removed in 4.0.

## 3.7, 2026-12-28

- Zoom around the pointer, panning, minimap, and faster drawing of large pages.

## 3.6, 2026-12-28

- Selection, groups, locks, layers, text, eraser modes, and gestures. Notebook format 6.

## 3.5 and 3.5.1, 2026-12-28

- Pen library with presets. Footer and infinite page fixes. Notebook format 5.

## 3.4, 2026-12-28

- Reworked handwriting: pressure curve, stabilization, and taper.

## 3.3, 2026-12-28

- Ten paper templates, page layouts, and matching PDF pages. Notebook format 4.

## 3.2, 2026-12-28

- Light, dark, and Windows themes with accent colors.

## 3.1 and earlier, 2026-12-27

- First versions, tabs, sections, and the 3.1 workspace redesign.
