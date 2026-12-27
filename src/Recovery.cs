using System.IO;
using System.Windows.Threading;

namespace SnipPro;

/// <summary>
/// Notes the unsaved work of an editor every few seconds, so that a crash or a power cut costs next to nothing. The notes are deleted
/// as soon as the work is saved or the user lets go of it.
/// </summary>
sealed class Recovery : IDisposable
{
    internal static TimeSpan Every = TimeSpan.FromSeconds(5);

    readonly Func<PaintDocument?> work;
    readonly Func<string?> folder;
    readonly string own = Path.Combine(ImageActions.TempFolder, Guid.NewGuid().ToString("N"));
    readonly DispatcherTimer timer;
    Task writing = Task.CompletedTask;
    /// <summary>What was noted last, and where.</summary>
    PaintDocument? noted;
    string? place;

    /// <param name="work">What is not saved yet, or null. The same one again as long as nothing has changed.</param>
    /// <param name="folder">Where the files of a video are, or null for a folder of its own.</param>
    public Recovery(Func<PaintDocument?> work, Func<string?> folder)
    {
        (this.work, this.folder) = (work, folder);
        timer = new DispatcherTimer(Every, DispatcherPriority.Background, (_, _) => Look(), Dispatcher.CurrentDispatcher);
    }

    internal void Look()
    {
        // A large picture may take longer than the time in between.
        if (!writing.IsCompleted) return;
        var now = work();
        if (now == null) { Forget(); return; }
        if (now == noted) return;
        noted = now;
        string to = place = folder() ?? own;
        writing = Task.Run(() =>
        {
            try { ProjectFile.Note(now, to); }
            // The next change tries again.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        });
    }

    internal void Finish() => writing.Wait();

    void Forget()
    {
        if (place == null) return;
        writing.Wait();
        try { File.Delete(Path.Combine(place, ProjectFile.EditName)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (place == own) ImageActions.DeleteTemp(own);
        (place, noted) = (null, null);
    }

    public void Dispose()
    {
        timer.Stop();
        Forget();
    }

    /// <summary>All unsaved work that the last start left behind, with its folder. That stays until the user has decided, everything else is deleted.</summary>
    public static List<(PaintDocument Work, Reel? Reel, string Folder)> Left()
    {
        var found = new List<(PaintDocument, Reel?, string)>();
        if (!Directory.Exists(ImageActions.TempFolder)) return found;
        foreach (string folder in Directory.EnumerateDirectories(ImageActions.TempFolder).ToList())
        {
            var (work, reel) = ProjectFile.Left(folder);
            if (work != null) found.Add((work, reel, folder));
            else ImageActions.DeleteTemp(folder);
        }
        return found;
    }
}
