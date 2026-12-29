# Noteleaf design system

The page is the brightest and largest thing in the window. Everything else is quiet until it is needed. Code: `DesignSystem.cs` (measurements and controls), `ApplyWorkspacePalette` in `WorkspaceVisuals.cs` (colors), `ThemedControls.xaml` (text boxes, switches, lists), `MotionEngine.cs`, `Motion.cs` and `Transitions.cs` (movement).

## Principles

Noteleaf takes these ideas from macOS and iPadOS apps without copying any of them:

- **Content first.** Controls stay out of the way of the page. Show common choices first and put the rest one step further in.
- **Direct manipulation.** Drag, resize, and reorder the thing itself, and show the result while it happens.
- **Calm depth.** Layers come from small differences in surface color and one soft shadow, not from borders, blur, or gradients.
- **Consistency.** The same job uses the same control, size, and motion everywhere.
- **Meaningful motion.** Movement explains where something came from. It never delays the user.
- **Native.** It behaves like a Windows desktop app, with keyboard access and normal window controls, not like a website.

## Visual previews

A preview must use the real drawing code, so that it cannot disagree with the result. Update it while the user changes a setting.

| Preview | Shows |
| --- | --- |
| Pen panel | A stroke drawn with the pen's real settings, and a pad to write on (`InkTestPad`) |
| Paper popover and page setup | Templates drawn by the page renderer; the popover also changes the open page |
| Eraser panel | The result of the real eraser on sample ink (`EraserSample`) |
| Themes | Small workspaces in each theme |
| Export | Sheets with their margins, size, and background |
| Library and sidebar | Thumbnails drawn from page content |
## Color

Use the token, never a hex value, in interface code. Both themes are tuned by hand; dark is not an inversion.

| Token | Light | Dark | Use |
| --- | --- | --- | --- |
| Workspace | #E9EAEC | #1B1C1E | Desk behind the page |
| Side | #EEEFF1 | #202123 | Sidebar and dialog background |
| Chrome | #F5F5F6 | #242527 | Title bar, status bar, settings and library background |
| White | #FFFFFF | #2C2D30 | Cards, toolbar, popovers |
| Raised | #FFFFFF | #46484D | Selected part of a segmented control |
| Well | #E8EAED | #1F2022 | Recessed tracks: segmented controls, search, key labels |
| ButtonFill | #E2E5E9 | #3B3D42 | Secondary buttons |
| Ink / Muted | #1D1F22 / #5F646B | #ECEDEE / #A5AAB1 | Text / secondary text |
| Line | #DCDEE1 | #3A3C40 | Borders and separators |
| Accent | #343A42 | #D5DAE0 | Default accent, replaced by the user's choice |
| Danger | #AF3246 | #FF98A6 | Delete actions |

- `AccentLight` is the selection fill: 12% accent in light, 17% in dark. `AccentText` and `AccentBorder` are adjusted for contrast.
- Paper and ink never use theme tokens. Changing the theme does not change a page.
- Section covers use eight fixed colors in `SectionPalette`.

## Type

Segoe UI Variable Text, then Segoe UI. Sizes: 11 caption, 12 secondary, 13 body, 15 dialog title, 20 page heading. Use semibold for titles, buttons, and the selected item, and regular for everything else. Write labels in sentence case.

## Shape and size

| Item | Value |
| --- | --- |
| Radius | 6 small, 8 control, 10 card, 14 toolbar and popover |
| Control height | 26 compact, 30 standard, 34 large |
| Tool button | 34 × 36, pen 36 × 52 |
| Rows | title 44, toolbar 62, status 30 |
| Sidebar | 232 wide |
| Shadow | `Elevation(1)` for the toolbar and contextual bars, `Elevation(2)` for popovers. Nothing else casts a shadow. |

Icons are single-weight outlines on a 24 grid. Only pens are illustrated, because their shape and ink color carry information.

## Controls

- **Segmented**: two to four exclusive choices.
- **Switch**: on or off, applied at once.
- **PaperSlider**: label on the left, value on the right.
- **Swatch**: a color, with an accent ring when selected.
- **PopoverPanel + PopoverAction**: menus. Icon, label, shortcut. Arrow keys move, Esc closes and returns focus.
- **QuietButton / ReviewAction**: secondary and primary buttons. One primary action per window. Deleting uses Danger.
- **SettingGroup + SettingRow**: every settings page.

Simple changes use a popover and show on the page immediately. A slider drag in the paper or selection popover becomes one undo step when it closes. Dialogs are for tasks that need a preview or a confirmation.

## States

| State | Treatment |
| --- | --- |
| Hover | `HoverFill` over the whole control, faded in |
| Pressed | `PressFill`, and tool icons shrink to 88% |
| Selected | `AccentLight` fill; the active pen also rises 10 px |
| Keyboard focus | 2 px `AccentBorder` ring |
| Disabled | 42–45% opacity |

## Motion

| Constant | ms | Use |
| --- | --- | --- |
| Micro | 110 | Fades |
| Quick | 160 | Switches, segments, tab widths |
| Popover | 190 | Menus and dialogs opening |
| Page | 220 | Page changes |
| Layout | 240 | Sidebar, focus view, theme cross-fade |
| Flight | 360 | A page between the library and the workspace |

Fades use a cubic ease-out, movement mostly springs. The final value is stored before an animation starts. An interrupted movement continues from where it is, with the speed it has. Motion follows Windows unless the user chooses On or Off in Settings, Accessibility. Nothing animates on the live ink path.

## Springs and the gliding highlight (5.1)

- **Snap** (360 ms) passes its goal by about 3% and settles. Use it for things that pop: pens, panels, icons, notices.
- **Glide** (320 ms) has almost no overshoot. Use it for a highlight, a segmented choice, or a switch.
- **Carry** has no overshoot. Use it for large things: a page, a panel changing size.
- **GliderHost** draws one highlight per list: a flat tint in the toolbar, a raised card in the sidebar. Never give two items in one list a highlight.
- Under a colored pen the tint takes a little of its ink. Dark and grey inks keep the neutral tint.
- Nothing moves because of writing, and a pen on the page ends every movement.

## Connected movement (5.11)

- Controls take hover, press and focus from the `Feel` properties in their template. Do not add storyboards or separate hover code.
- The same page is never shown twice. While its picture flies, the real page and its card stay hidden.
- Popovers grow from their button, sit 6 px away from it, and leave faster than they came.
- The chosen item is larger than the rest, and the one under the pointer is the largest (`Swell`). Give every new list, tool or tile this motion. It must fit the space already there and never cause layout while it moves: passing over a list shifts nothing.
- Every movement must look right when it is turned around halfway, and must be skipped when motion is off.
