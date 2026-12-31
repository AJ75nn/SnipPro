using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SnipPro;

/// <summary>Recording, playing, cutting and saving videos, and what came with them in version 1.4.</summary>
static partial class Tests
{
    const int ClipWidth = 320, ClipHeight = 180;
    static readonly double[] Flashes = [1, 3];

    /// <summary>A folder for the time of a test, which SnipPro takes for the temporary one.</summary>
    static void InFolder(Action<string> test)
    {
        string usual = ImageActions.TempFolder, folder = Directory.CreateTempSubdirectory("SnipPro").FullName;
        ImageActions.TempFolder = Path.Combine(folder, "temp");
        try { test(folder); }
        catch (Exception e) { Check(false, e.ToString()); }
        ImageActions.TempFolder = usual;
        Directory.Delete(folder, true);
    }

    /// <summary>Four seconds of blue with a red corner at the top left. At 1 and 3 seconds it flashes white and beeps for a tenth of a second.</summary>
    static string Clip(string folder, bool sound = true, string name = "clip.mp4")
    {
        string path = Path.Combine(folder, name);
        using var writer = VideoWriter.Create(path, ClipWidth, ClipHeight, 30, 1_000_000, sound);
        for (int i = 0; i < 120; i++)
        {
            double time = i / 30.0;
            bool flash = Flashes.Any(f => i >= f * 30 && i < f * 30 + 3);
            var pixels = new byte[ClipWidth * ClipHeight * 4];
            for (int p = 0; p < pixels.Length; p += 4)
            {
                bool corner = p / 4 % ClipWidth < 80 && p / 4 / ClipWidth < 60;
                (pixels[p], pixels[p + 1], pixels[p + 2]) = flash ? ((byte)255, (byte)255, (byte)255) : corner ? ((byte)0, (byte)0, (byte)220) : ((byte)200, (byte)60, (byte)0);
            }
            writer.Add(pixels, time, 1 / 30.0);
            if (sound) writer.Add(Beep(i * 1600L, 1600, flash), 1600, time);
        }
        writer.Finish();
        return path;
    }

    /// <summary>A clip that claims another length. It is given in parts of a second, as the file has it.</summary>
    /// <param name="late">Lets the first frame begin this much later, in 30000 parts of a second. Only for a clip without sound.</param>
    static byte[] Claiming(byte[] clip, uint perSecond, uint length, uint late = 0)
    {
        clip = [.. clip];
        // The list with the times lies at the end of the file, behind the pictures.
        int Find(string box) => clip.AsSpan().LastIndexOf(System.Text.Encoding.ASCII.GetBytes(box));
        void Put(int at, uint value) => System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(clip.AsSpan(at), value);
        Put(Find("mvhd") + 16, perSecond);
        Put(Find("mvhd") + 20, length);
        if (late == 0) return clip;
        // One more box says how much later than its turn each frame shows. All boxes around it grow by its 24 bytes.
        foreach (string box in new[] { "moov", "trak", "mdia", "minf", "stbl" }) Put(Find(box) - 4, System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(clip.AsSpan(Find(box) - 4)) + 24);
        int at = Find("stss") - 4;
        clip = [.. clip[..at], 0, 0, 0, 24, .. "ctts"u8, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 120, 0, 0, 0, 0, .. clip[at..]];
        Put(at + 20, late);
        return clip;
    }

    /// <summary>
    /// Five seconds of blue at four frames a second, white from 2 to 3 seconds. It is in fragments, as programs write it that must not lose all when they crash,
    /// and says nowhere how long it is. Windows can't write such files, so this one is from ffmpeg: color=c=blue:s=64x64:r=4:d=5 with a white drawbox, libx264 without
    /// B-frames, -movflags frag_keyframe+empty_moov+default_base_moof+skip_trailer.
    /// </summary>
    static byte[] Endless() => Convert.FromBase64String("""
        AAAAHGZ0eXBpc281AAACAGlzbzVpc282bXA0MQAAAsttb292AAAAbG12aGQAAAAAAAAAAAAAAAAAAAPoAAAAAAABAAABAAAAAAAAAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAEAAAAAAAAAA
        AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAACAAAB8nRyYWsAAABcdGtoZAAAAAMAAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAEAAAAAAQAAA
        AEAAAAAAAY5tZGlhAAAAIG1kaGQAAAAAAAAAAAAAAAAAAEAAAAAAAFXEAAAAAAAtaGRscgAAAAAAAAAAdmlkZQAAAAAAAAAAAAAAAFZpZGVvSGFuZGxlcgAAAAE5bWluZgAAABR2bWhkAAAAAQAAAAAAAAAAAAAA
        JGRpbmYAAAAcZHJlZgAAAAAAAAABAAAADHVybCAAAAABAAAA+XN0YmwAAACtc3RzZAAAAAAAAAABAAAAnWF2YzEAAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAAAQABAAEgAAABIAAAAAAAAAAEMTGF2YyBsaWJ4MjY0
        AAAAAAAAAAAAAAAAAAAAAAAAAAAY//8AAAA3YXZjQwFkAAr/4QAZZ2QACqxMIiE2AiAAAAMAIAAAAwEB4kTCMAEAB2joQwRLIsD9+PgAAAAAEHBhc3AAAAABAAAAAQAAABBzdHRzAAAAAAAAAAAAAAAQc3RzYwAA
        AAAAAAAAAAAAFHN0c3oAAAAAAAAAAAAAAAAAAAAQc3RjbwAAAAAAAAAAAAAAKG12ZXgAAAAgdHJleAAAAAAAAAABAAAAAQAAAAAAAAAAAAAAAAAAAD11ZHRhAAAANW1ldGEAAAAAAAAAIWhkbHIAAAAAAAAAAG1k
        aXJhcHBsAAAAAAAAAAAAAAAACGlsc3QAAAC4bW9vZgAAABBtZmhkAAAAAAAAAAEAAACgdHJhZgAAABx0ZmhkAAIAOAAAAAEAABAAAAAAKAEBAAAAAAAUdGZkdAEAAAAAAAAAAAAAAAAAAGh0cnVuAAACBQAAABQA
        AADAAgAAAAAAACgAAAAOAAAAEgAAABMAAAATAAAAFAAAABQAAAAVAAAAKQAAABYAAAAWAAAAFwAAACEAAAAYAAAAGQAAABkAAAAZAAAAGQAAABkAAAAZAAAB7m1kYXQAAAAkZYiCAl/+21vzLKpSiq0ORvowkv1w
        6sva+BkJt0dEOC4DWD2jAAAACkGaHYgl//6M02AAAAAOQZor8EGTKYQS//6M02EAAAAPQZo5PBB5MpgQS//+jNNgAAAAD0GaSXwQfkymAQS//ozTYQAAABBBmlm8EH+TKYAQS//+jNNhAAAAEEGaafwQf+TKYAEE
        f/44jcEAAAARQZp4jwQf/kymAAQQ//3xrYEAAAAlQZqInwQf/5MpgABBL8Foa4FNcwG70u9NROVuGVgVffXmqXX9wAAAABJBmpivBB//5MpgAAQS//6M02AAAAASQZqovwQf//kymAAAQS/+jNNhAAAAE0GauM8E
        H//+TKYAAAQS//6M02AAAAAdQZrI3wQf//+QxoLgCAwfAOgHwdAAAAQS//6M02AAAAAUQZrY7wQf///kymAAAAQS//6M02EAAAAVQZro/wQf///5MpgAAAMAQS/+jNNhAAAAFUGa94IP////JlMAAAMAAgl//ozT
        YQAAABVBmweCD////yZTAAADAAIJf/6M02AAAAAVQZsXgg////8mUwAAAwACCX/+jNNgAAAAFUGbJ4IP////JlMAAAMAAgj//jiNwQAAABVBmzeCD////yZTAAADAAIIf/3xrYA=
        """);

    /// <summary>A single frame, which lasts a thirtieth of a second.</summary>
    static string Moment(string folder, string name = "moment.mp4")
    {
        string path = Path.Combine(folder, name);
        using var writer = VideoWriter.Create(path, ClipWidth, ClipHeight, 30, 1_000_000, sound: false);
        writer.Add(new byte[ClipWidth * ClipHeight * 4], 0, 1 / 30.0);
        writer.Finish();
        return path;
    }

    static short[] Beep(long at, int count, bool on = true) => [.. Enumerable.Range(0, count).SelectMany(i => (short)(on ? 12000 * Math.Sin((at + i) * 2 * Math.PI * 1000 / SoundTrack.Rate) : 0) is var s ? new[] { s, s } : [])];

    static Color PixelOf(BitmapSource image, int x, int y) => Imaging.Pixels(image)[y * image.PixelWidth + x] is var p ? Color.FromRgb((byte)(p >> 16), (byte)(p >> 8), (byte)p) : default;

    static bool IsWhite(Color c) => c.R > 180 && c.G > 180 && c.B > 180;

    /// <summary>When a video turns white, in seconds.</summary>
    static string FlashesIn(string path)
    {
        using var reader = new VideoReader(path);
        var found = new List<double>();
        bool was = false;
        for (double time = 0; time < reader.Length; time += 1 / 30.0)
        {
            bool now = IsWhite(PixelOf(reader.FrameAt(time), reader.Width * 3 / 4, reader.Height * 3 / 4));
            if (now && !was) found.Add(time);
            was = now;
        }
        return Moments(found);
    }

