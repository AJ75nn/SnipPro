<div align="center">

<img src="docs/img/icon.png" width="96" alt="">

# SnipPro

**Snip the screen. Every mark stays editable.**

Snip, annotate and paint in one free Windows app: the quick overlay of Lightshot, the capture modes of the Snipping Tool and the drawing tools of Paint.

[![Latest release](https://img.shields.io/github/v/release/AJ75nn/SnipPro?color=ffd60a&label=release)](https://github.com/AJ75nn/SnipPro/releases/latest)
[![CI](https://github.com/AJ75nn/SnipPro/actions/workflows/ci.yml/badge.svg)](https://github.com/AJ75nn/SnipPro/actions/workflows/ci.yml)
[![MIT license](https://img.shields.io/badge/license-MIT-2f6bff)](LICENSE)

### [Download](https://github.com/AJ75nn/SnipPro/releases/latest/download/SnipPro.exe) · [Try it in the browser](https://aj75nn.github.io/SnipPro/) · [Manual](MANUAL.md)

<img src="docs/img/demo.gif" width="1000" alt="An area of the screen is selected and marked with an arrow, a frame, a text, numbered dots and a highlighter. In the editor the text is then moved, while a pink line shows what it lines up with.">

</div>

## What it does

| | |
|---|---|
| **Snips** | Rectangle, window, full screen, freeform, or several windows at once, each as its own layer. With a delay if you like, and the same area again with one key |
| **Scrolls** | Joins a page that is longer than the screen into one picture |
| **Records** | Any area, with the sound of the computer, your microphone and webcam, clicks and shortcuts. As small MP4 files, or without any loss |
| **Edits videos** | In the same editor: cut, trim, speed, volume, zoom, crop, drawings and redacted areas on a timeline. Saves MP4 and GIF, and makes videos fit a file size |
| **Annotates** | Arrows, 24 shapes, text, numbered dots, brushes, highlighter, eraser and fill, on the frozen screen or in the editor |
| **Stays at hand** | Each snip leaves a card in the corner of the screen. Drag it into a mail, a chat or a folder, or pin it on top of all windows |
| **Hides private parts** | Redact with a solid color, pixels or blur. The pictures you hand out no longer hold what is below |
| **Keeps it editable** | Every mark is a layer: move, resize, turn, retype, recolor, group or lock it at any time, also after saving as a `.snippro` project. Unsaved work comes back after a crash |
| **Lines things up** | Smart guides, rulers, align and distribute, exact sizes |
| **Reads text** | Copies the words out of a picture, on your computer |
| **Speaks 14 languages** | With Arabic and Persian from right to left |
| **Uploads nothing** | Your pictures leave the computer only when you share them yourself |

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/img/editor-dark.webp">
  <img src="docs/img/editor-light.webp" alt="The SnipPro editor with an annotated snip, the tools on the left and the layers on the right">
</picture>

## Install

1. Get [`SnipPro.exe`](https://github.com/AJ75nn/SnipPro/releases/latest/download/SnipPro.exe) from the [Releases page](https://github.com/AJ75nn/SnipPro/releases) and put it where you like. There is no installer. It needs Windows 10 (version 2004) or newer, x64.
2. Start it and press **PrtScn**.

If you already have the [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0), [`SnipPro-small.exe`](https://github.com/AJ75nn/SnipPro/releases/latest/download/SnipPro-small.exe) is the same app in a much smaller file.

The files are not signed, so Windows may warn the first time. Choose **More info**, then **Run anyway**, or build it yourself.

## Contribute

Bug reports, translations and code are welcome, and nobody needs write access: [fork](https://github.com/AJ75nn/SnipPro/fork), make a branch, open a pull request. GitHub builds it and runs the self-check, a maintainer reviews it. [CONTRIBUTING.md](CONTRIBUTING.md) has the details, and [the issues](https://github.com/AJ75nn/SnipPro/issues) have the work. Translating needs no code: each language is one text file in [`src/Languages`](src/Languages).

## Build

With the [.NET SDK](https://dotnet.microsoft.com/download/dotnet/10.0) 10 or newer:

```powershell
dotnet publish src -c Release -o dist --no-self-contained -p:PublishSingleFile=true -p:DebugType=none
```

Self-check (opens no windows): `dotnet run --project tests`

| File in `src` | Holds |
|---|---|
| `App.xaml.cs` | Tray, hotkey, flow between overlay and editor |
| `OverlayWindow` | The snipping overlay |
| `SnipCard.cs`, `PinWindow.cs`, `Motion.cs` | The cards in the corner and dragging them out; pins; how things move |
| `EditorWindow`, `CanvasView` | The editor; drawing and picking on the paper |
| `Snapping.cs`, `Ruler.cs` | Smart guides and snapping; rulers |
| `SettingsWindow` | All settings |
| `Shortcut.cs`, `ShortcutDialog` | The keys that start a snip |
| `KeyCatcher.cs` | Gets PrtScn before Windows does |
| `EditorWindow.Video.cs`, `Timeline.cs`, `ExportDialog` | The editor for videos: what it adds, the timeline, saving |
| `Film.cs`, `Reel.cs` | A video as a document: parts, zooms and times; its files and its sound |
| `FilmPlayer.cs`, `FilmExport.cs` | Playing, drawing a moment of the video, writing MP4 and GIF |
| `VideoFile.cs`, `Sound.cs`, `MediaFoundation.cs` | Reading and writing videos; recording and playing sound; the parts of Windows that do it |
| `PastSnips.cs`, `Recovery.cs`, `FileLink.cs` | Past snips; unsaved work after a crash; opening files from the Explorer |
| `PaintDocument` | Layers, groups, guides, undo, whole-picture changes |
| `Language.cs`, `Languages` | Translations |
| `MessageDialog`, `ColorPicker` | Messages and questions; choosing any color |
| `Styles.xaml`, `Glyph.cs` | Icon buttons |
| `Drawing.cs` | Elements, shapes, dots, handles, text entry |
| `ScrollCapture.cs`, `Recorder.cs` | Long pages, recording videos |
| `RecordingProfile.cs`, `RecordingTools.cs` | Quality settings; webcam, free space |
| `Capsule.cs`, `StartWindow.xaml` | The bars that fold into a circle; the start screen |
| `VideoAcceleration.cs`, `LosslessVideo.cs`, `X264.cs` | Choosing between graphics card and processor; recordings without loss; an FFmpeg of your own |
| `CompressorWindow` | Making a video fit a file size |
| `ProjectFile.cs`, `VideoProject.cs`, `Imaging.cs`, `ImageActions.cs`, `Native.cs` | Files, pixels, copy/save/print/share/OCR, Win32 |

Releases use the encoders of Windows only. If `dist/tools/ffmpeg.exe` exists when you build, or `-p:SnipProFFmpeg=` names one, it is copied to `tools` beside SnipPro and recordings use its x264 encoder. FFmpeg with x264 is under the GPL, so read its terms before you pass such a build on.

How the encoders were compared is written down in Persian: [ENCODERS.fa.md](ENCODERS.fa.md) and [WINDOWS-RECORDING.fa.md](WINDOWS-RECORDING.fa.md).

The website is in [`docs`](docs): plain HTML, CSS and JavaScript without a build step.

## License

[MIT](LICENSE). SnipPro is not affiliated with Microsoft or Skillbrains, the makers of Windows and Lightshot.
