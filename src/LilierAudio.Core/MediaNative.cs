using static LilierAudio.Core.AudioLanguage;
using System.Runtime.InteropServices;

namespace LilierAudio.Core;

// Only the synchronous, file-based MF interfaces are used. Vtable slots include
// IUnknown (0..2) and, on samples and media types, IMFAttributes (3..32).
// See the Windows SDK mfobjects.h, mfreadwrite.h, mfidl.h and mfapi.h.
internal static unsafe class MediaNative
{
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("ole32.dll")] static extern int CoIncrementMTAUsage(out nint cookie);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("ole32.dll")] static extern int CoDecrementMTAUsage(nint cookie);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("ole32.dll")] internal static extern int PropVariantClear(void* value);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("mfplat.dll")] static extern int MFStartup(int version, int flags);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("mfplat.dll")] static extern int MFShutdown();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("mfplat.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern int MFCreateFile(int access, int openMode, int flags, string path, out nint stream);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("mfplat.dll")] static extern int MFCreateMediaType(out nint type);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("mfplat.dll")] internal static extern int MFCreateAttributes(out nint attrs, int count);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("mfplat.dll")] internal static extern int MFCreateSample(out nint sample);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("mfplat.dll")] internal static extern int MFCreateMemoryBuffer(int size, out nint buffer);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("mfreadwrite.dll")]
    internal static extern int MFCreateSourceReaderFromByteStream(nint stream, nint attrs, out nint reader);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern int MFCreateSinkWriterFromURL(string? path, nint stream, nint attrs, out nint writer);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("mf.dll")]
    static extern int MFTranscodeGetAudioOutputAvailableTypes(in Guid subtype, int flags, nint attrs, out nint types);

    internal static string Missing => T("系统媒体组件不可用，请检查 Windows 媒体功能（N 版需 Media Feature Pack）。WAV 仍可用。",
        "Windows media components are unavailable. Check Media Features in Windows. Windows N editions require the Media Feature Pack. WAV is still available.");

    internal static void Check(int hr, string stage)
    {
        if (hr >= 0) return;
        var hint = (uint)hr switch
        {
            0x80004001 or 0x80040154 or 0x8007007E => Missing,
            0x80070050 or 0x800700B7 => T("目标已存在，未覆盖。", "The destination already exists and was left unchanged."),
            0x80070005 => T("访问被拒绝，请检查文件权限。", "Access denied. Check file permissions."),
            0x80070070 => T("磁盘空间不足。", "The disk is full."),
            0x80070020 => T("文件正在使用。", "The file is in use."),
            0xC00D36C4 => T("系统无法识别媒体容器。请检查文件是否完整，极短片段建议保留 WAV。",
                "Windows could not recognize the media container. Check that the file is complete. Use WAV for very short clips."),
            0xC00D4A44 => T("编码器没有产生有效数据。极短片段建议保留 WAV。", "The encoder produced no valid data. Use WAV for very short clips."),
            0xC00D5212 => T("系统缺少适用的编解码器，请检查 Windows 媒体功能。", "A required codec is missing. Check Media Features in Windows."),
            0xC00D36B4 => T("系统编解码器不支持当前格式或参数。", "The Windows codec does not support this format or these settings."),
            _ => T("请检查媒体文件、编码参数与 Windows 媒体组件。", "Check the media file, encoding settings and Windows media components.")
        };
        throw new IOException(T($"{stage}失败（0x{hr:X8}）。{hint}", $"{stage} failed (0x{hr:X8}). {hint}"), hr);
    }

    // Paired, reference-counted leases. These are never created on an MF work queue.
    internal sealed class Session : IDisposable
    {
        nint cookie;
        public Session()
        {
            Check(CoIncrementMTAUsage(out cookie), T("初始化 COM", "Initializing COM"));
            try { Check(MFStartup(0x20070, 1), T("初始化 Media Foundation", "Initializing Media Foundation")); } // MFSTARTUP_NOSOCKET
            catch { CoDecrementMTAUsage(cookie); throw; }
        }

        public void Dispose()
        {
            if (cookie == 0) return;
            MFShutdown();
            CoDecrementMTAUsage(cookie);
            cookie = 0;
        }
    }

    internal static readonly Guid
        Major = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"),
        Sub = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"),
        RateKey = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba"),
        ChannelsKey = new("37e48bf5-645e-4c5b-89de-ada9e29b696a"),
        BitsKey = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669"),
        Align = new("322de230-9eeb-43bd-ab7a-ff412251541d"),
        BytesPerSecond = new("1aab75c8-cfef-451c-ab95-ac034b8e1731"),
        Duration = new("6c990d33-bb8e-477a-8598-0d5d96fcd88a"),
        Container = new("150ff23f-4abc-478b-ac4f-e1916fba1cca"),
        Audio = Format(0x73647561),
        Pcm = Format(1),
        Float = Format(3),
        Mp3 = Format(0x55),
        Aac = Format(0x1610),
        Flac = Format(0xf1ac);

    internal static Guid Format(int code) => new(code, 0, 16, 0x80, 0, 0, 0xaa, 0, 0x38, 0x9b, 0x71);

    // Owns exactly one interface reference. Each Com is confined to a single operation.
    internal sealed class Com : IDisposable
    {
        nint ptr;

        public Com(int hr, nint value, string stage)
        {
            Check(hr, stage);
            ptr = value != 0 ? value : throw new InvalidDataException(stage + T("未返回有效对象。", " returned no valid object."));
        }

        public static implicit operator nint(Com obj) =>
            obj.ptr != 0 ? obj.ptr : throw new ObjectDisposedException(nameof(Com));

        public nint this[int slot] => (*(nint**)(nint)this)[slot];

        public void Dispose()
        {
            if (ptr == 0) return;
            ((delegate* unmanaged[Stdcall]<nint, uint>)this[2])(ptr);
            ptr = 0;
        }

        // IMFAttributes
        public int Get(Guid key, int fallback = -1)
        {
            int value;
            int hr = ((delegate* unmanaged[Stdcall]<nint, Guid*, int*, int>)this[7])(this, &key, &value);
            return hr < 0 ? fallback : value;
        }

        public Guid GetGuid(Guid key)
        {
            Guid result;
            Check(((delegate* unmanaged[Stdcall]<nint, Guid*, Guid*, int>)this[10])(this, &key, &result), T("读取媒体类型", "Reading the media type"));
            return result;
        }

        public void Set(Guid key, int value) =>
            Check(((delegate* unmanaged[Stdcall]<nint, Guid*, int, int>)this[21])(this, &key, value), T("设置音频参数", "Setting audio parameters"));

        public void Set(Guid key, Guid value) =>
            Check(((delegate* unmanaged[Stdcall]<nint, Guid*, Guid*, int>)this[24])(this, &key, &value), T("设置媒体类型", "Setting the media type"));

        // IMFMediaBuffer
        public byte* Lock(out int length)
        {
            byte* data;
            int size;
            Check(((delegate* unmanaged[Stdcall]<nint, byte**, int*, int*, int>)this[3])(this, &data, null, &size), T("锁定媒体缓冲", "Locking the media buffer"));
            length = size;
            return data;
        }

        public void Unlock() => Check(((delegate* unmanaged[Stdcall]<nint, int>)this[4])(this), T("解锁媒体缓冲", "Unlocking the media buffer"));
    }

    internal static Com AudioType(Guid subtype, int rate = 0, int channels = 0)
    {
        var type = new Com(MFCreateMediaType(out var p), p, T("创建媒体类型", "Creating the media type"));
        try
        {
            type.Set(Major, Audio);
            type.Set(Sub, subtype);
            if (rate != 0)
            {
                type.Set(RateKey, rate);
                type.Set(ChannelsKey, channels);
                type.Set(BitsKey, 16);
                if (subtype == Pcm)
                {
                    type.Set(Align, channels * 2);
                    type.Set(BytesPerSecond, channels * rate * 2);
                }
            }
            return type;
        }
        catch { type.Dispose(); throw; }
    }

    // Returns the encoder's own media type (including format-specific data).
    // MFTranscodeGetAudioOutputAvailableTypes: sync/async software MFTs,
    // local and transcode-only transforms, sorted, no field-of-use restrictions.
    internal static Com EncoderType(Guid codec, int rate, int channels, int kbps)
    {
        using var types = new Com(MFTranscodeGetAudioOutputAvailableTypes(codec, 0x73, 0, out var p), p, T("枚举系统编码器", "Listing Windows encoders"));
        int count;
        Check(((delegate* unmanaged[Stdcall]<nint, int*, int>)types[3])(types, &count), T("枚举编码参数", "Listing encoding options"));
        Guid iid = new("44ae0fa8-ea31-4109-8d2e-4cae4997c555"); // IMFMediaType
        for (int i = 0; i < count; i++)
        {
            nint item, obj;
            using var unknown = new Com(((delegate* unmanaged[Stdcall]<nint, int, nint*, int>)types[4])(types, i, &item), item, T("获取编码参数", "Retrieving encoding settings"));
            var type = new Com(((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)unknown[0])(unknown, &iid, &obj), obj, T("获取媒体类型", "Retrieving the media type"));
            if (type.Get(RateKey) == rate && type.Get(ChannelsKey) == channels &&
                (codec == Flac ? type.Get(BitsKey) == 16 : type.Get(BytesPerSecond) == kbps * 125))
                return type;
            type.Dispose();
        }
        throw new NotSupportedException(T($"系统编码器不支持 {rate} Hz、{channels} 声道下的所选编码参数。",
            $"The Windows encoder does not support these settings at {rate} Hz with a channel count of {channels}."));
    }
}
