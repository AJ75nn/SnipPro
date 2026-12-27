# SnipPro manual

[Download](https://github.com/AJ75nn/SnipPro/releases/latest) `SnipPro.exe` and start it. A small window opens with only what starts a snip. **Edit Mode** in its toolbar turns it into the editor with all its tools. SnipPro stays in the tray when its window is closed.

## Snipping

Press **PrtScn**, click the tray icon, or use **New** in the window. Beside that button you choose picture or video, what to snip, and a delay; New then does exactly that. **Add** in the editor snips the same way, but puts the result into the open picture as a new layer. If another program already owns PrtScn, SnipPro takes Ctrl+PrtScn or Ctrl+Shift+PrtScn instead; the small window and the editor's status bar show which key is active. Windows' own Snipping Tool no longer opens with PrtScn while SnipPro runs; it keeps Win+Shift+S. While a program that runs as administrator is in front, Windows still gets the key.

To use other keys and leave PrtScn to Windows, click the keys beside **New snip** in the settings and press the ones you want. Letters and digits need two of Ctrl, Alt and Shift, because other programs no longer get these keys.

| Mode | Key | |
|---|---|---|
| Rectangle, window, full screen, freeform | 1 to 4 | Ctrl+A takes all monitors |
| Several windows or areas | 5 | Click windows, drag areas, then Enter. Each one becomes a layer |
| Last area | 6, or **Snip the last area** in the tray menu | Picks the area of your last snip again, also after a restart. If its monitor is gone, it moves to the nearest one. Freeform snips and several at once are not remembered |
| Scroll capture | button below a selected area | Scrolls down and joins one long picture. Move the mouse to stop |
| Record video | camera switch beside New, or button below a selected area | MP4 without sound |
| Delay | stopwatch button beside New or on the overlay | 3, 5 or 10 seconds |

Drawings on the overlay stay editable until you finish: click one to pick it (the arrow button or **V** puts the drawing tool away), then move, resize, turn, recolour or delete it. The text tool and the tool for dots also drag their own kind; a click with the text tool types in a text. The selected area keeps its grips all the time. Enter or Ctrl+C copies, Ctrl+S saves, Ctrl+E opens the editor, Ctrl+L adds the snip to the picture that is already open, Ctrl+T reads the text, Esc closes.

## Cards

After you copy or save a snip, a small card of it shows in the corner of the screen. Point at it to copy, save, pin, share or edit it, or right-click it for more. A card never shows up in your next snip.

After 2 seconds a card begins to fade, and after 4 it is gone. While the pointer is on a card, all of them stay; once it leaves, the time starts anew.

- **Drag it** into a mail, a chat, a folder or any other program that takes files. The card is gone after that; hold Ctrl to keep it. Ctrl does the same when you click Copy, Save or the pin.
- **Edit** opens the snip with your drawings still editable. The card stays pale as long as that editor is open.
- **Hide the cards** by turning the mouse wheel down over them. They wait there until the small tab at the edge of the screen brings them back.
- **Bring back the last card** in the tray menu also moves the keyboard there: Ctrl+C, Ctrl+S, Ctrl+E and Ctrl+T work as on the overlay, Del closes the card, Esc hides them all.

If you don't want cards, switch off **Show a card after each snip** in the settings. That also takes away the ones on the screen. Long pages and videos don't leave a card. The files that other programs get are kept in the temporary folder of Windows until SnipPro ends or starts again.

## Pins

A pin keeps a snip on top of all windows while you work. Click the pin on a card, on the bar below a selected area, where it then stays right in its place, or in the share menu of the editor.

| | |
|---|---|
| Move | Drag it, or use the arrow keys after a click, with Shift by 10 pixels |
| Size | Drag an edge or a corner, turn the mouse wheel, or press + and −. 0 brings back the actual size |
| Fade | Ctrl+wheel |
| Edit | Double-click. The editor opens in place of the pin |
| Use | Drag the grip in its corner into another program. Ctrl+C, Ctrl+S, Ctrl+E and Ctrl+T work as on the overlay |
| Lock | Clicks then go through to the window below. The button that stays in its corner unlocks it again, and **Unlock the pins** in the tray menu unlocks them all |
| Close | Middle mouse button or Del. **Close all pins** is in the tray menu |

**Bring back the last card** in the tray menu also brings back a pin you closed, as a card. Pins show in your snips and recordings, and they are gone when SnipPro ends.

## Editing

Every stroke, shape, text, dot, fill and placed picture is its own layer. Pick it with the arrow tool (**V**) or in the layer list to move, resize, turn, restyle or delete it at any time. Double-click text or a dot to retype it.

- **Turn:** drag the round grip above an element. It halts at every 45°, Shift turns in steps of 15°, Ctrl turns freely.
- **Text box:** the grips work while you type. The side grips change the width and wrap the text again, the corner grips change its size, and the rest of its edge moves it. Later the text tool drags a text, and a click types in it.
- **Selected area:** drag inside it to move it, or use its grips to size or turn it. It is cut out of the picture as soon as you do; Esc puts it back.
- **Canvas:** grips on every side and corner make the paper larger or smaller, the round grip turns the whole picture.
- **Copy and paste** keeps the type: copied text stays text, a shape stays a shape. Other programs get a picture. Text copied elsewhere arrives as a text element.
- **Numbered dots (N):** each click counts on: 1, 2, 3 or A, B, C. Type any next label.
- **Collage:** in the arrange menu, lays out all placed pictures side by side. Drawings on a picture move with it.
- **Eraser, cut and merge** leave a piece that can still be picked and moved, but text and shapes in it can no longer be retyped or restyled. Merging onto the background makes it part of the background.
- **Save as a SnipPro project (`.snippro`)** to keep everything editable. PNG, JPEG, BMP, GIF and TIFF hold one flat picture.

### Redact

The redact tool (**R** in the editor, the bars on the overlay) hides private parts. Drag over them. The area stays an element that can be moved, sized, turned or deleted, and it hides whatever lies below it.

- **Solid color** is the safe choice and starts out black. **Pixelate** and **Blur** are for faces and looks: text hidden that way can sometimes be recovered.
- The opacity sliders have no effect on it, so nothing shines through.
- Pictures you copy, save, share, print, drag out or pin only hold what you see. This also goes for a picked picture that a redacted area lies on.
- **A SnipPro project keeps what is below**, or you could not edit it any more. SnipPro asks when you save one, and again for another file or when there are more or fewer redacted areas. **Make permanent** deletes the covered parts from every layer, hidden ones too, and leaves the rest editable. It is also in the arrange menu.
- Stretching a picture to other proportions turns text below a redacted area into pixels, so that it stays covered.
- A long page and a video are taken from the live screen, so nothing you drew on the overlay is in them. Redact a long page in the editor, where it opens.

### Several at once

| | |
|---|---|
| Pick several | Shift+click or Ctrl+click, draw a frame over empty paper with the arrow tool, or Ctrl+A. Also in the layer list |
| Change them together | Move, scale by a corner, turn, delete, or change color, size, opacity and font. Only the property you change is changed |
| Copy | Hold Alt while dragging, or Ctrl+D |
| Align and distribute | Buttons at the top of the side panel, or the arrange menu. A single element is lined up with the picture |
| Exact place and size | The X, Y, W and H boxes |
| Group, ungroup | Ctrl+G, Ctrl+Shift+G. A click picks the group, a second click one layer in it |
| Order | Ctrl+↑ and Ctrl+↓, with Shift all the way, or drag the rows of the layer list. Drop on a group to put a layer in it |
| Rename a layer or group | F2 or double-click its row |
| Lock | The padlock above the layer list. Locked layers can't be picked, moved or deleted |

### Rulers, guides and snapping

Drag out of a ruler to add a guide, and drag a guide with the arrow tool to move it, or off the paper to remove it. While you drag, pink lines show when edges, middles or gaps match other elements, the guides or the edges and middle of the picture. Hold Ctrl to move freely. Each of these can be switched off in the settings. **Remove all guides** is in the arrange menu. Guides are saved in SnipPro projects and never appear in the finished picture.

## Settings

The gear at the right end of the toolbar, or **Settings** in the tray menu, opens them all in one window: language, the keys that start a snip, start minimized with Windows, cards, rulers, guides and snapping. A change works at once and is remembered.

With **Start minimized with Windows** SnipPro waits in the tray after you sign in and opens no window. The keys that start a snip work as soon as it has started. If you move `SnipPro.exe` later, switch the setting off and on again.

## Language

English, Arabic, Chinese (simplified), French, German, Hindi, Italian, Japanese, Korean, Persian, Portuguese (Brazil), Russian, Spanish and Turkish. SnipPro starts in the language of Windows. Pick another one in the settings; open windows change at once. Arabic and Persian are laid out from right to left. The file and print dialogs belong to Windows and stay in its language.

The texts are in `src\Languages`, one file per language with the English text on the left. To add a language, add its file there and its name to the list in `Language.cs`. The self-check reports missing texts and labels that do not fit.

## Privacy

Nothing is uploaded. Redacted areas are not in the pictures you hand out; read [Redact](#redact) before you share a project. The Google Lens button copies the picture and opens the Lens page, where you paste it yourself.
