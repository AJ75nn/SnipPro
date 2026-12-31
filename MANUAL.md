# SnipPro manual

[Download](https://github.com/AJ75nn/SnipPro/releases/latest) `SnipPro.exe` and start it. A small upright bar opens with only what starts a snip or a video. The pencil, **Edit Mode**, opens the editor with all its tools. SnipPro stays in the tray when the bar and all windows are closed.

## Snipping

The bar at the edge of the screen has, from the circle on:

| | |
|---|---|
| White button | Takes a picture |
| Red button | Records a video. First you pick the area, and what gets recorded with it |
| Area and stopwatch | What to snip, and a delay before it |
| Pencil, gear | Edit Mode and the settings |
| Pin | The bar stays open and can't be moved |
| Cross | Closes the bar. **Start screen** in the tray menu brings it back, and **Exit** there ends SnipPro |

Click the circle to fold the bar into it, and click it again to unfold. Drag the circle to move the bar; SnipPro remembers the place. Without the pin the bar folds by itself when you go on working in another program, and it makes way for the editor. It is always on top of other windows and never in your snips and recordings. You can also drop files on it to open them.

Press **PrtScn**, click the tray icon, or use the bar or the editor. Both have the white button for a picture and the red one for a video, and beside them you choose what to snip, and a delay. The plus in the editor snips the same way as the white button, but puts the result into the open picture as a new layer. If another program already owns PrtScn, SnipPro takes Ctrl+PrtScn or Ctrl+Shift+PrtScn instead; the circle, when you point at it folded, and the editor's status bar show which key is active. Windows' own Snipping Tool no longer opens with PrtScn while SnipPro runs; it keeps Win+Shift+S. While a program that runs as administrator is in front, Windows still gets the key.

To use other keys and leave PrtScn to Windows, click the keys beside **New snip** in the settings and press the ones you want. Letters and digits need two of Ctrl, Alt and Shift, because other programs no longer get these keys. A window, the full screen, the last area, reading text from the screen, pinning an area and recording a video can each have keys of their own there. They have none until you choose some.

| Mode | Key | |
|---|---|---|
| Rectangle, window, full screen, freeform | 1 to 4 | Ctrl+A takes all monitors |
| Several windows or areas | 5 | Click windows, drag areas, then Enter. Each one becomes a layer |
| Last area | 6, or **Snip the last area** in the tray menu | Picks the area of your last snip again, also after a restart. If its monitor is gone, it moves to the nearest one. Freeform snips and several at once are not remembered |
| Scroll capture | button below a selected area | Scrolls down and joins one long picture. Move the mouse to stop |
| Record video | red button of the bar or the editor, or the red **Record** button below a selected area | Opens in the [video editor](#videos) |
| Delay | stopwatch button of the bar, the editor or the overlay | 3, 5 or 10 seconds |

A loupe beside the pointer shows the pixels around it, their place on the screen and their color. The arrow keys move the pointer pixel by pixel, and Enter starts an area there without the mouse. Once an area is picked, the arrow keys move it, and with Shift they change its size. Ctrl goes ten pixels at once.
To hide the loupe, turn off **Show the selection magnifier** under **Settings › Snips**.

Drawings on the overlay stay editable until you finish: click one to pick it (the arrow button or **V** puts the drawing tool away), then move, resize, turn, recolour or delete it. The text tool and the tool for dots also drag their own kind; a click with the text tool types in a text. The selected area keeps its grips all the time. Enter or Ctrl+C copies, Ctrl+S saves, Ctrl+E opens the editor, Ctrl+L adds the snip to the picture that is already open, Ctrl+T reads the text, Esc closes.

## Cards

After you copy or save a snip, a small card of it shows in the corner of the screen. Point at it to copy, save, pin, share or edit it, or right-click it for more. A card never shows up in your next snip.

After 2 seconds a card begins to fade, and after 4 it is gone. While the pointer is on a card, all of them stay; once it leaves, the time starts anew.

- **Drag it** into a mail, a chat, a folder or any other program that takes files. The card is gone after that; hold Ctrl to keep it. Ctrl does the same when you click Copy, Save or the pin.
- **Edit** opens the snip with your drawings still editable. The card stays pale as long as that editor is open.
- **Hide the cards** by turning the mouse wheel down over them. They wait there until the small tab at the edge of the screen brings them back.
- **Bring back the last card** in the tray menu also moves the keyboard there: Ctrl+C, Ctrl+S, Ctrl+E and Ctrl+T work as on the overlay, Del closes the card, Esc hides them all.

If you don't want cards, switch off **Show a card after each snip** in the settings. That also takes away the ones on the screen. Long pages and videos don't leave a card. The files that other programs get are kept in the temporary folder of Windows until SnipPro ends or starts again.

## Past snips

Switch on **Keep past snips** in the settings, and SnipPro keeps each snip for 30 days, on your computer only, with your drawings still editable. The oldest go earlier when all of them need more than 500 MB. What you covered with the redact tool is deleted before a snip is kept. **Past snips** in the tray menu and the clock in the toolbar of the editor show them. Click one to open it, right-click it to copy or delete it. The settings delete them all at once.

**Also save each copied snip as a picture** puts a PNG of every snip you copy into a folder you choose.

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

The tools are beside the picture, and what they and the layers can do is on the other side. Click the circle in the corner to fold all of it away, so that only the picture is left, and click it again to bring it back. The keys work in both cases.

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
- **Open** pictures, videos and projects with Ctrl+O, by dropping them on the window, or with **Open with** in the Explorer. **Open SnipPro projects with a double click** in the settings links `.snippro` files to SnipPro.
- **After a crash or a power cut** SnipPro offers your unsaved work again at the next start. It notes that work every 5 seconds.

### Redact

The redact tool (**R** in the editor, the bars on the overlay) hides private parts. Drag over them. The area stays an element that can be moved, sized, turned or deleted, and it hides whatever lies below it.

- **Solid color** is the safe choice and starts out black. **Pixelate** and **Blur** are for faces and looks: text hidden that way can sometimes be recovered.
- The opacity sliders have no effect on it, so nothing shines through.
- Pictures you copy, save, share, print, drag out or pin only hold what you see. This also goes for a picked picture that a redacted area lies on.
- **A SnipPro project keeps what is below**, or you could not edit it any more. SnipPro asks when you save one, and again for another file or when there are more or fewer redacted areas. **Make permanent** deletes the covered parts from every layer, hidden ones too, and leaves the rest editable. It is also in the arrange menu.
- Stretching a picture to other proportions turns text below a redacted area into pixels, so that it stays covered.
- A long page and a video are taken from the live screen, so nothing you drew on the overlay is in them. Redact them in the editor, where they open.
- On a video a redacted area stays in its place for the whole time. It does not follow what moves below it.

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

## Videos

### Recording

Pick an area for a video. The bar below it says what gets recorded, and SnipPro remembers your choice:

| | |
|---|---|
| Sound of the computer | On at first. It becomes a track of its own |
| Microphone | Off at first. It becomes a second track, so you can change how loud each one is later |
| Webcam | Off each time SnipPro starts. Shows you in the lower right corner of the video |
| Clicks | Shows a ring around each click |
| Shortcuts | Shows keys such as Ctrl+C at the bottom of the video. What you type is never noted, only keys pressed together with Ctrl, Alt or Windows, and F1 to F24 |

The line with the gear above it shows the size, the pictures per second and how large the file can get. Click it to change them for this and later recordings.

A countdown of three seconds comes first; Esc cancels it. While it records, a small upright bar beside the area has the time, **Pause**, a button that copies a picture of the area, a pin and **Stop**. Point at the time for the size so far and the free space. An orange sign appears when the disk gets full or the webcam is lost.

Click the circle at the top of the bar to fold everything into it, and click it again to unfold. Drag the circle to move the bar. The bar folds by itself when you go on working in another program. With the pin it stays open and can't be moved; SnipPro remembers that choice. It is always on top of other windows and never in the video.

After Stop the video opens in the editor. Nothing is saved yet: SnipPro asks before you close it.

When the disk is almost full, SnipPro ends the recording and keeps it. When the computer goes to sleep, the recording pauses.

### Quality and size

**Recording quality** in the settings, under **Videos**, has these choices:

| | |
|---|---|
| Small file | Up to 1080p with 30 pictures per second, 1.5 Mbps. The one with 720p has 24 pictures |
| Balanced | Up to 1080p with 30 pictures per second, 4 Mbps. Chosen at first |
| High quality | Up to 1440p with 30 pictures per second, 8 Mbps. You can ask for 50 or 60 pictures. On a screen with HDR switched on Windows often hands over fewer |
| Tiny file | Up to 360p with 8 pictures per second. Small text gets hard to read |
| Lossless project | Every pixel as it was on the screen. Save it as a SnipPro project to keep it that way; an MP4 is made from it when you want one |

The bitrate is what a busy picture may take on average. A screen on which little moves takes far less. The encoder of the processor, which **Tiny file** and computers without a suitable graphics card use, keeps to a quality instead, so much motion makes its files larger.

H.264 plays everywhere. H.265 and AV1 look better at the same size, but not every graphics card can write them and not every program can play them. SnipPro tries them first, and those that don't work on your computer can't be chosen.

### Editing

A video has the same tools as a picture, except those that change single pixels: eraser, fill, airbrush and lasso. The timeline below holds the video, its sound and a bar for each drawing.

| | |
|---|---|
| Play or pause | Space |
| Go to a moment | Click the timeline. ← and → go one frame, with Shift one second. Home and End go to the ends |
| Split | Ctrl+K, or the scissors |
| Cut a part out | Split before and after it, click into it, then the bin or Del. The buttons beside it cut off everything before or after the current moment |
| Trim | Drag the ends of a part. That also brings back what was cut off |
| Speed and volume | In the side panel, for the part you are in. Faster and slower sound keeps its pitch |
| Drawings | Appear at the moment that shows, for 3 seconds. Drag the bar to another time, or its ends to make it longer. A double click makes it last for the whole video |
| Zoom in | The zoom tool (**F**): drag a frame around what matters. The picture glides there and back. **Zoom in on clicks** adds a zoom for each click you made |
| Crop | Select an area, then the crop button |
| Take a frame out | The picture button opens the frame that shows as a picture |
| Longer timeline | The magnifiers at its right end, or Ctrl+wheel |

Every step can be undone. The recording itself is never changed.

### Saving

Ctrl+S asks for the kind, the size and the pictures per second:

- **MP4** plays everywhere and has the sound. Without any change the file is a plain copy, so nothing gets worse.
- **GIF** has no sound and ends after 60 seconds, because longer ones get too large to share.
- **SnipPro project** keeps everything editable. It holds the whole recording, also what you cut out or covered.

You can also open videos that were made elsewhere: MP4, MOV, WMV, AVI, MKV and WebM, as far as Windows can play them. The file you opened stays as it is; you save under another name. An H.264 video that you did not cut or draw on, such as an MKV from another recorder, becomes an MP4 within seconds and without any loss.

### Making a video smaller

**Video Compressor** above the timeline saves a smaller copy. Enter how large the file may get, for example 15 MB for an e-mail, or drag the slider. **Preview** encodes the first five seconds and plays them. **Compress** saves the file.

SnipPro looks at the size of the finished file. The preview goes through the same steps. When it is too large, it encodes again with less, and with **Automatic** as resolution also with fewer pixels, until the file fits. Your recording stays as it is, so SnipPro still asks about it when you close the editor.

**Hardware acceleration for export** in the settings lets the graphics card do the work, from NVIDIA, Intel or AMD. SnipPro tries once for each size whether that is the faster way on your computer.

## Settings

The gear in the upper corner of the editor, the gear of the bar, or **Settings** in the tray menu, opens them all in one window: language, start minimized with Windows, shortcuts, the mouse pointer in snips, past snips, cards, what videos record, rulers, guides and snapping. Each has a tab of its own. **Save** keeps all changes, and **Cancel** or Esc drops them.

With **Start minimized with Windows** SnipPro waits in the tray after you sign in and opens no window. The keys that start a snip work as soon as it has started. If you move `SnipPro.exe` later, switch the setting off and on again.

With **Show the mouse pointer in snips** the pointer is an element of its own in the snip, so you can move or delete it.

## Language

English, Arabic, Chinese (simplified), French, German, Hindi, Italian, Japanese, Korean, Persian, Portuguese (Brazil), Russian, Spanish and Turkish. SnipPro starts in the language of Windows. Pick another one in the settings; open windows change at once. Arabic and Persian are laid out from right to left. The file and print dialogs belong to Windows and stay in its language.

The texts are in `src\Languages`, one file per language with the English text on the left. To add a language, add its file there and its name to the list in `Language.cs`. The self-check reports missing texts and labels that do not fit.

## Privacy

Nothing is uploaded. While you work on something that is not saved, SnipPro keeps a note of it in the folder `SnipPro pictures` in the temporary folder of Windows, and a video that is open has its files there too. They are deleted when you save or close. The note of a picture with redacted areas also holds what is below them. Past snips are off until you switch them on, and so is the microphone. Redacted areas are not in the pictures you hand out; read [Redact](#redact) before you share a project. The Google Lens button copies the picture and opens the Lens page, where you paste it yourself.
