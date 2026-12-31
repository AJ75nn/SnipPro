using System.Runtime.InteropServices;

namespace SnipPro;

/// <summary>
/// The parts of Media Foundation, the video code built into Windows, that SnipPro calls. Windows finds a method by its place in the interface,
/// so those that are never called are there too, as Skip followed by a number.
/// </summary>
static class Mf
{
    public const int VideoStream = unchecked((int)0xFFFFFFFC), AudioStream = unchecked((int)0xFFFFFFFD), AllStreams = unchecked((int)0xFFFFFFFE), WholeFile = unchecked((int)0xFFFFFFFF);
    public const int Broken = 1, EndOfStream = 2, TypeChanged = 0x20;
    /// <summary>Media Foundation counts time in units of 100 nanoseconds.</summary>
    public const double Second = 10_000_000;

    public static readonly Guid
        MajorType = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), Subtype = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"),
        FrameSize = new("1652c33d-d6b2-4012-b834-72030849a37d"), FrameRate = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0"), Stride = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6"),
        PixelAspect = new("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6"), Interlace = new("e2724bb8-e676-4806-b4b2-a8d6efb44ccd"), Bitrate = new("20332624-fb0d-4d9e-bd0d-cbf6786c102e"),
        H264Profile = new("ad76a80b-2d5c-4e0b-b375-64e520137036"),
        RateControl = new("1c0608e9-370c-4710-8a58-cb6181c42423"), Quality = new("fcbf57a3-7ea5-4b0c-9644-69b40c39c391"), QualityVsSpeed = new("98332df8-03cd-476b-89fa-3f9e442dec9f"), KeyFrames = new("95f31b26-95a4-41aa-9303-246a7fc6eef1"), BFrames = new("8d390aac-dc5c-4200-b57f-814d04babab2"),
        SampleRate = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba"), Channels = new("37e48bf5-645e-4c5b-89de-ada9e29b696a"), SampleBits = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669"),
        BlockAlign = new("322de230-9eeb-43bd-ab7a-ff412251541d"), BytesPerSecond = new("1aab75c8-cfef-451c-ab95-ac034b8e1731"),
        Video = new("73646976-0000-0010-8000-00AA00389B71"), Audio = new("73647561-0000-0010-8000-00AA00389B71"),
        Rgb32 = new("00000016-0000-0010-8000-00AA00389B71"), H264 = new("34363248-0000-0010-8000-00AA00389B71"), Pcm = new("00000001-0000-0010-8000-00AA00389B71"), Aac = new("00001610-0000-0010-8000-00AA00389B71"),
        Duration = new("6c990d33-bb8e-477a-8598-0d5d96fcd88a"), DecodeTime = new("73a954d4-09e2-4861-befc-94bd97c08e6e"),
        // Lets the reader convert any video to plain pixels, and the writer use the encoder of the graphics card.
        Converts = new("0f81da2c-b537-4672-a8b2-a681b17307a3"), Hardware = new("a634a91c-822b-41b9-a494-4de4643612b0"), Unhurried = new("08b845d8-2b74-4afe-9d53-be16d2d5ae4f");

    [DllImport("mfplat.dll", PreserveSig = false)] static extern void MFStartup(int version, int flags);
    [DllImport("mfplat.dll", PreserveSig = false)] public static extern void MFCreateMediaType(out IMFMediaType type);
    [DllImport("mfplat.dll", PreserveSig = false)] static extern void MFCreateAttributes(out IMFAttributes attributes, int size);
    [DllImport("mfplat.dll", PreserveSig = false)] public static extern void MFCreateSample(out IMFSample sample);
    [DllImport("mfplat.dll", PreserveSig = false)] public static extern void MFCreateMemoryBuffer(int size, out IMFMediaBuffer buffer);
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode, PreserveSig = false)] public static extern void MFCreateSourceReaderFromURL(string path, IMFAttributes? attributes, out IMFSourceReader reader);
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode, PreserveSig = false)] public static extern void MFCreateSinkWriterFromURL(string path, nint stream, IMFAttributes? attributes, out IMFSinkWriter writer);

    static readonly Lazy<bool> started = new(() => { MFStartup(0x20070, 0); return true; });

    /// <summary>Has to be called before anything else here. It stays ready until SnipPro ends.</summary>
    public static void Start() => _ = started.Value;

    public static IMFAttributes Switches(params Guid[] on) => Values([.. on.Select(one => (one, 1))]);

    public static IMFAttributes Values((Guid Key, int Value)[] all)
    {
        MFCreateAttributes(out var attributes, all.Length);
        foreach (var (key, value) in all) attributes.SetUINT32(key, value);
        return attributes;
    }

    /// <summary>
    /// How the encoders of Windows are set. Left alone they fill the whole bitrate even for a picture that stands still.
    /// These settings make recordings of a desktop much smaller without a loss. The measurements are in ENCODERS.fa.md.
    /// </summary>
    /// <param name="quality">For the encoder of the processor, from 1 to 100. It misses bitrates by far, but keeps to this. Null lets the bitrate decide.</param>
    public static (Guid Key, int Value)[] Tuning(int fps, int? quality) =>
    [
        // The bitrate is an average to stay below, not a quota to fill.
        .. quality is { } level ? new[] { (RateControl, 3), (Quality, level) } : [(RateControl, 2)],
        (QualityVsSpeed, 100),
        // One every five seconds. They are most of what a still screen costs, and going to any moment decodes no more than that.
        (KeyFrames, 5 * fps),
        // With them the encoder of the processor blurs text after it moved.
        (BFrames, 0),
    ];

    /// <summary>The quality that takes about this many bits for a usual desktop.</summary>
    public static int QualityFor(int bitrate, int width, int height, int fps) =>
        (int)Math.Clamp(60 + 14 * Math.Log2(bitrate / (width * (double)height * fps) / 0.064), 10, 90);

    public static long Pair(int high, int low) => (long)high << 32 | (uint)low;

    /// <summary>Hands an object back to Windows at once. Decoders only have a few frames and wait until one is free again.</summary>
    public static void Free(object? thing) { if (thing != null) Marshal.ReleaseComObject(thing); }
}

