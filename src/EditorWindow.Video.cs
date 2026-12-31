using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace SnipPro;

/// <summary>The editor for videos. It is the same window with the same tools as for a picture, plus the timeline and what only videos have.</summary>
sealed partial class EditorWindow
{
    static readonly double[] Speeds = [0.25, 0.5, 0.75, 1, 1.25, 1.5, 2, 3, 4, 8];

    /// <summary>These work on pixels that stay, which a video does not have.</summary>
    static readonly Tool[] PictureTools = [Tool.Lasso, Tool.Airbrush, Tool.Eraser, Tool.Fill];

    Reel? reel;
    FilmPlayer? player;

    /// <summary>A video is open.</summary>
    public bool IsVideo => reel != null;

    /// <summary>Loads a video, which this window then looks after.</summary>
    /// <param name="film">Drawings and cuts from a project, or null for a fresh start.</param>
    public void Load(Reel video, PaintDocument? film = null, string? project = null, bool saved = false)
    {
        path = project;
        blank = false;
        kept = saved;
        SetDocument(film ?? video.Document(), video);
        SelectTool(Tool.Move);
        HintStatus.Text = T("Draw on the video as on a picture. The bars below show when each drawing appears.");
    }

    /// <summary>Lets go of the video that was open, and gets the window ready for a video or a picture.</summary>
    void ShowReel(PaintDocument doc, Reel? video)
    {
        player?.Dispose();
        if (reel != video) reel?.Dispose();
        (player, reel) = (null, video);
        Paper.Playing = false;
        bool film = video != null;
        FilmPart.Visibility = If(film && !small);
        foreach (var part in new UIElement[] { ResizeButton, RotateButton, LayerTrim, LayerMerge, LayerMergeAll, AddLayerButton }) part.Visibility = If(!film);
        AddButton.Visibility = If(!film && !small);
        foreach (var button in Tools.Children.OfType<RadioButton>()) button.Visibility = If(button.Tag is Tool.Focus ? film : !film || !PictureTools.Contains((Tool)button.Tag));
        FilmLine.Load(film ? doc : null, video);
        if (!film) return;
        if (PictureTools.Contains(Paper.Tool)) SelectTool(Tool.Move);
        doc.ShowFrame(video!.First, 0);
        player = new FilmPlayer(video, doc.Film!);
        player.Shown += (frame, recorded, played) =>
        {
            Doc.ShowFrame(frame, recorded);
            FilmLine.Position = played;
            ShowTime();
            // The volume and speed of another part may show now, and other elements.
            if (!player!.Playing) ShowStatus();
            else if (FilmLine.HeadX is var x && (x < FilmScroll.HorizontalOffset || x > FilmScroll.HorizontalOffset + FilmScroll.ViewportWidth - 20)) FilmScroll.ScrollToHorizontalOffset(x - 40);
        };
        player.Ended += ShowPlaying;
        player.Failed += text => Message.Show($"{T("The video can't be read any more.")}\n\n{text}", MessageBoxImage.Error, this);
        ShowPlaying();
        ShowTime();
    }

    /// <summary>The document changed, so what plays has to change too.</summary>
    void ShowFilm()
    {
        if (player == null || Doc.Film is not { } film) return;
        player.Change(film);
        bool was = syncing;
        syncing = true;
        int part = film.PartAt(FilmLine.Position);
        SpeedBox.SelectedIndex = Array.IndexOf(Speeds, film.Parts[part].Speed);
        PartVolume.Value = Math.Round(film.Parts[part].Volume * 100);
        (SoundVolume.Value, VoiceVolume.Value) = (Math.Round(film.Sound * 100), Math.Round(film.Voice * 100));
        PartVolumeText.Text = Percent(film.Parts[part].Volume);
        (SoundVolumeText.Text, VoiceVolumeText.Text) = (Percent(film.Sound), Percent(film.Voice));
        PartVolumeRow.Visibility = If(reel!.HasSound);
        // One track alone is as loud as its part.
        SoundRow.Visibility = VoiceRow.Visibility = If(reel.Sound != null && reel.Voice != null);
        (ClicksBox.IsChecked, KeysBox.IsChecked) = (film.ShowClicks, film.ShowKeys);
        ClicksBox.Visibility = ZoomClicksButton.Visibility = If(film.Clicks.Length > 0);
        KeysBox.Visibility = If(film.Keys.Length > 0);
        WholeHeader.Visibility = If(film.Clicks.Length > 0 || film.Keys.Length > 0 || reel.Sound != null && reel.Voice != null);
        SplitButton.IsEnabled = film.Split(FilmLine.Position) != null;
        DeletePartButton.IsEnabled = film.Parts.Length > 1;
        CutBeforeButton.IsEnabled = FilmLine.Position > 0.001 && film.CutOff(FilmLine.Position, before: true) != null;
        CutAfterButton.IsEnabled = FilmLine.Position < film.Duration - 0.001 && film.CutOff(FilmLine.Position, before: false) != null;
        syncing = was;
    }

    void ShowTime() => TimeText.Text = Ltr($"{Timeline.Clock(FilmLine.Position, exact: true)} / {Timeline.Clock(Doc.Film?.Duration ?? 0, exact: true)}");

    void ShowPlaying()
    {
        bool playing = player?.Playing == true;
        Paper.Playing = playing;
        PlayButton.Content = playing ? "\uE769" : "\uE768";
    }

    void Compressor_Click(object sender, RoutedEventArgs e)
    {
        if (reel == null) return;
        Stand();
        Paper.Commit();
        new CompressorWindow(Doc.Snapshot(), reel) { Owner = this }.ShowDialog();
    }

    void Play_Click(object sender, RoutedEventArgs e)
    {
        if (player == null) return;
        Paper.Commit();
        if (player.Playing) player.Pause(); else player.Play();
        ShowPlaying();
        ShowStatus();
    }

    void Stand()
    {
        if (player?.Playing != true) return;
        player.Pause();
        ShowPlaying();
        ShowStatus();
    }

    void Line_Sought(double played) => player?.Seek(played);

    void Line_Picked(int layer)
    {
        SelectTool(Tool.Move);
        Paper.Pick(Doc.UnitOf(layer), layer);
    }

    /// <summary>Goes a few frames on or back.</summary>
    void Step(double frames)
    {
        Stand();
        player?.Seek(FilmLine.Position + frames / (Doc.Film?.Recording?.Fps ?? 30));
    }

    void SetFilm(Film? film, object? gesture = null)
    {
        if (film == null || syncing) return;
        Paper.Commit();
        Doc.SetFilm(film, gesture);
    }

    void Split_Click(object sender, RoutedEventArgs e) => SetFilm(Doc.Film!.Split(FilmLine.Position));

    void DeletePart_Click(object sender, RoutedEventArgs e)
    {
        var film = Doc.Film!;
        int part = film.PartAt(FilmLine.Position);
        double start = film.StartOf(part);
        if (film.Without(part) is not { } rest) return;
        SetFilm(rest);
        player!.Seek(Math.Min(start, rest.Duration));
    }

    void CutBefore_Click(object sender, RoutedEventArgs e)
    {
        SetFilm(Doc.Film!.CutOff(FilmLine.Position, before: true));
        player!.Seek(0);
    }

    void CutAfter_Click(object sender, RoutedEventArgs e) => SetFilm(Doc.Film!.CutOff(FilmLine.Position, before: false));

    void LineZoom_Click(object sender, RoutedEventArgs e) => FilmLine.Zoom((string)((FrameworkElement)sender).Tag == "In" ? 1.5 : 1 / 1.5);

    void Speed_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (syncing || Doc.Film is not { } film || SpeedBox.SelectedIndex < 0) return;
        int part = film.PartAt(FilmLine.Position);
        SetFilm(film.With(part, film.Parts[part] with { Speed = Speeds[SpeedBox.SelectedIndex] }));
    }