    /// <summary>Everything in the clip happens at half seconds. A frame or two beside them is fine, more is not.</summary>
    static string Moments(IEnumerable<double> found) => string.Join(" ", found.Select(f => (Math.Abs(f - Math.Round(f * 2) / 2) < 0.07 ? Math.Round(f * 2) / 2 : f).ToString("0.0##", System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>When a track gets loud, in seconds.</summary>
    static string BeepsIn(SoundTrack? track)
    {
        if (track == null) return "silent";
        var found = new List<double>();
        var block = new short[SoundTrack.Rate / 100 * 2];
        int quiet = 100;
        for (long at = 0; at < track.Samples; at += block.Length / 2)
        {
            track.Read(at, block);
            bool loud = block.Max(s => Math.Abs((int)s)) > 2500;
            // The packing of the sound shifts it by a few hundredths.
            if (loud && quiet > 5) found.Add((double)at / SoundTrack.Rate - 0.02);
            quiet = loud ? 0 : quiet + 1;
        }
        return Moments(found);
    }

    // ---- Cutting ------------------------------------------------------------------------------------------------

    static void Films()
    {
        var film = new Film(10, 640, 360, [], []);
        string Parts(Film? f) => f == null ? "none" : string.Join(" ", f.Parts.Select(p => FormattableString.Invariant($"{p.From:0.##}-{p.To:0.##}{(p.Speed == 1 ? "" : $"x{p.Speed}")}")));
        Same((Parts(film), film.Duration), ("0-10", 10.0), "a new film is one part");
        var cut = film.Split(3)!.Split(6)!;
        Same(Parts(cut), "0-3 3-6 6-10", "split twice");
        Same(Parts(film.Split(0.05)), "none", "no part is too short to grab");
        cut = cut.Without(1)!;
        Same((Parts(cut), cut.Duration), ("0-3 6-10", 7.0), "the middle is cut out");
        cut = cut.With(1, cut.Parts[1] with { Speed = 2 });
        Same((cut.Duration, cut.ToRecorded(1), cut.ToRecorded(3), cut.ToRecorded(4), cut.ToRecorded(99)), (5.0, 1.0, 6.0, 8.0, 10.0), "times of the finished video in the recording");
        Same((cut.ToPlayed(1), cut.ToPlayed(4), cut.ToPlayed(8), cut.ToPlayed(10)), (1.0, 3.0, 4.0, 5.0), "and the other way round. What was cut out lies at the cut");
        Same((cut.PartAt(0), cut.PartAt(2.99), cut.PartAt(3), cut.PartAt(5)), (0, 0, 1, 1), "which part plays");
        Same((Parts(cut.Trim(0, true, 9)), Parts(cut.Trim(1, false, 1)), Parts(cut.Trim(1, true, 1)), Parts(cut.Trim(0, false, -4))), ("0-6 6-10x2", "0-3 3-10x2", "0-3 6-6.1x2", "0-3 6-10x2"), "a part ends at its neighbours and at the ends of the recording");
        Same((Parts(cut.CutOff(4, before: true)), Parts(cut.CutOff(4, before: false)), Parts(cut.CutOff(2, before: false))), ("8-10x2", "0-3 6-8x2", "0-2"), "all before or after a moment is cut off");
        Same(Parts(film.Without(0)), "none", "one part always stays");
        var brief = new Film(0.03, 640, 360, [], []);
        Same((Parts(brief.Trim(0, true, 0.01)), Parts(brief.Trim(0, true, 9)), Parts(brief.Trim(0, false, 0.02)), Parts(brief.Trim(0, false, -4))), ("0-0.03", "0-0.03", "0-0.03", "0-0.03"), "a video that is too short to trim stays whole");
        var tight = film with { Parts = [new Part(0, 3), new Part(3, 3.06), new Part(3.06, 10)] };
        Same((Parts(tight.Trim(1, true, 3.01)), Parts(tight.Trim(1, false, 3.05))), ("0-3 3-3.06 3.06-10", "0-3 3-3.06 3.06-10"), "and so does a short part between its neighbours");

        // Zooms.
        var area = new Rect(0, 0, 640, 360);
        Layer Zoom(double from, double to, Rect box) => new("Zoom", null, new Mark { Tool = Tool.Focus, Shape = ShapeKind.Rectangle, Points = [box.TopLeft, box.BottomRight] }, From: from, To: to);
        var zoom = Zoom(2, 6, new Rect(320, 180, 320, 180));
        Same((Film.Camera(area, [zoom], 1), Film.Camera(area, [zoom], 4), Film.Camera(area, [zoom], 6)), (area, new Rect(320, 180, 320, 180), area), "it zooms in and back out");
        Check(Film.Camera(area, [zoom], 2.3) is { Width: > 330 and < 630 }, "gently");
        Same(Film.Camera(area, [Zoom(0, 9, new Rect(600, -20, 100, 20))], 4), new Rect(540, 0, 100, 56.25), "what sticks out is moved in, and the view keeps the shape of the video");
        Same(Film.Camera(area, [zoom with { Visible = false }], 4), area, "a hidden zoom does nothing");

        film = new Film(20, 640, 360, [new(2, new Point(100, 100)), new(3, new Point(110, 120)), new(12, new Point(600, 300)), new(13, new Point(900, 300))], []);
        var zooms = film.ZoomsOnClicks(area, default).ToList();
        Same((zooms.Count, zooms[0].From < 2 && zooms[0].To > 3, zooms[1].Mark!.Frame), (2, true, new Rect(320, 180, 320, 180)), "clicks close to each other share a zoom, and those beside the picture have none");

        // Sizes of the saved video.
        var doc = new PaintDocument(Noise(641, 361));
        Same((new ExportChoice(false, 0.5, 30).SizeOf(doc), new ExportChoice(true, 0.5, 10).SizeOf(doc)), ((320, 180), (320, 180)), "videos have even sides");
    }

    static void FilmDocument()
    {
        var frame = Noise(640, 360);
        var doc = new PaintDocument(frame, new Film(10, 640, 360, [], []));
        doc.ShowFrame(frame, 4);
        doc.Add(new Mark { Tool = Tool.Shape, Shape = ShapeKind.Rectangle, Points = [new Point(10, 10), new Point(60, 60)] });
        Same((doc.Layers[1].From, doc.Layers[1].To), (4.0, 7.0), "a drawing appears at the moment that shows and stays for a while");
        doc.Add(Mark.Redaction(Cover.Solid, new Point(100, 100)).With(m => m.Points = [new Point(100, 100), new Point(200, 200)]));
        Same((doc.Layers[2].From, doc.Layers[2].To), (null, null), "a redacted area is there all the time");
        string Shown() => string.Join(" ", doc.Seen.Select((l, i) => (l, i)).Where(x => x.l.Visible).Select(x => x.i));
        Same((Shown(), doc.ElementAt(new Point(10, 30), 3)), ("0 1 2", 1), "everything shows now");
        var other = Noise(640, 360);
        doc.ShowFrame(other, 8);
        Same((Shown(), doc.ElementAt(new Point(10, 30), 3), doc.Seen[0].Image == other), ("0 2", -1, true), "later the drawing is gone, can't be picked, and another frame shows");
        Check(!doc.CanRedo && doc.Layers[1].Visible, "showing a frame is no edit");
        Same(doc.Still().Layers.Count, 2, "a picture of this moment has only what shows");
        doc.Undo();
        doc.Undo();
        Check(!doc.CanUndo, "the two drawings were the only steps");

        doc.ShowFrame(frame, 1);
        doc.Crop(new Int32Rect(100, 50, 400, 200));
        Same((doc.Width, doc.Height, doc.Film!.View, doc.Seen[0].Image!.PixelWidth), (400, 200, new Int32Rect(100, 50, 400, 200), 400), "a cropped video shows that part of every frame");
        doc.Crop(new Int32Rect(10, 10, 100, 100));
        Same(doc.Film.View, new Int32Rect(110, 60, 100, 100), "cropped again");
        Check(Imaging.Pixels(doc.Flatten()).SequenceEqual(Imaging.Pixels(Imaging.Crop(frame, new Int32Rect(110, 60, 100, 100)))), "with the right pixels");
        doc.Undo();
        doc.Undo();
        Same((doc.Width, doc.Film.View), (640, new Int32Rect(0, 0, 640, 360)), "undo brings it all back");

        // The canvas must leave the video alone.
        var paper = new CanvasView { Doc = doc, Tool = Tool.Select };
        Move(paper, new Point(100, 100), new Point(300, 200));
        Move(paper, new Point(150, 150), new Point(200, 180));
        paper.Delete();
        Same(doc.Layers.Count, 1, "nothing can be cut out of the picture");
        paper.Pick(0);
        paper.DeleteLayers();
        Same(doc.Layers.Count, 1, "and the video itself can't be deleted");
        paper.Paste(Noise(2000, 1000), default);
        Same((doc.Width, doc.Marks.Single().Bounds.Size), (640, new Size(640, 320)), "a large picture is made to fit");
        paper.Tool = Tool.Focus;
        Move(paper, new Point(100, 100), new Point(200, 110));
        Same((doc.Layers[1].Mark!.IsFocus, doc.Layers[1].Mark!.Frame), (true, new Rect(100, 100, 100, 56)), "a zoom has the shape of the video and lies right above it");
        paper.Tool = Tool.Move;
        paper.Press(new Point(-7, 180));
        paper.MoveTo(new Point(-60, 180));
        paper.Release();
        Same(doc.Width, 640, "the paper has no grips");
        paper.Turn(Turn.Right);
        Check(doc.Width == 640, "a video is not turned");
        var picture = new CanvasView { Doc = new PaintDocument(Noise(100, 100)) };
        picture.Paste([doc.Layers[1]], default);
        Same(picture.Doc.Layers.Count, 1, "a zoom can't be pasted into a picture");
    }

    static void TimelineMouse() => InFolder(folder =>
    {
        using var reel = Reel.Open(Clip(folder, sound: false));
        var doc = reel.Document();
        doc.ShowFrame(reel.First, 1);
        doc.Add(new Mark { Tool = Tool.Text, Text = "Hi", Points = [new Point(10, 10)] });
        doc.SetTimes(1, 1, 2);
        var line = new Timeline();
        // 4 seconds on 832 pixels: 200 for each, after 16 on the left.
        LayOut(new Grid { Children = { line } }, new Size(834, 300));
        line.Load(doc, reel);
        LayOut((FrameworkElement)line.Parent, new Size(834, 300));
        double sought = -1;
        int picked = -1;
        line.Sought += s => line.Position = sought = s;
        line.Picked += p => picked = p;
        void Pull(double x, double y, double by, bool free = true) { line.Press(new Point(x, y)); line.MoveTo(new Point(x + by, y), free); line.Release(); }
        string Times() => FormattableString.Invariant($"{doc.Layers[1].From:0.00}-{doc.Layers[1].To:0.00}");
        line.Press(new Point(416, 40));
        line.Release();
        Same(Math.Round(sought, 2), 2.0, "a click goes to that moment");
        const double bar = 26 + 44 + 24 + 4 + 10;
        Pull(300, bar, 100);
        Same((Times(), picked), ("1.50-2.50", 1), "a bar is moved and picked");
        Pull(317, bar, -80);
        Same(Times(), "1.10-2.50", "its beginning");
        Pull(515, bar, 40);
        Same(Times(), "1.10-2.70", "its end");
        Pull(400, bar, 1);
        Same(Times(), "1.10-2.70", "a shaky click changes nothing");
        line.Position = 3;
        Pull(555, bar, 57, free: false);
        Same(Times(), "1.10-3.00", "it snaps to the moment that shows");
        Pull(400, bar, 900);
        Same(Times(), "2.10-4.00", "and stops at the end");
        line.Press(new Point(500, bar), 2);
        line.Release();
        Same(Times(), "0.00-4.00", "a double click makes it last for the whole video");
        for (int i = 0; i < 6; i++) doc.Undo();
        Same(Times(), "1.00-2.00", "each drag is one step to undo");

        var bounds = new Size(834, 300);
        Same((line.LeftEdge, line.RightEdge), (16.0, 816.0), "both handles fit exactly outside the uncut frames");
        line.Press(new Point(8, 50));
        line.MoveTo(new Point(108, 50));
        LayOut((FrameworkElement)line.Parent, bounds);
        Same((line.LeftEdge, line.RightEdge, line.HeadX), (116.0, 816.0, 116.0), "left grip follows the pointer and the right edge stays fixed during a drag");
        line.MoveTo(new Point(208, 50));
        line.Release();
        LayOut((FrameworkElement)line.Parent, bounds);
        Same((doc.Film!.Parts.Single(), Math.Round(sought, 2)), (new Part(1, 4), 0.0), "the beginning is trimmed, and its frame shows");
        Same((line.LeftEdge, line.RightEdge), (216.0, 816.0), "left grip stays where released");
        Pull(824, 50, -200);
        LayOut((FrameworkElement)line.Parent, bounds);
        Same((line.LeftEdge, line.RightEdge), (216.0, 616.0), "right grip moves independently");
        Same(Math.Round(doc.Film.Parts.Single().To, 1), 3.0, "the end is trimmed");
        Pull(416, 40, 0);
        Same(sought, 1.0, "seeking subtracts the trimmed start");
        Pull(208, 50, -200);
        Pull(624, 50, 200);
        Same((line.LeftEdge, line.RightEdge), (16.0, 816.0), "both handles can restore the source");
        doc.Undo();
        Same((line.LeftEdge, line.RightEdge), (16.0, 616.0), "undo restores only the moved edge");
        doc.SetFilm(doc.Film with { Parts = [new Part(0, 4, 2)] });
        LayOut((FrameworkElement)line.Parent, bounds);
        Pull(8, 60, 200);
        Same((line.LeftEdge, line.RightEdge, doc.Film.Parts[0].From), (216.0, 816.0, 1.0), "double speed still follows the pointer");
        doc.SetFilm(doc.Film with { Parts = [new Part(0, 1), new Part(3, 4)] });
        doc.SetTimes(1, 0.5, 3.5);
        LayOut((FrameworkElement)line.Parent, new Size(834, 300));
        Pull(300, bar, (line.Edges(0).End - line.Edges(0).Start) / 10);
        Same(Times(), "0.60-3.60", "over a cut a bar moves in the time of the finished video");
        var split = reel.Document().Film!.Split(2)!;
        doc.SetFilm(split);
        LayOut((FrameworkElement)line.Parent, bounds);
        var left = line.Edges(0);
        var right = line.Edges(1);
        Check(right.Start - left.End > 32, "a separate pair of grips fits at the cut");
        double[] Edges() => [line.Edges(0).Start, line.Edges(0).End, line.Edges(1).Start, line.Edges(1).End];
        foreach (int edge in new[] { 1, 2, 0, 3 })
        {
            var expected = Edges();
            double by = edge % 2 == 0 ? 45 : -45;
            Pull(expected[edge] + (by > 0 ? -8 : 8), 54, by);
            LayOut((FrameworkElement)line.Parent, bounds);
            expected[edge] += by;
            Check(Edges().Zip(expected).All(pair => Math.Abs(pair.First - pair.Second) < 0.001), $"grip {edge} moves alone");
        }
        Check(doc.Film.Parts[0].To < 2 && doc.Film.Parts[1].From > 2, "each side of a split has its own cut");
        for (int i = 0; i < 4; i++) doc.Undo();
        Same((line.Edges(0), line.Edges(1)), (left, right), "undo restores all four grips");
        var three = split.Split(3)!;
        doc.SetFilm(three.With(1, three.Parts[1] with { Speed = 1.5 }));
        LayOut((FrameworkElement)line.Parent, bounds);
        var outer = (line.Edges(0), line.Edges(2));
        var middle = line.Edges(1);
        Pull(middle.Start - 8, 60, 25);
        Pull(middle.End + 8, 60, -35);
        LayOut((FrameworkElement)line.Parent, bounds);
        Same((line.Edges(0), line.Edges(2)), outer, "trimming the middle segment leaves both neighbours in place");
        Check(Math.Abs(line.Edges(1).Start - middle.Start - 25) < 0.001 && Math.Abs(line.Edges(1).End - middle.End + 35) < 0.001,
            "the middle segment has two independent handles at 1.5x speed");
        line.Load(null, null);
    });

    // ---- Files --------------------------------------------------------------------------------------------------

    static void VideoFiles() => InFolder(folder =>
    {
        string clip = Clip(folder);
        Console.WriteLine("H.264 hardware MFTs: " + string.Join(", ", VideoAcceleration.Encoders));
        using (var reader = new VideoReader(clip))
        {
            Same((reader.Width, reader.Height, Math.Round(reader.Length, 1)), (ClipWidth, ClipHeight, 4.0), "the size and length of a video");
            Check(PixelOf(reader.FrameAt(0), 20, 20) is { R: > 150, B: < 80 } && PixelOf(reader.FrameAt(0), 300, 160) is { B: > 130, R: < 80 }, "the right way up, with the right colors");
            foreach (double time in new[] { 1.05, 0.5, 3.05, 2.0, 1.0, 3.95, 0 }) Same(IsWhite(PixelOf(reader.FrameAt(time), 200, 100)), Flashes.Any(f => time >= f && time < f + 0.1), $"the frame at {time}, forwards and backwards");
        }
        Same(FlashesIn(clip), "1.0 3.0", "every flash is found");

        using var reel = Reel.Open(clip);
        Same((BeepsIn(reel.Sound), reel.Name, reel.Own), ("1.0 3.0", "clip.mp4", false), "the sound of a video");
        string Saved(Func<Film, Film> change, ExportChoice? choice = null, Action<PaintDocument>? draw = null, string name = "saved.mp4")
        {
            var doc = reel.Document();
            doc.ShowFrame(reel.First, 0);
            doc.SetFilm(change(doc.Film!));
            draw?.Invoke(doc);
            string path = Path.Combine(folder, name);
            FilmExport.Save(doc, reel, path, choice ?? ExportChoice.Whole);
            return path;
        }
        (string, string, double) Heard(string path)
        {
            string wav = Path.Combine(folder, Guid.NewGuid() + ".wav");
            using var track = SoundTrack.FromVideo(path, wav);
            using var reader = new VideoReader(path);
            return (FlashesIn(path), BeepsIn(track), Math.Round(reader.Length, 1));
        }
        Check(File.ReadAllBytes(Saved(f => f)).SequenceEqual(File.ReadAllBytes(clip)), "without a change the file is copied as it is");
        Same(Heard(Saved(f => f with { Parts = [new Part(0.5, 1.5), new Part(2.5, 4)] })), ("0.5 1.5", "0.5 1.5", 2.5), "picture and sound are cut together");
        Same(Heard(Saved(f => f with { Parts = [new Part(0, 2, 2), new Part(2, 4, 0.5)] })), ("0.5 3.0", "0.5 3.0", 5.0), "faster and slower parts keep them together");
        Same(Heard(Saved(f => f with { Parts = [new Part(0, 2, Volume: 0), new Part(2, 4)] })), ("1.0 3.0", "3.0", 4.0), "a part without sound");
        Same(Heard(Saved(f => f with { Sound = 0 })), ("1.0 3.0", "", 4.0), "the whole video without sound");

        var export = new ExportDialog(reel.Document(), reel);
        Same(export.Choice, ExportChoice.Whole, "automatic export keeps the original recording");
        ((ComboBox)export.FindName("RateBox")).SelectedIndex = 2;
        Same(export.Choice.Bitrate(reel.Document()), 2_000_000, "explicit MP4 bitrate");
        Check(((TextBlock)export.FindName("Note")).Text.Length > 0, "MP4 size estimate");
        string compressed = Saved(f => f, export.Choice, name: "compressed.mp4");
        Check(new FileInfo(compressed).Length > 0, "custom bitrate writes a video");
        var mobile = Saved(f => f, new ExportChoice(false, 1, 30, TargetKbps: 400), name: "mobile.3gp");
        Same(Heard(mobile), ("1.0 3.0", "1.0 3.0", 4.0), "3GP keeps audio and video in sync");
        string drawn = Saved(f => f, new ExportChoice(false, 0.5, 15), doc =>
        {
            doc.Add(new Mark { Tool = Tool.Shape, Shape = ShapeKind.Rectangle, Color = Colors.Lime, Fill = Colors.Lime, Points = [new Point(200, 100), new Point(300, 160)] });
            doc.SetTimes(1, 1.5, 2.5);
        });
        using (var reader = new VideoReader(drawn))
        {
            Same((reader.Width, reader.Height), (ClipWidth / 2, ClipHeight / 2), "half the size");
            bool Green(double time) => PixelOf(reader.FrameAt(time), 125, 65) is { G: > 180, B: < 100 };
            Same((Green(1.3), Green(1.7), Green(2.3), Green(2.7)), (false, true, true, false), "a drawing shows for its time only");
        }
        string zoomed = Saved(f => f, null, doc => { doc.Add(new Mark { Tool = Tool.Focus, Shape = ShapeKind.Rectangle, Points = [new Point(0, 0), new Point(80, 45)] }); doc.SetTimes(1, 0, 4); });
        using (var reader = new VideoReader(zoomed)) Check(PixelOf(reader.FrameAt(2), 300, 170) is { R: > 150, B: < 80 }, "the corner fills the picture when zoomed in on");

        string gif = Saved(f => f with { Parts = [new Part(0.5, 3.5)] }, new ExportChoice(true, 0.5, 10), name: "saved.gif");
        using (var file = File.OpenRead(gif))
        {
            var decoder = BitmapDecoder.Create(file, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            int Delay(BitmapFrame f) => (ushort)((BitmapMetadata)f.Metadata).GetQuery("/grctlext/Delay");
            Same((decoder.Frames[0].PixelWidth, decoder.Frames.Sum(Delay)), (ClipWidth / 2, 300), "a GIF plays as long as the video");
            Check(decoder.Frames.Count is >= 5 and < 20, $"frames that are the same are joined: {decoder.Frames.Count}");
            Same(System.Text.Encoding.ASCII.GetString((byte[])((BitmapMetadata)decoder.Metadata).GetQuery("/appext/Application")), "NETSCAPE2.0", "and over and over");
        }

        var stop = new CancellationTokenSource();
        string half = Path.Combine(folder, "half.mp4");
        try { FilmExport.Save(reel.Document(), reel, half, new ExportChoice(false, 0.75, 30), part => { if (part > 0.2) stop.Cancel(); }, stop.Token); Check(false, "it can be cancelled"); }
        catch (OperationCanceledException) { Check(!File.Exists(half) && Directory.GetFiles(folder, "SnipPro *").Length == 0, "a cancelled video leaves nothing"); }
    });

    /// <summary>How long a video is comes from the file, which can claim anything.</summary>
    static void VideoLengths() => InFolder(folder =>
    {
        byte[] clip = File.ReadAllBytes(Clip(folder, sound: false));
        string path = Path.Combine(folder, "claims.mp4");
        double? Opened(Func<double> open) { try { return Math.Round(open(), 3); } catch (InvalidDataException) { return null; } }
        double? Read() => Opened(() => { using var reader = new VideoReader(path); return reader.Length; });
        double? Open() => Opened(() => { using var reel = Reel.Open(path); return reel.Document().Film!.Length; });
        foreach (var (what, bytes) in new[] { ("less than nothing", Claiming(clip, 30_000, 15_000, late: 30_000)), ("more than a project may hold", Claiming(clip, 1, 1_000_000)), ("a hundred years", Claiming(clip, 1, uint.MaxValue)) })
        {
            File.WriteAllBytes(path, bytes);
            Same((Read(), Open()), (null, null), $"a video that lasts {what} is refused");
            try { using var alone = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None); Check(true, "let go of"); }
            catch (IOException) { Check(false, $"a refused video that lasts {what} is let go of"); }
            File.Delete(path);
        }
        Check(!Directory.EnumerateDirectories(ImageActions.TempFolder).Any(), "and leaves nothing behind");

        File.WriteAllBytes(path, Claiming(clip, 30_000, 150_000, late: 30_000));
        Same((Read(), Open(), FlashesIn(path)), (4.0, 4.0, "1.0 3.0"), "a video that begins late counts from its first frame");
        File.WriteAllBytes(path, Claiming(clip, 1, 50_000));
        Same((Read(), Open()), (50_000.0, 50_000.0), "a silent video may be longer than sound can be");
        File.Delete(path);
        File.Move(Moment(folder), path);
        Same((Read(), Open()), (0.033, 0.033), "a single frame is a video too");

        // What is refused for another reason has to be let go of too.
        void LetGo(string what, string file)
        {
            try { new VideoReader(file).Dispose(); Check(false, $"{what} is refused"); }
            catch (Exception e) when (e is InvalidDataException or System.Runtime.InteropServices.COMException) { }
            try { using var alone = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None); Check(true, "let go of"); }
            catch (IOException) { Check(false, $"{what} is let go of"); }
        }
        string heard = Path.Combine(folder, "sound.wav");
        using (var track = SoundTrack.Create(heard)) { track.Put(0, Beep(0, 4800)); track.Finish(); }
        LetGo("sound without a picture", heard);
        byte[] frames = Endless();
        string none = Path.Combine(folder, "none.mp4");
        File.WriteAllBytes(none, frames[..(frames.AsSpan().IndexOf("moof"u8) - 4)]);
        LetGo("a video without frames", none);

        // Files in fragments often don't say how long they are, although all frames are there.
        string Whites(params double[] times)
        {
            using var reader = new VideoReader(path);
            return string.Join(" ", times.Select(t => IsWhite(PixelOf(reader.FrameAt(t), reader.Width * 3 / 4, reader.Height * 3 / 4)) ? 1 : 0));
        }
        File.WriteAllBytes(path, Claiming(clip, 1, 0));
        Same((Read(), Open(), FlashesIn(path)), (4.0, 4.0, "1.0 3.0"), "a video that claims to last nothing is as long as its frames");
        Same(Whites(0, 3.95, 3.05, 0.5, 1.05, 0), "0 0 1 0 1 0", "and shows any of them, though Windows does not jump to a time beyond what it claims");
        File.WriteAllBytes(path, Claiming(clip, 30_000, 30_000, late: 30_000));
        Same((Read(), FlashesIn(path)), (4.0, "1.0 3.0"), "so is one that only tells when its last fragment begins");
        File.WriteAllBytes(path, Endless());
        Same((Read(), Open(), FlashesIn(path)), (5.0, 5.0, "2.0"), "and one that says nothing about it");
        Same(Whites(0, 4.9, 2.1, 1.9, 2.9, 0), "0 0 1 0 1 0", "whose frames can be seen in any order too");
        string taken = Path.Combine(folder, "taken.mp4");
        VideoWriter.AddSound(path, taken, 0, (_, _) => { });
        Same((VideoWriter.CountFrames(taken), FlashesIn(taken)), (20, "2.0"), "and taken over as they are, from the first to the last");
        using (var stop = new CancellationTokenSource())
        using (var reader = new VideoReader(path, stop: stop.Token))
        {
            stop.Cancel();
            try { reader.FrameAt(4.9); Check(false, "a search for a frame can be stopped"); }
            catch (OperationCanceledException) { Check(true, "stopped"); }
        }
        File.WriteAllBytes(path, Endless()[..^300]);
        Check(Read() is null or > 0 and < 5, "one that was cut off is refused or shorter");
        File.Delete(path);
    });

    static void SoundTracks() => InFolder(folder =>
    {
        using (var track = SoundTrack.Create(Path.Combine(folder, "a.wav")))
        {
            track.Put(0.5, Beep(0, 4800));
            Same(track.Samples, (long)(0.6 * SoundTrack.Rate), "silence fills the time in which nothing played");
            track.Put(0.61, Beep(0, 4800));
            Same(track.Samples, (long)(0.7 * SoundTrack.Rate), "a clock that is a little off is not corrected");
            track.Put(1.0, Beep(0, 4800));
            Same(track.Samples, (long)(1.1 * SoundTrack.Rate), "a real gap is");
            track.Put(0.9, Beep(0, 9600));
            Same(track.Samples, (long)(1.1 * SoundTrack.Rate), "what is there already is not put in twice");
            track.FillTo(2);
            track.Finish();
        }
        using (var again = SoundTrack.Open(Path.Combine(folder, "a.wav"))!) Same((again.Samples, BeepsIn(again)), (2L * SoundTrack.Rate, "0.5 1.0"), "opened again");
        Check(SoundTrack.Open(Path.Combine(folder, "none.wav")) == null, "no file, no sound");
        Same(string.Join(" ", SoundTrack.Even([0, 100, 200, 300], 1, SoundTrack.Rate / 2)), "0 0 50 50 100 100 150 150 200 200 250 250 300 300 300 300", "one side with half the rate");

        var clock = new RecordClock();
        Same((clock.Now, clock.At(System.Diagnostics.Stopwatch.GetTimestamp() * 10_000_000 / System.Diagnostics.Stopwatch.Frequency)), (0.0, null), "a clock that was not started");
        clock.Run();
        Thread.Sleep(60);
        clock.Pause();
        double stood = clock.Now;
        Thread.Sleep(60);
        Same(clock.Now, stood, "it stands still during a pause");
        clock.Run();
        double moment = clock.At(System.Diagnostics.Stopwatch.GetTimestamp() * 10_000_000 / System.Diagnostics.Stopwatch.Frequency)!.Value;
        Check(moment > stood - 0.001 && moment < stood + 0.05, $"and goes on from there: {stood} {moment}");

        // A video from somewhere else must not fill the disk or read beyond its frames.
        Same((SoundTrack.IsTooFar(3000, 0), SoundTrack.IsTooFar(3700, 0), SoundTrack.IsTooFar(3700, 200L * SoundTrack.Rate), SoundTrack.IsTooFar(50_000, 49_999L * SoundTrack.Rate), SoundTrack.IsTooFar(double.NaN, 0)), (false, true, false, true, true), "sound that is said to come hours later is refused");
        string whole = Clip(folder, name: "whole.mp4");
        byte[] bytes = File.ReadAllBytes(whole);
        var chance = new Random(1);
        int refused = 0;
        var patience = SoundTrack.Patience;
        SoundTrack.Patience = TimeSpan.FromSeconds(0.5);
        for (int i = 0; i < 40; i++)
        {
            string bad = Path.Combine(folder, $"bad{i}.mp4");
            var spoiled = (byte[])bytes.Clone();
            for (int k = 0; k < 1 + i % 20; k++) spoiled[chance.Next(spoiled.Length)] = (byte)chance.Next(256);
            // Half of them are damaged where the sizes and times are, at the end of the file.
            if (i % 2 == 0) for (int k = 0; k < 4; k++) spoiled[spoiled.Length - 1 - chance.Next(Math.Min(4000, spoiled.Length))] = (byte)chance.Next(256);
            File.WriteAllBytes(bad, i % 7 == 6 ? spoiled[..(spoiled.Length / 2)] : spoiled);
            try
            {
                using var opened = Reel.Open(bad);
                using var reader = new VideoReader(bad);
                for (double t = 0; t < Math.Min(opened.Length, 5); t += 0.5) reader.FrameAt(t);
            }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidDataException or IOException or ArgumentException) { refused++; }
        }
        SoundTrack.Patience = patience;
        Check(refused is > 0 and < 40, $"damaged videos are opened as far as they go or refused, without a crash or an endless wait: {refused} of 40 refused");
        Check(!Directory.EnumerateDirectories(ImageActions.TempFolder).Any(), "and leave nothing behind");

        // Faster sound keeps its pitch: as many waves in a second as before.
        using var reel = Reel.Open(Clip(folder));
        var flow = new SoundFlow(reel, reel.Document().Film! with { Parts = [new Part(0.9, 1.3, 2)] }, 0);
        var heard = new short[(int)(0.2 * SoundTrack.Rate) * 2];
        flow.Read(heard);
        var loud = heard.Where((_, i) => i % 2 == 0).SkipWhile(s => Math.Abs((int)s) < 4000).Take(1440).ToArray();
        int waves = loud.Zip(loud.Skip(1)).Count(p => p.First < 0 && p.Second >= 0);
        Check(waves is >= 27 and <= 33, $"twice as fast at the same pitch: {waves} waves instead of 30");
    });

    static void VideoProjects() => InFolder(folder =>
    {
        string clip = Clip(folder), project = Path.Combine(folder, "work.snippro");
        using (var reel = Reel.Open(clip))
        {
            var doc = reel.Document();
            doc.ShowFrame(reel.First, 0.5);
            doc.Add(new Mark { Tool = Tool.Text, Text = "Hello", Points = [new Point(20, 20)] });
            doc.SetFilm(doc.Film! with { Recording = RecordingProfile.Small720.For(320, 180), Parts = [new Part(0, 1.5), new Part(2, 4, 2, 0.5)], ShowClicks = true, Clicks = [new Click(1, new Point(5, 6))], Keys = [new KeyPress(2, "Ctrl+C")] });
            ProjectFile.Save(doc, project, reel);
        }
        Check(ProjectFile.HoldsVideo(project) && !ProjectFile.HoldsVideo(clip), "a project with a video is known as one");
        var (film, loaded) = ProjectFile.LoadVideo(project);
        using (loaded)
        {
            var savedSettings = new ExportDialog(film, loaded);
            Same((savedSettings.Choice.Fps, savedSettings.Choice.Bitrate(film)), (24, 1500000), "trimmed project inherits recording settings");
            savedSettings.Close();
            Same((film.Film!.Duration, film.Film.Parts[1], film.Film.Clicks[0].At, film.Film.Keys[0].Keys, film.Film.ShowClicks), (2.5, new Part(2, 4, 2, 0.5), new Point(5, 6), "Ctrl+C", true), "the cuts are back");
            Same((film.Layers[1].Name, film.Layers[1].From, film.Layers[1].To), ("Hello", 0.5, 3.5), "so are the drawings with their times");
            Same((FlashesIn(loaded.Path), BeepsIn(loaded.Sound), loaded.Name), ("1.0 3.0", "1.0 3.0", "work.snippro"), "and the recording itself");
        }
        void Refused(string what, Action<string> spoil)
        {
            string bad = Path.Combine(folder, "bad.snippro");
            File.Copy(project, bad, true);
            try { spoil(bad); ProjectFile.LoadVideo(bad).Reel.Dispose(); Check(false, $"{what} is refused"); }
            catch (InvalidDataException) { Check(true, what); }
        }
        void Change(string path, string from, string to)
        {
            using var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Update);
            string json;
            using (var reader = new StreamReader(zip.GetEntry("picture.json")!.Open())) json = reader.ReadToEnd();
            Check(json.Contains(from), $"the project has {from}");
            zip.GetEntry("picture.json")!.Delete();
            using var writer = new StreamWriter(zip.CreateEntry("picture.json").Open());
            writer.Write(json.Replace(from, to));
        }
        Refused("a speed of nothing", p => Change(p, "\"Speed\": 2", "\"Speed\": 0"));
        Refused("a part beside the recording", p => Change(p, "\"To\": 1.5", "\"To\": 99"));
        Refused("an area beside the picture", p => Change(p, "\"Y\": 0,", "\"Y\": 5000,"));
        // Together with the size of the area, these are too large for an int.
        Refused("an area as far to the right as a number goes", p => Change(p, "\"X\": 0,", $"\"X\": {int.MaxValue},"));
        Refused("an area as far down as a number goes", p => Change(p, "\"Y\": 0,", $"\"Y\": {int.MaxValue},"));
        Refused("a video that claims to last for a hundred years", p =>
        {
            using var zip = System.IO.Compression.ZipFile.Open(p, System.IO.Compression.ZipArchiveMode.Update);
            zip.GetEntry("video.mp4")!.Delete();
            using var entry = zip.CreateEntry("video.mp4").Open();
            entry.Write(Claiming(File.ReadAllBytes(clip), 1, uint.MaxValue));
        });
        Refused("more sound than the video is long", p =>
        {
            Change(p, "\"Parts\": [", "\"Parts\": [ ");
            using var zip = System.IO.Compression.ZipFile.Open(p, System.IO.Compression.ZipArchiveMode.Update);
            zip.GetEntry(Reel.SoundName)!.Delete();
            using var entry = zip.CreateEntry(Reel.SoundName).Open();
            entry.Write(new byte[SoundTrack.Rate * 4 * 20]);
        });
        Refused("a size that is not true", p =>
        {
            // Sizes are in the list at the end of a zip. This one promises a hundred bytes and holds two megabytes.
            byte[] name = System.Text.Encoding.ASCII.GetBytes(Reel.SoundName), all = File.ReadAllBytes(p);
            int at = all.AsSpan().LastIndexOf(name) - 46;
            Same(BitConverter.ToInt32(all, at), 0x02014b50, "the list has the sound");
            BitConverter.GetBytes(100).CopyTo(all, at + 24);
            File.WriteAllBytes(p, all);
            // No more is unpacked than the list says, whatever the project then sounds like.
            using (var zip = System.IO.Compression.ZipFile.OpenRead(p)) System.IO.Compression.ZipFileExtensions.ExtractToFile(zip.GetEntry(Reel.SoundName)!, p + ".wav");
            Check(new FileInfo(p + ".wav").Length <= 100, $"only what the list promises is unpacked: {new FileInfo(p + ".wav").Length}");
            throw new InvalidDataException();
        });
        Refused("a missing video", p => { using var zip = System.IO.Compression.ZipFile.Open(p, System.IO.Compression.ZipArchiveMode.Update); zip.GetEntry("video.mp4")!.Delete(); });

        // Any video that opens can be saved and opened again, also one that is shorter than a part may be.
        string moment = Moment(folder), little = Path.Combine(folder, "little.snippro");
        void Cut(string path, string video, Func<Film, Film> change)
        {
            using var reel = Reel.Open(video);
            var doc = reel.Document();
            doc.ShowFrame(reel.First, 0);
            doc.Add(new Mark { Tool = Tool.Text, Text = "Hello", Points = [new Point(20, 20)] });
            doc.SetFilm(change(doc.Film!));
            ProjectFile.Save(doc, path, reel);
        }
        Cut(little, moment, f => f);
        try
        {
            (film, var again) = ProjectFile.LoadVideo(little);
            using (again) Same((film.Film!.Parts.Single(), Math.Round(again.Length, 3), film.Layers.Count), (new Part(0, again.Length), 0.033, 2), "a video of a single frame is saved and opened like any other");
        }
        catch (InvalidDataException e) { Check(false, $"a video of a single frame is saved and opened like any other: {e.Message}"); }
        Refused("only a bit of a single frame", p => Cut(p, moment, f => f with { Parts = [new Part(0, 0.02)] }));
        Refused("a single frame in two parts", p => Cut(p, moment, f => f with { Parts = [new Part(0, 0.015), new Part(0.015, f.Length)] }));
        Refused("a single frame backwards", p => Cut(p, moment, f => f with { Parts = [new Part(f.Length, 0)] }));
        Refused("a part that is too short", p => Cut(p, clip, f => f with { Parts = [new Part(0, 0.04), new Part(2, 4)] }));
        Refused("a part that ends before it begins", p => Cut(p, clip, f => f with { Parts = [new Part(2, 1)] }));
        Refused("parts that overlap", p => Cut(p, clip, f => f with { Parts = [new Part(0, 2.5), new Part(2, 4)] }));
        Refused("a tiny part of a video that is said to be tiny itself", p => Cut(p, clip, f => f with { Length = 0.001, Parts = [new Part(0, 0.001)] }));

        try { ProjectFile.Load(project); Check(false, "a video is no picture"); }
        catch (InvalidDataException e) { Check(e.Message.Contains("video"), "and says why"); }
        Check(!Directory.Exists(ImageActions.TempFolder) || Directory.GetDirectories(ImageActions.TempFolder).Length == 0, "nothing is left in the temporary folder");
    });