[StructLayout(LayoutKind.Explicit, Size = 24)]
struct PropVariant
{
    [FieldOffset(0)] public short Type;
    [FieldOffset(8)] public long Value;
    public static PropVariant Of(long value) => new() { Type = 20, Value = value };
}

[ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMFAttributes
{
    void Skip1(); void Skip2(); void Skip3(); void Skip4();
    [PreserveSig] int GetUINT32(in Guid key, out int value);
    [PreserveSig] int GetUINT64(in Guid key, out long value);
    void Skip7();
    [PreserveSig] int GetGUID(in Guid key, out Guid value);
    void Skip9(); void Skip10(); void GetAllocatedString(in Guid key, [MarshalAs(UnmanagedType.LPWStr)] out string value, out int length); void Skip12(); [PreserveSig] int GetBlob(in Guid key, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] byte[] data, int size, out int used); void Skip14(); void Skip15(); void Skip16(); void Skip17(); void Skip18();
    void SetUINT32(in Guid key, int value);
    void SetUINT64(in Guid key, long value);
    void Skip21();
    void SetGUID(in Guid key, in Guid value);
    void Skip23(); void Skip24(); void Skip25(); void Skip26(); void Skip27(); void Skip28(); void Skip29(); void Skip30();
}

[ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMFMediaType : IMFAttributes
{
    new void Skip1(); new void Skip2(); new void Skip3(); new void Skip4();
    [PreserveSig] new int GetUINT32(in Guid key, out int value);
    [PreserveSig] new int GetUINT64(in Guid key, out long value);
    new void Skip7();
    [PreserveSig] new int GetGUID(in Guid key, out Guid value);
    new void Skip9(); new void Skip10(); new void GetAllocatedString(in Guid key, [MarshalAs(UnmanagedType.LPWStr)] out string value, out int length); new void Skip12(); [PreserveSig] new int GetBlob(in Guid key, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] byte[] data, int size, out int used); new void Skip14(); new void Skip15(); new void Skip16(); new void Skip17(); new void Skip18();
    new void SetUINT32(in Guid key, int value);
    new void SetUINT64(in Guid key, long value);
    new void Skip21();
    new void SetGUID(in Guid key, in Guid value);
    new void Skip23(); new void Skip24(); new void Skip25(); new void Skip26(); new void Skip27(); new void Skip28(); new void Skip29(); new void Skip30();
}

[ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMFSample : IMFAttributes
{
    new void Skip1(); new void Skip2(); new void Skip3(); new void Skip4();
    [PreserveSig] new int GetUINT32(in Guid key, out int value);
    [PreserveSig] new int GetUINT64(in Guid key, out long value);
    new void Skip7();
    [PreserveSig] new int GetGUID(in Guid key, out Guid value);
    new void Skip9(); new void Skip10(); new void GetAllocatedString(in Guid key, [MarshalAs(UnmanagedType.LPWStr)] out string value, out int length); new void Skip12(); [PreserveSig] new int GetBlob(in Guid key, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] byte[] data, int size, out int used); new void Skip14(); new void Skip15(); new void Skip16(); new void Skip17(); new void Skip18();
    new void SetUINT32(in Guid key, int value);
    new void SetUINT64(in Guid key, long value);
    new void Skip21();
    new void SetGUID(in Guid key, in Guid value);
    new void Skip23(); new void Skip24(); new void Skip25(); new void Skip26(); new void Skip27(); new void Skip28(); new void Skip29(); new void Skip30();
    void Skip31(); void Skip32(); void Skip33();
    void SetSampleTime(long time);
    [PreserveSig] int GetSampleDuration(out long duration);
    void SetSampleDuration(long duration);
    void Skip37(); void Skip38();
    void ConvertToContiguousBuffer(out IMFMediaBuffer buffer);
    void AddBuffer(IMFMediaBuffer buffer);
    void Skip41(); void Skip42();
    void GetTotalLength(out int length);
}

[ComImport, Guid("045FA593-8799-42b8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMFMediaBuffer
{
    void Lock(out nint data, out int size, out int length);
    void Unlock();
    void Skip3();
    void SetCurrentLength(int length);
}

[ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMFSourceReader
{
    void Skip1();
    void SetStreamSelection(int stream, bool on);
    [PreserveSig] int GetNativeMediaType(int stream, int index, out IMFMediaType type);
    void GetCurrentMediaType(int stream, out IMFMediaType type);
    void SetCurrentMediaType(int stream, nint reserved, IMFMediaType type);
    [PreserveSig] int SetCurrentPosition(in Guid format, in PropVariant position);
    void ReadSample(int stream, int control, out int actual, out int flags, out long time, out IMFSample? sample);
    void Skip8(); void Skip9();
    [PreserveSig] int GetPresentationAttribute(int stream, in Guid key, out PropVariant value);
}

[ComImport, Guid("3137f1cd-fe5e-4805-a5d8-fb477448cb3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMFSinkWriter
{
    void AddStream(IMFMediaType type, out int stream);
    void SetInputMediaType(int stream, IMFMediaType type, IMFAttributes? encoder);
    void BeginWriting();
    void WriteSample(int stream, IMFSample sample);
    void Skip5(); void Skip6(); void Skip7(); void Skip8();
    void Finish();
}
