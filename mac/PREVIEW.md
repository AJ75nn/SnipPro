# SnipPro for macOS 1.7.0 Preview 1

This preview covers screenshots and image editing. The version number identifies the Windows source baseline. Windows 1.7.0 remains the stable release.

## Install on macOS 14 or later

1. Choose `SnipPro-mac-arm64.zip` for Apple silicon (M series) or `SnipPro-mac-x64.zip` for Intel. Both include the .NET runtime.
2. Compare the downloaded archive with the matching entry in `SHA256SUMS.txt` using `shasum -a 256` followed by the filename.
3. Unzip the archive and move SnipPro.app to Applications. This build is ad hoc signed. It has no Apple Developer ID signature or notarization. Gatekeeper may block it. Keep system protections enabled.
4. Launch SnipPro and look for its menu bar icon. Allow screen recording in System Settings when prompted, then reopen the app. The permission lets SnipPro capture screenshots.

## Try it

Press Command+Shift+2 or use the menu bar to start a capture. Choose a rectangle, window, full screen or freeform selection. Annotate with the brush, highlighter, lines, arrows, rectangles, text and numbered dots. Scroll over the canvas to adjust brush or highlighter width and preview the stroke at the pointer.

Click the violet circle to hide or restore the editor tools. Use Command+C to copy or Command+Shift+S to save a separate copy. Save an editable image project as `.snippro`. Keep original projects backed up while testing.

## Differences from Windows

- No video recording, audio or webcam capture, timeline, video editing, compression or video export.
- No scrolling capture, pinned screenshots, capture history or Windows-style floating launcher.
- Fewer drawing tools and editing options. No layer management panel, full settings window or customizable global shortcut.
- The app uses the macOS menu bar and follows the system language. Screen permissions, display scaling and global shortcuts can vary by Mac.