    static void Recovering() => InFolder(folder =>
    {
        PaintDocument? work = null;
        var recovery = new Recovery(() => work, () => null);
        void Look() { recovery.Look(); recovery.Finish(); }
        string[] Notes() => Directory.Exists(ImageActions.TempFolder) ? Directory.GetFiles(ImageActions.TempFolder, "*", SearchOption.AllDirectories) : [];
        Look();
        Same(Notes().Length, 0, "nothing unsaved, nothing noted");
        work = new PaintDocument(Noise(60, 40), [new Mark { Tool = Tool.Text, Text = "Draft", Points = [new Point(1, 1)] }]);
        Look();
        Same(Notes().Length, 1, "unsaved work is noted");
        work = null;
        Look();
        Same(Notes().Length, 0, "and forgotten once it is saved");
        work = new PaintDocument(Noise(60, 40), [new Mark { Tool = Tool.Text, Text = "Draft", Points = [new Point(1, 1)] }]);
        Look();

        // A recording that was stopped but not saved, one that never got that far, and rubbish.
        string recorded = Directory.CreateDirectory(Path.Combine(ImageActions.TempFolder, "one")).FullName, broken = Directory.CreateDirectory(Path.Combine(ImageActions.TempFolder, "two")).FullName;
        Clip(recorded, sound: false, name: Reel.VideoName);
        Reel.Recorded(recorded, [new Click(1, new Point(3, 4))], []).Sound?.Dispose();
        File.WriteAllText(Path.Combine(broken, Reel.VideoName), "half a video");
        var left = Recovery.Left();
        Same((left.Count, left.Count(l => l.Reel != null)), (2, 1), "the picture and the finished recording are offered again");
        Same((left.Single(l => l.Reel == null).Work.Layers[1].Name, left.Single(l => l.Reel != null).Work.Film!.Clicks.Length), ("Draft", 1), "as they were");
        Check(!Directory.Exists(broken), "the rest is deleted");
        Check(File.Exists(Path.Combine(left.Single(l => l.Reel == null).Folder, ProjectFile.EditName)), "but no work, as long as the user has not decided");
        left.Single(l => l.Reel != null).Reel!.Dispose();
        Check(!Directory.Exists(recorded), "and the recording with it, once the video is closed");
        recovery.Dispose();

        // A video from a file is not copied, so the notes have to know where it is.
        string clip = Clip(folder);
        void Crash(bool gone)
        {
            string at;
            using (var opened = Reel.Open(clip))
            {
                var doc = opened.Document();
                doc.SetFilm(doc.Film! with { Parts = [new Part(1, 2)] });
                // Closing the video deletes its folder, a crash does not.
                ProjectFile.Note(doc, opened.Folder);
                at = Path.Combine(ImageActions.TempFolder, "crashed");
                Directory.CreateDirectory(at);
                foreach (string file in Directory.GetFiles(opened.Folder))
                    using (var from = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) using (var to = File.Create(Path.Combine(at, Path.GetFileName(file)))) from.CopyTo(to);
            }
            if (gone) File.Delete(clip);
        }
        Crash(gone: false);
        left = Recovery.Left();
        Same((left.Count, left.FirstOrDefault().Work?.Film?.Duration, BeepsIn(left.FirstOrDefault().Reel?.Sound)), (1, 1.0, "1.0 3.0"), "work on a video from a file comes back too, with its cuts and sound");
        left.FirstOrDefault().Reel?.Dispose();
        Check(File.Exists(clip), "and the file itself stays");
        Crash(gone: true);
        Same(Recovery.Left().Count, 0, "unless the file is gone");
        Same(Notes().Length, 0, "a closed window leaves nothing");
    });

