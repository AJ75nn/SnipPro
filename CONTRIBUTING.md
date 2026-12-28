# Contributing to SnipPro

Bug reports, translations, ideas and code are all welcome. You do not need write access: everything goes through your own fork and a pull request.

## The way a change gets in

1. For anything larger than a small fix, open an [issue](https://github.com/AJ75nn/SnipPro/issues/new/choose) first, so nobody works on something that will not be merged.
2. Fork the repository and clone your fork.
3. Make a branch from `main`, for example `fix-arrow-grips`.
4. Make the change and run the self-check (below).
5. Push the branch to your fork and open a pull request against `main`.
6. GitHub builds the pull request and runs the self-check. When that is green, a maintainer reviews it, may ask for changes, and merges it.

Nobody pushes to `main` directly. Keep each pull request to one topic; that makes it quick to review.

## Building

You need Windows 10 or 11 and the [.NET SDK](https://dotnet.microsoft.com/download/dotnet/10.0) 10 or newer.

```powershell
dotnet run --project src
```

Only one SnipPro runs at a time. If yours is already in the tray, the command above just opens its window, so choose **Exit** in the tray menu first.

## Self-check

```powershell
dotnet run --project tests
```

It opens no windows. The views are laid out and drawn in memory. To run single tests, add their names, for example `dotnet run --project tests -- snapping groups`. To look at the windows as pictures, add a folder with a full path: `dotnet run --project tests -- C:\Temp\shots`.

A new feature or a fixed bug should come with a check in `tests/Program.cs`.

## The Mac app

It is in [`mac`](mac) and not released yet. It snips, draws, copies and saves; scrolling capture, video, text reading, sharing and the list of layers are only in the Windows app.

Four files of `src` belong to both apps: `Drawing.cs`, `PaintDocument.cs`, `Imaging.cs` and `ProjectFile.cs`. They are written for WPF, and `mac/Wpf.cs` and `mac/WpfBitmaps.cs` give them the same types on a Mac, on top of [Avalonia](https://avaloniaui.net). A change to them has to pass both self-checks:

```powershell
dotnet run --project tests
dotnet run --project mac/tests
```

The second one runs on Windows too and opens no windows. What only a Mac can do is tried with `dotnet run --project mac/tests -- --live pictures`, which covers the screen for a few seconds. `bash mac/package.sh arm64` (or `x64`) makes the app on a Mac.

## Adding or improving a language

Each language is one file in `src/Languages`, with the English text on the left and the translation on the right. To correct a text, edit it there. To add a language:

1. Copy an existing file, name it after the two-letter language code and translate the right side. Keep `{0}` and `{1}` in the texts.
2. Add the code and the name of the language to the list in `src/Language.cs`.
3. Run the self-check. It reports missing texts and labels that do not fit.

## Style

- Follow the code around your change. The Windows app has no NuGet packages, and it should stay that way. The Mac app has only Avalonia.
- Comments say why something is done, not what.
- Any text a user can see goes through `T("…")` in code or `{local:T '…'}` in XAML, so it can be translated.

## Access

| Who | Can |
|---|---|
| Everyone | Open issues, fork, send pull requests, comment on the ones of others |
| Collaborators, by invitation | Also label and close issues, push branches here, review and merge approved pull requests |
| [The owner](https://github.com/AJ75nn) | Also change settings, invite collaborators and publish releases |

`main` is protected: a change needs a pull request, a green check and an approving review. Release tags can only be made by the owner. People who have sent several good pull requests can be invited as collaborators.

## Releases (owner)

Push a tag such as `v1.2.0`. The release workflow runs the self-check, builds `SnipPro.exe` and `SnipPro-small.exe` with that version and puts them on the [Releases page](https://github.com/AJ75nn/SnipPro/releases) with notes made from the merged pull requests.

```powershell
git tag v1.2.0
git push origin v1.2.0
```

### Package for the Microsoft Store

This makes `dist\SnipPro.msix` and needs the Windows SDK too:

```powershell
powershell -ExecutionPolicy Bypass -File store\package.ps1 1.2.0
```

The package is not signed, because the Store does that. Before the first upload, reserve the name in Partner Center and put the three values from **View app identity details** into `store/AppxManifest.xml`. In the package, **Start minimized with Windows** uses the startup apps of Windows instead of the registry. The manifest links `.snippro` files to SnipPro, so **Open SnipPro projects with a double click** is hidden there.

By contributing you agree that your work is published under the [MIT License](LICENSE).
