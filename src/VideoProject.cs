using System.IO;
using System.IO.Compression;

namespace SnipPro;

/// <summary>Projects that hold a video: beside the drawings and cuts there is the whole recording, with its sound as files of their own.</summary>
static partial class ProjectFile
{
    /// <summary>What Windows can open as a video.</summary>
    public static readonly string[] VideoTypes = [".mp4", ".m4v", ".3gp", ".mov", ".wmv", ".avi", ".mkv", ".webm"];

    internal static IEnumerable<string> ProjectVideoTypes => VideoTypes.Append(LosslessWriter.Extension);

    public static bool IsVideo(string path) => VideoTypes.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>Whether a project holds a video. False also for files that are no projects, which then fail to load as a picture.</summary>
    public static bool HoldsVideo(string path)
    {
        if (!Is(path)) return false;
        try
        {
            using var zip = ZipFile.OpenRead(path);
            return VideoIn(zip) != null;
        }
        catch (InvalidDataException) { return false; }
    }

    static ZipArchiveEntry? VideoIn(ZipArchive zip) => ProjectVideoTypes.Select(type => zip.GetEntry(Reel.VideoStem + type)).FirstOrDefault(e => e != null);

    /// <summary>Saves a video with everything needed to go on editing it.</summary>
    public static void Save(PaintDocument film, string path, Reel reel)
    {
        string fresh = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, $"SnipPro {Path.GetRandomFileName()}");
        try
        {
            using (var zip = ZipFile.Open(fresh, ZipArchiveMode.Create))
            {
                foreach (var (name, file) in reel.Files)
                {
                    // Videos are packed already. The tracks are still open for playing.
                    using var from = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var to = zip.CreateEntry(name, name.EndsWith(".wav") ? CompressionLevel.Fastest : CompressionLevel.NoCompression).Open();
                    from.CopyTo(to);
                }
                Write(zip, film);
            }
            File.Move(fresh, path, overwrite: true);
        }
        finally { File.Delete(fresh); }
    }

    /// <exception cref="InvalidDataException">The file is damaged or not a project.</exception>
    public static (PaintDocument Film, Reel Reel) LoadVideo(string path)
    {
        string folder = Directory.CreateDirectory(Path.Combine(ImageActions.TempFolder, Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            PaintDocument film;
            using (var zip = ZipFile.OpenRead(path))
            {
                film = Read(zip, video: true);
                var picture = VideoIn(zip) ?? throw new InvalidDataException(T("The project is damaged."));
                // A few bytes in the file can stand for so many that they fill the disk.
                void Unpack(ZipArchiveEntry entry, double most)
                {
                    if (entry.Length > most) throw new InvalidDataException(T("The project is damaged."));
                    entry.ExtractToFile(Path.Combine(folder, entry.Name));
                }
                Unpack(picture, 2.0 * picture.CompressedLength + 1_000_000);
                // How long the sound may be is up to the video itself, not to what the project says about it.
                double length;
                using (var reader = new VideoReader(Path.Combine(folder, picture.Name))) length = Math.Min(reader.Length, SoundTrack.Longest);
                foreach (string name in new[] { Reel.SoundName, Reel.VoiceName }) if (zip.GetEntry(name) is { } sound) Unpack(sound, (length + 10) * SoundTrack.Rate * 4);
            }
            return Opened(film, Reel.Project(folder, film.Film!, path));
        }
        catch
        {
            ImageActions.DeleteTemp(folder);
            throw;
        }
    }

    /// <summary>Joins drawings and cuts with their video, when they belong together.</summary>
    static (PaintDocument, Reel) Opened(PaintDocument film, Reel reel)
    {
        var view = film.Film!.View;
        // Subtracted, because a sum with a number from the file can be too large for an int and then counts as negative.
        // Parts may only be very short when the video itself is, not when the project just says so.
        if (view.X <= reel.Width - view.Width && view.Y <= reel.Height - view.Height && film.Film.Length <= reel.Length + 1 && film.Film.Length >= Math.Min(Film.Least, reel.Length) / 2) return (film, reel);
        reel.Dispose();
        throw new InvalidDataException(T("The project is damaged."));
    }

    // ---- Recovery ----------------------------------------------------------------------------------------------

    public const string EditName = "edit.snippro";

    /// <summary>Notes the state of unsaved work in a folder. The files of a video lie there already.</summary>
    public static void Note(PaintDocument work, string folder)
    {
        string path = Path.Combine(Directory.CreateDirectory(folder).FullName, EditName), fresh = path + ".new";
        File.WriteAllBytes(fresh, Pack(work).ToArray());
        File.Move(fresh, path, overwrite: true);
    }

    /// <summary>Unsaved work that a crash or a power cut left in a folder. Both are null when there is none.</summary>
    public static (PaintDocument? Work, Reel? Reel) Left(string folder)
    {
        PaintDocument? work = null;
        try
        {
            string path = Path.Combine(folder, EditName);
            if (File.Exists(path)) using (var zip = ZipFile.OpenRead(path)) work = Read(zip, video: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { }
        if (work is { Film: null }) return (work, null);
        if (Reel.Left(folder, work?.Film) is not { } reel) return (null, null);
        try { return work == null ? (reel.Document(), reel) : Opened(work, reel); }
        catch (InvalidDataException) { return (null, null); }
    }
}