    // ---- Recording ----------------------------------------------------------------------------------------------

    static void NotedKeys()
    {
        string? Name(Key key, bool ctrl = false, bool alt = false, bool shift = false, bool win = false, bool altGr = false, bool types = false) => InputLog.NameOf((uint)KeyInterop.VirtualKeyFromKey(key), (ctrl, alt, shift, win, altGr), () => types);
        Same((Name(Key.C, ctrl: true), Name(Key.S, ctrl: true, shift: true), Name(Key.Tab, alt: true), Name(Key.E, win: true), Name(Key.F5), Name(Key.F5, shift: true), Name(Key.S, ctrl: true, alt: true)),
            ("Ctrl+C", "Ctrl+Shift+S", "Alt+Tab", "Win+E", "F5", "Shift+F5", "Ctrl+Alt+S"), "shortcuts are noted");
        foreach (var key in Enumerable.Range(0, 256).Select(k => KeyInterop.KeyFromVirtualKey(k)).Where(k => k is not (>= Key.F1 and <= Key.F24)).Distinct())
        {
            Check(Name(key) == null && Name(key, shift: true) == null, $"{key} alone is never noted");
            Check(Name(key, ctrl: true, alt: true, altGr: true) == null, $"nor with AltGr: {key}");
            if (key is >= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9) Check(Name(key, ctrl: true, alt: true, types: true) == null, $"nor with Ctrl+Alt where that types a sign: {key}");
        }
        Same((Name(Key.NumPad6, alt: true), Name(Key.D6, alt: true)), (null, null), "nor signs that are typed by their number");
        Same(Name(Key.LeftCtrl, ctrl: true), null, "nor a key that only waits for another one");
    }