    void Volume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (syncing || Doc.Film is not { } film) return;
        int part = film.PartAt(FilmLine.Position);
        double value = Math.Round(e.NewValue) / 100;
        // Dragging the slider is one undo step.
        SetFilm(sender == SoundVolume ? film with { Sound = value } : sender == VoiceVolume ? film with { Voice = value } : film.With(part, film.Parts[part] with { Volume = value }), $"volume {((FrameworkElement)sender).Name} {part}");
    }

    void Overlay_Click(object sender, RoutedEventArgs e) => SetFilm(Doc.Film! with { ShowClicks = ClicksBox.IsChecked == true, ShowKeys = KeysBox.IsChecked == true });

    void ZoomClicks_Click(object sender, RoutedEventArgs e)
    {
        Paper.Commit();
        Doc.ZoomOnClicks();
    }

    void Frame_Click(object sender, RoutedEventArgs e)
    {
        Stand();
        Paper.Commit();
        App.Current.OpenEditor(Doc.Still());
    }

    /// <summary>Saves the project that is open, or asks how to save.</summary>
    bool SaveVideo(bool asNew)
    {
        Stand();
        Paper.Commit();
        if (path != null && !asNew)
        {
            // A saved project is saved again without questions, unless something was covered since.
            if (Doc.HasCovers && Doc.KeepsHidden != Hidden(path) && Message.Ask(this, T("The project holds the whole recording, also what you cut out or covered."), MessageBoxImage.Warning, T("Save"), T("Cancel")) != 0) return false;
            try { ProjectFile.Save(Doc.Snapshot(), path, reel!); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Message.Show($"{T("Could not save the video.")}\n\n{e.Message}", MessageBoxImage.Error, this);
                return false;
            }
        }
        else
        {
            var dialog = new ExportDialog(Doc, reel!) { Owner = this };
            return dialog.ShowDialog() == true && AfterSaving(dialog.Saved!);
        }
        return AfterSaving(path);
    }

    /// <summary>Something was saved. True when nothing gets lost any more with the window.</summary>
    internal bool AfterSaving(string file)
    {
        HintStatus.Text = T("Saved");
        if (ProjectFile.Is(file)) path = file;
        // A GIF has no sound and few pictures, and a video saved beside an open project leaves that project as it was. Closing still asks then.
        else if (reel?.Lossless == true || path != null || Path.GetExtension(file).Equals(".gif", StringComparison.OrdinalIgnoreCase)) return false;
        if (path != null) Doc.KeepsHidden = Hidden(path);
        kept = true;
        Doc.MarkSaved();
        return true;
    }

    /// <summary>The user knows about what is covered in this file.</summary>
    (string, int) Hidden(string file) => (file.ToUpperInvariant(), Doc.CoverCount);

    /// <summary>Opens a picture, a video or a project from a file, in this window.</summary>
    /// <returns>False when the file can't be opened, which the user was told.</returns>
    internal async Task<bool> OpenFile(string file)
    {
        bool video = ProjectFile.IsVideo(file);
        try
        {
            if (video || ProjectFile.HoldsVideo(file))
            {
                // Unpacking the sound of a long video takes a moment.
                IsEnabled = false;
                Mouse.OverrideCursor = Cursors.Wait;
                try
                {
                    var (film, opened) = await Task.Run(() => video ? (null, Reel.Open(file)) : ((PaintDocument?, Reel))ProjectFile.LoadVideo(file));
                    Load(opened, film, video ? null : file, saved: true);
                }
                finally
                {
                    IsEnabled = true;
                    Mouse.OverrideCursor = null;
                }
                return true;
            }
            var picture = ProjectFile.Is(file) ? ProjectFile.Load(file) : new PaintDocument(Imaging.Load(file));
            // Formats that can be read but not written, such as .ico, are saved under a new name.
            path = Writable.Contains(Path.GetExtension(file).ToLowerInvariant()) ? file : null;
            blank = false;
            kept = true;
            SetDocument(picture);
            return true;
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or InvalidDataException or ArgumentException or OverflowException or COMException)
        {
            Message.Show($"{T(video ? "Could not open this file as a video." : "Could not open this file as a picture.")}\n\n{x.Message}", MessageBoxImage.Error, this);
            return false;
        }
    }

    /// <summary>Keys that only mean something for a video, or null.</summary>
    RoutedEventHandler? VideoKey(ModifierKeys mods, Key key)
    {
        if (reel == null) return null;
        var focus = Keyboard.FocusedElement;
        // These keys belong to a list or slider that has the focus, and Space to a button.
        bool taken = focus is ComboBox or ComboBoxItem or Slider or ListBoxItem;
        return (mods, key) switch
        {
            (ModifierKeys.None, Key.Space) when !taken && (focus is not ButtonBase || focus == PlayButton) => Play_Click,
            (ModifierKeys.Control, Key.K) => Split_Click,
            (ModifierKeys.None or ModifierKeys.Shift, Key.Left or Key.Right) when !taken && !(Paper.IsKeyboardFocused && Paper.Elements.Count > 0) => (_, _) => Step((key == Key.Left ? -1 : 1) * (mods == ModifierKeys.Shift ? 30 : 1)),
            (ModifierKeys.None, Key.Home) when !taken => (_, _) => player!.Seek(0),
            (ModifierKeys.None, Key.End) when !taken => (_, _) => player!.Seek(Doc.Film!.Duration),
            (ModifierKeys.None, Key.Delete) when FilmLine.IsKeyboardFocused && !Paper.HasPick => DeletePart_Click,
            (ModifierKeys.None, Key.F) when !taken => (_, _) => SelectTool(Tool.Focus),
            (ModifierKeys.Control, Key.W or Key.R) => (_, _) => { },
            (ModifierKeys.None, var tool) when ToolKeys.TryGetValue(tool, out var picked) && PictureTools.Contains(picked) => (_, _) => { },
            _ => null,
        };
    }
}