    // ---- The windows --------------------------------------------------------------------------------------------

    static EditorWindow VideoEditor(Reel reel, PaintDocument? film = null)
    {
        var editor = new EditorWindow();
        editor.Load(reel, film);
        LayOut((FrameworkElement)editor.Content, new Size(editor.MinWidth - 16, editor.MinHeight - 39));
        return editor;
    }

    static void VideoWindow() => InFolder(folder =>
    {
        // As in the running app, what follows an await goes on in the thread of the window.
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        var reel = Reel.Open(Clip(folder));
        var editor = VideoEditor(reel);
        T Find<T>(string name) => (T)editor.FindName(name);
        var paper = Find<CanvasView>("Paper");
        var line = Find<Timeline>("FilmLine");
        string Tools() => string.Join(" ", Find<Panel>("Tools").Children.OfType<RadioButton>().Where(b => b.Visibility == Visibility.Visible).Select(b => b.Tag));
        Visibility Shown(string name) => Find<UIElement>(name).Visibility;
        Same(Tools(), "Move Select Pencil Brush Calligraphy Highlighter Picker Text Shape Number Redact Focus Zoom", "the tools for a video");
        Same((Shown("FilmPart"), Shown("FilmOptions"), Shown("ArrangeOptions"), Shown("ResizeButton"), Shown("AddButton")), (Visibility.Visible, Visibility.Visible, Visibility.Collapsed, Visibility.Collapsed, Visibility.Collapsed), "the timeline is there, and nothing that needs a picture");
        Same((editor.Title, editor.IsUntouched), ("clip.mp4 - SnipPro".Insert(0, "• "), false), "it is not saved yet");

        void Until(Func<bool> there) { for (int i = 0; i < 200 && !there(); i++) Wait(15); }
        Until(() => paper.Doc.Seen[0].Image != null && line.Position == 0);
        line.Press(new Point(line.HeadX + 300, 5));
        line.Release();
        Until(() => line.Position > 0.5);
        double at = line.Position;
        Check(Math.Abs(paper.Doc.Time - at) < 0.05, $"the paper shows the frame of that moment: {paper.Doc.Time} at {at}");
        Press(Find<Button>("SplitButton"));
        Same(paper.Doc.Film!.Parts.Length, 2, "split");
        Find<ComboBox>("SpeedBox").SelectedIndex = 6;
        Same(string.Join(" ", paper.Doc.Film.Parts.Select(p => p.Speed)), "1 2", "the part after the cut is faster");
        Find<Slider>("PartVolume").Value = 50;
        Find<Slider>("PartVolume").Value = 40;
        Same(paper.Doc.Film.Parts[1].Volume, 0.4, "and quieter");
        paper.Doc.Undo();
        Same(paper.Doc.Film.Parts[1].Volume, 1.0, "dragging a slider is one step");
        Wait(60);
        Press(Find<Button>("DeletePartButton"));
        Same((paper.Doc.Film.Parts.Length, Find<Button>("DeletePartButton").IsEnabled), (1, false), "cut out, and the last part stays");
        paper.Doc.Undo();
        paper.Doc.Undo();
        paper.Doc.Undo();
        Same(paper.Doc.Film.Duration, reel.Length, "all undone");

        // A drawing on the video.
        paper.Tool = Tool.Shape;
        Move(paper, new Point(30, 30), new Point(120, 90));
        Same((paper.Doc.Layers.Count, Math.Abs(paper.Doc.Layers[1].From!.Value - paper.Doc.Time) < 0.01), (2, true), "it appears from this moment on");
        line.Press(new Point(line.HeadX - 250, 5));
        line.Release();
        Until(() => paper.Doc.Time < at - 0.3);
        Same((paper.Elements.Count, paper.HasPick), (0, true), "before that it does not show, but stays picked");
        paper.Delete();
        Same(paper.Doc.Layers.Count, 1, "so it can be deleted");

        // Playing, without a sound for whoever sits here. Without speakers the picture plays by itself.
        paper.Doc.SetFilm(paper.Doc.Film! with { Sound = 0 });
        Press(Find<Button>("PlayButton"));
        double began = line.Position;
        Until(() => line.Position > began + 0.3);
        Check(line.Position > began + 0.3 && paper.Playing, "it plays");
        Press(Find<Button>("PlayButton"));
        Check(!paper.Playing, "and stops");

        // What counts as saved.
        paper.Doc.ZoomOnClicks();
        paper.Doc.SetFilm(paper.Doc.Film! with { Sound = 0.5 });
        Check(!editor.AfterSaving("some.GIF") && paper.Doc.Dirty && !editor.IsUntouched, "a GIF is no replacement for the recording");
        Check(editor.AfterSaving("some.mp4") && !paper.Doc.Dirty && editor.FilePath == null, "a video is");
        Check(editor.AfterSaving("some.snippro") && editor.FilePath == "some.snippro", "a project is, and stays open");
        paper.Doc.Add(Mark.Redaction(Cover.Solid, default).With(m => m.Points = [new Point(10, 10), new Point(50, 50)]));
        Check(!editor.AfterSaving("some.mp4") && paper.Doc.Dirty, "a video beside it leaves the changes to the project unsaved");
        Check(paper.Doc.KeepsHidden?.Areas == 0, "and it still asks before the project keeps what was covered");

        // Another document takes its place.
        paper.Tool = Tool.Focus;
        editor.Load(new PaintDocument(Noise(100, 80)));
        Same((editor.IsVideo, Shown("FilmPart"), Shown("ResizeButton"), Tools().Contains("Eraser") && !Tools().Contains("Focus")), (false, Visibility.Collapsed, Visibility.Visible, true), "a picture brings the usual editor back");
        Check(!Directory.EnumerateDirectories(ImageActions.TempFolder).Any(), "and the files of the video are gone");

        // Files in both ways.
        string picture = Path.Combine(folder, "picture.png"), project = Path.Combine(folder, "p.snippro");
        Imaging.Save(Noise(50, 40), picture);
        bool Opens(string path) { var task = editor.OpenFile(path); Until(() => task.IsCompleted); return task.Result; }
        Check(Opens(picture) && !editor.IsVideo && editor.FilePath == picture, "a picture");
        Check(Opens(Path.Combine(folder, "clip.mp4")) && editor.IsVideo && editor.FilePath == null && !editor.Title.StartsWith('•'), "a video");
        editor.Close();
        Check(!Directory.EnumerateDirectories(ImageActions.TempFolder).Any(), "a closed window cleans up");
    });

    static Reel? full;

    /// <summary>A recording with everything that can be in one.</summary>
    static Reel FullReel()
    {
        if (full != null) return full;
        string folder = Directory.CreateDirectory(Path.Combine(ImageActions.TempFolder, "full")).FullName;
        Clip(folder, sound: false, name: Reel.VideoName);
        foreach (string name in new[] { Reel.SoundName, Reel.VoiceName })
        {
            using var track = SoundTrack.Create(Path.Combine(folder, name));
            track.Put(1, Beep(0, 20000));
            track.FillTo(4);
            track.Finish();
        }
        return full = Reel.Recorded(folder, [new Click(1.5, new Point(80, 60)), new Click(3, new Point(200, 100))], [new KeyPress(2, "Ctrl+C")]);
    }

    /// <summary>The editor in the middle of the work on a video.</summary>
    static EditorWindow FilmEditor(Reel reel)
    {
        var doc = reel.Document();
        doc.ShowFrame(reel.First, 0.5);
        double w = reel.Width, h = reel.Height;
        doc.Add(new Mark { Tool = Tool.Focus, Shape = ShapeKind.Rectangle, Points = [new Point(w * 0.5, h * 0.5), new Point(w * 0.9, h * 0.9)] });
        doc.SetTimes(1, 2.2, 3.4);
        doc.Add(new Mark { Tool = Tool.Shape, Shape = ShapeKind.Arrow, Size = w / 160, Points = [new Point(w * 0.2, h * 0.3), new Point(w * 0.4, h * 0.6)] });
        doc.Add(new Mark { Tool = Tool.Text, Text = "123", Font = new TextStyle("Segoe UI", h / 14), Points = [new Point(w * 0.1, h * 0.15)] });
        doc.SetFilm(doc.Film! with { Parts = [new Part(0, 1.4), new Part(1.9, reel.Length, 1.5)] });
        var editor = VideoEditor(reel, doc);
        var line = (Timeline)editor.FindName("FilmLine");
        line.Position = 0.6;
        line.Press(new Point(line.HeadX, 5));
        line.Release();
        ((CanvasView)editor.FindName("Paper")).Pick(2);
        LayOut((FrameworkElement)editor.Content, new Size(editor.MinWidth - 16, editor.MinHeight - 39));
        return editor;
    }

    /// <summary>Puts one snip among the past ones.</summary>
    static void KeepOne()
    {
        if (PastSnips.All.Count > 0) return;
        PastSnips.On = true;
        PastSnips.Keep(new PaintDocument(Noise(200, 150)));
        PastSnips.On = false;
        PastSnips.Finish();
    }

    static void ShootVideo(string folder, string theme)
    {
        // Something like a screen, with a dot that moves.
        string own = Directory.CreateDirectory(Path.Combine(ImageActions.TempFolder, "shoot " + theme)).FullName;
        var screen = Imaging.Render(1280, 720, dc =>
        {
            dc.DrawRectangle(new LinearGradientBrush(Colors.SteelBlue, Colors.Lavender, 60), null, new Rect(0, 0, 1280, 720));
            for (int i = 0; i < 3; i++) dc.DrawRoundedRectangle(Brushes.White, null, new Rect(60 + i * 400, 80, 360, 520), 12, 12);
            for (int i = 0; i < 24; i++) dc.DrawRectangle(Brushes.Gainsboro, null, new Rect(90 + i % 3 * 400, 130 + i / 3 * 55, 120 + i * 53 % 170, 18));
        });
        using (var writer = VideoWriter.Create(Path.Combine(own, Reel.VideoName), 1280, 720, 10, 2_000_000, false))
        {
            for (int i = 0; i < 40; i++)
            {
                var pixels = new byte[1280 * 720 * 4];
                Imaging.Render(1280, 720, dc => { dc.DrawImage(screen, new Rect(0, 0, 1280, 720)); dc.DrawEllipse(Brushes.OrangeRed, null, new Point(200 + i * 22, 640), 26, 26); }).CopyPixels(pixels, 1280 * 4, 0);
                writer.Add(pixels, i / 10.0, 0.1);
            }
            writer.Finish();
        }
        foreach (string name in new[] { Reel.SoundName, Reel.VoiceName })
        {
            using var track = SoundTrack.Create(Path.Combine(own, name));
            for (int i = 0; i < 16; i++) track.Put(i * 0.25, [.. Beep(i * 9000, 9000).Select(s => (short)(s * (i * 7 % 5 + 1) / 6))]);
            track.Finish();
        }
        var reel = Reel.Recorded(own, [new Click(1.5, new Point(500, 300)), new Click(3, new Point(800, 500))], [new KeyPress(0.5, "Ctrl+C")]);
        var editor = FilmEditor(reel);
        void Back(FrameworkElement view, Size size, string name) => Shot(view, size, $"{folder}/{name}-{theme}.png", (Brush)editor.FindResource("SolidBackgroundFillColorBaseBrush"));
        Wait(400);
        LayOut((FrameworkElement)editor.Content, new Size(1280, 820));
        Press(Tree(editor).OfType<Button>().First(b => Equals(b.Content, "\uE9A6")));
        Back((FrameworkElement)editor.Content, new Size(1280, 820), "video");
        var compressor = new CompressorWindow(reel.Document(), reel);
        Back((FrameworkElement)compressor.Content, new Size(818, 527), "compressor");
        var strip = new Timeline();
        var trimmed = reel.Document();
        trimmed.SetFilm(trimmed.Film!.Trim(0, false, 0.65).Trim(0, true, 3.4));
        strip.Load(trimmed, reel);
        var holder = new Grid { Children = { strip } };
        LayOut(holder, new Size(920, 108));
        Wait(200);
        Back(holder, new Size(920, 108), "trim");
        var split = reel.Document().Film!.Split(2)!;
        trimmed.SetFilm(split);
        LayOut(holder, new Size(920, 108));
        Back(holder, new Size(920, 108), "split");
        trimmed.SetFilm(split.Trim(0, true, 1.65).Trim(1, false, 2.25));
        Back(holder, new Size(920, 108), "split-trim");
        strip.Load(null, null);
        var tight = FilmEditor(reel);
        Wait(200);
        Press(Tree(tight).OfType<Button>().First(b => Equals(b.Content, "\uE9A6")));
        Back((FrameworkElement)tight.Content, new Size(editor.MinWidth - 16, editor.MinHeight - 39), "video-small");
        // Only one of them may look after the recording.
        tight.Load(new PaintDocument(screen));
        var save = new ExportDialog(new PaintDocument(screen, new Film(100, 1280, 720, [], [])), reel);
        Back((FrameworkElement)save.Content, new Size(400, 400), "export");
        KeepOne();
        Back((FrameworkElement)new PastWindow().Content, new Size(640, 300), "past");

        var overlay = new OverlayWindow(screen, new Int32Rect(0, 0, 1280, 720), [], SnipMode.Rectangle, record: true);
        overlay.Select(new Rect(200, 60, 500, 420));
        Shot((FrameworkElement)overlay.Content, new Size(1280, 720), $"{folder}/record-{theme}.png", Brushes.Black);
        overlay = new OverlayWindow(screen, new Int32Rect(0, 0, 1280, 720), [], SnipMode.Rectangle);
        overlay.BeginByKey(new Point(200, 200));
        overlay.Nudge(new Vector(160, 52), size: true);
        Shot((FrameworkElement)overlay.Content, new Size(1280, 720), $"{folder}/loupe-{theme}.png", Brushes.Black);
        // Open while it records, paused with a warning, and folded.
        foreach (var (name, change) in new (string, Action<RecordingWindow>)[]
        {
            ("recording", _ => { }), ("recording-held", bar => { Press(bar.PauseButton); Press(bar.PauseButton); bar.PinButton.IsChecked = true; bar.ShowTrouble(true); }), ("recording-folded", bar => bar.Fold(true)),
            ("recording-up", bar => { bar.Turn(true); bar.ShowTime(new TimeSpan(1, 29, 50)); }),
        })
        {
            var bar = new RecordingWindow(new Int32Rect(0, 0, 200, 200));
            var view = (FrameworkElement)bar.Content;
            LayOut(view, new Size(54, 290));
            bar.ShowStarted();
            bar.ShowTime(TimeSpan.FromSeconds(42));
            change(bar);
            Shot(view, view.DesiredSize, $"{folder}/{name}-{theme}.png", Brushes.DimGray);
        }
    }

    // ---- What else is new in 1.4 --------------------------------------------------------------------------------

    static void Past() => InFolder(folder =>
    {
        var (usual, key, most) = (PastSnips.Folder, Lang.SettingsKey, PastSnips.MostBytes);
        const string own = @"Software\SnipPro self-check past";
        (PastSnips.Folder, Lang.SettingsKey) = (Path.Combine(folder, "past"), @"HKEY_CURRENT_USER\" + own);
        try
        {
            var secret = Mark.Redaction(Cover.Solid, default).With(m => m.Points = [new Point(10, 10), new Point(50, 50)]);
            var snip = new PaintDocument(Noise(200, 150), [new Mark { Tool = Tool.Text, Text = "Note", Points = [new Point(80, 80)] }, secret]);
            PastSnips.Keep(snip);
            PastSnips.Finish();
            Same(PastSnips.All.Count, 0, "nothing is kept until the user wants it");
            PastSnips.On = true;
            PastSnips.Keep(snip);
            PastSnips.Finish();
            var back = ProjectFile.Load(PastSnips.All.Single());
            Same((back.Layers.Count, back.Layers[1].Mark!.Text, back.HidesContent), (3, "Note", false), "drawings stay editable, and what was covered is not in it");
            Check(snip.HidesContent, "the snip itself is as it was");
            for (int i = 0; i < 3; i++) PastSnips.Keep(new PaintDocument(Noise(200, 150)));
            PastSnips.Finish();
            Same(PastSnips.All.Count, 4, "several in the same second");
            File.SetLastWriteTimeUtc(PastSnips.All[^1], DateTime.UtcNow.AddDays(-31));
            PastSnips.Tidy();
            Same(PastSnips.All.Count, 3, "after a month they go");
            PastSnips.MostBytes = new FileInfo(PastSnips.All[0]).Length * 3 / 2;
            PastSnips.Tidy();
            Same((PastSnips.All.Count, Directory.GetFiles(PastSnips.Folder).Length), (1, 2), "and the oldest when they get too large");
            var window = new PastWindow();
            Same(Tree(window).OfType<Button>().Count(b => b.Tag is string), 1, "the window shows them");
            PastSnips.DeleteAll();
            Same(Directory.GetFiles(PastSnips.Folder).Length, 0, "all deleted");

            PastSnips.CopiesFolder = Path.Combine(folder, "copies");
            PastSnips.SaveCopy(snip);
            for (int i = 0; i < 100 && !(Directory.Exists(PastSnips.CopiesFolder) && Directory.GetFiles(PastSnips.CopiesFolder).Length > 0); i++) Thread.Sleep(20);
            Same(Directory.GetFiles(PastSnips.CopiesFolder).Length, 1, "a copied snip is saved as a picture");
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(own, false);
            (PastSnips.Folder, Lang.SettingsKey, PastSnips.MostBytes) = (usual, key, most);
        }
    });

    static void Links() => InFolder(folder =>
    {
        const string own = @"Software\SnipPro self-check classes";
        string usual = FileLink.Classes;
        FileLink.Classes = own;
        try
        {
            Check(!FileLink.Linked, "not linked at first");
            FileLink.Linked = true;
            Check(FileLink.Linked, "linked");
            FileLink.Linked = false;
            Check(!FileLink.Linked, "and no longer");
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(own, false);
            FileLink.Classes = usual;
        }
        string file = Path.Combine(folder, "a b.png");
        File.WriteAllText(file, "");
        Same(string.Join("|", FileLink.FilesIn(["--tray", file, Path.Combine(folder, "none.png")])), file, "files among the start options");
    });

    static void Exact()
    {
        var screen = Noise(600, 400);
        var overlay = new OverlayWindow(screen, new Int32Rect(0, 0, 600, 400), [], SnipMode.Rectangle);
        Rect Area() => overlay.Marks is not null && overlay.Compose() is var p ? new Rect(0, 0, p.Width, p.Height) : default;
        overlay.BeginByKey(new Point(50, 60));
        double side = Area().Width;
        overlay.Nudge(new Vector(7, 0), size: true);
        overlay.Nudge(new Vector(0, -4), size: true);
        Same(Area().Size, new Size(side + 7, side - 4), "Shift and the arrow keys size the area by single pixels");
        overlay.Nudge(new Vector(-10, 3), size: false);
        Check(Imaging.Pixels(overlay.Compose().Flatten()).SequenceEqual(Imaging.Pixels(Imaging.Crop(screen, new Int32Rect(40, 63, (int)side + 7, (int)side - 4)))), "the arrow keys move it");
        overlay.Nudge(new Vector(-5000, 0), size: false);
        overlay.Nudge(new Vector(-5000, 0), size: true);
        Same(Area().Width, 1.0, "it stays on the screen and never vanishes");

        // The pointer as an element.
        var arrow = Mark.Picture(Imaging.FromPixels([.. Enumerable.Repeat(unchecked((int)0xFFFFFFFF), 100)], 10, 10), new Point(100, 100));
        overlay = new OverlayWindow(screen, new Int32Rect(0, 0, 600, 400), [], SnipMode.Rectangle, pointer: arrow);
        overlay.Select(new Rect(90, 80, 100, 100));
        var snip = overlay.Compose();
        Same((snip.Layers.Count, snip.Layers[1].Mark!.Bounds), (2, new Rect(10, 20, 10, 10)), "the mouse pointer is a layer of its own, in the right place");
        overlay.Select(new Rect(200, 200, 100, 100));
        Same(overlay.Compose().Layers.Count, 1, "beside the area it is not in the snip");
        if (Native.GrabPointer(Native.VirtualScreen) is { } real) Check(real.IsPicture && real.Bounds.Width is > 2 and < 200, "the real pointer can be grabbed");
        else Console.WriteLine("note: no mouse pointer to grab here");
    }
}
