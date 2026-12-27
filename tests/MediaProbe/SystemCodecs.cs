using System.Runtime.InteropServices;
using System.Buffers.Binary;
using static LilierAudio.Core.MediaNative;

// Test-only MF calls for codec inventory and an original H.264 + AAC fixture.
// No external files or video encoder libraries are required.
internal static unsafe class SystemCodecs
{
    [StructLayout(LayoutKind.Sequential)]
    struct Registration
    {
        public Guid MajorType;
        public Guid Subtype;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("mfplat.dll")]
    static extern int MFTEnumEx(Guid category, int flags, Registration* input, Registration* output, out nint* items, out int count);

    static int Count(Guid codec, bool input)
    {
        var type = new Registration { MajorType = Audio, Subtype = codec };
        var category = new Guid(input ? "9ea73fb4-ef7a-4559-8d5d-719d8f0426c7" : "91c64bd0-f91e-4d8c-9276-db248279d975");
        Check(MFTEnumEx(category, 0x77, input ? &type : null, input ? null : &type, out var items, out var count), "枚举编解码器");
        try { for (int i = 0; i < count; i++) Marshal.Release(items[i]); }
        finally { Marshal.FreeCoTaskMem((nint)items); }
        return count;
    }

    public static void CheckOgg(string folder)
    {
        using var session = new Session();
        foreach (var (ext, codec) in new[]
        {
            (".ogg", new Guid("8D2FD10B-5841-4a6b-8905-588FEC1ADED9")),
            (".opus", Format(0x704f))
        })
        {
            string path = Path.Combine(folder, $"probe{ext}");
            using var stream = new Com(MFCreateFile(2, 1, 0, path, out var b), b, "新建容器测试");
            int hr = MFCreateSinkWriterFromURL(path, stream, 0, out var w);
            using var writer = hr >= 0 ? new Com(hr, w, "检查容器") : null;
            Console.WriteLine($"{ext} decoder {Count(codec, true)}, encoder {Count(codec, false)}, sink 0x{hr:X8}");
        }
        // Test actual Ogg encapsulation too. A registered Opus decoder alone
        // doesn't mean the machine can parse an Ogg byte stream.
        string file = Path.Combine(folder, "silence.opus");
        using (var output = File.Open(file, FileMode.CreateNew))
        {
            Page(output, 0, 2, 0, [.. "OpusHead"u8, 1, 1, 0, 0, 0x80, 0xbb, 0, 0, 0, 0, 0]);
            Page(output, 1, 0, 0, [.. "OpusTags"u8, 4, 0, 0, 0, .. "test"u8, 0, 0, 0, 0]);
            for (int i = 0; i < 100; i++)
                Page(output, i + 2, i == 99 ? (byte)4 : (byte)0, (i + 1) * 960, [0xf8, 0xff, 0xfe]);
        }
        try
        {
            using var reader = LilierAudio.Core.Media.Open(file);
            var decoded = new float[100000];
            int count = reader.Read(decoded);
            Console.WriteLine($"Ogg Opus silence read {count} samples, {reader.Rate} Hz, peak {decoded.Max(Math.Abs)}");
        }
        catch (IOException ex) { Console.WriteLine($"SKIP Ogg Opus input: {ex.Message}"); }
    }

    // Fixed single-segment pages for the 20 ms mono DTX silence fixture only.
    static void Page(Stream file, int index, byte flags, int frames, ReadOnlySpan<byte> packet)
    {
        var page = new byte[28 + packet.Length];
        "OggS"u8.CopyTo(page);
        page[5] = flags;
        BinaryPrimitives.WriteInt64LittleEndian(page.AsSpan(6), frames);
        page[14] = 42;
        BinaryPrimitives.WriteInt32LittleEndian(page.AsSpan(18), index);
        page[26] = 1;
        page[27] = (byte)packet.Length;
        packet.CopyTo(page.AsSpan(28));
        uint checksum = 0;
        foreach (byte b in page)
        {
            checksum ^= (uint)b << 24;
            for (int i = 0; i < 8; i++)
                checksum = checksum << 1 ^ ((checksum & 0x80000000) == 0 ? 0 : 0x04c11db7u);
        }
        BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(22), checksum);
        file.Write(page);
    }

    public static void MakeVideo(string path)
    {
        using var session = new Session();
        using var stream = new Com(MFCreateFile(2, 1, 0, path, out var b), b, "新建 MP4");
        using var writer = new Com(MFCreateSinkWriterFromURL(path, stream, 0, out var w), w, "新建 MP4 容器");
        using var h264 = VideoType(true);
        using var yuv = VideoType(false);
        using var aac = EncoderType(Aac, 48000, 1, 128);
        using var pcm = AudioType(Pcm, 48000, 1);
        int video = Add(writer, h264), audio = Add(writer, aac);
        var setInput = (delegate* unmanaged[Stdcall]<nint, int, nint, nint, int>)writer[4];
        int hr = setInput(writer, video, yuv, 0);
        if (hr < 0) throw new NotSupportedException($"H.264 encoder unavailable 0x{hr:X8}");
        Check(setInput(writer, audio, pcm, 0), "设置测试音轨");
        Check(((delegate* unmanaged[Stdcall]<nint, int>)writer[5])(writer), "启动测试视频");
        byte[] picture = new byte[160 * 128 * 3 / 2];
        picture.AsSpan().Fill(128);
        short[] wave = new short[4800];
        for (int i = 0; i < wave.Length; i++)
            wave[i] = (short)(Math.Sin(Math.Tau * 660 * i / 48000) * 8192);
        for (int i = 0; i < 20; i++)
        {
            picture.AsSpan(0, 160 * 128).Fill((byte)(16 + i * 6));
            Write(writer, video, i, picture);
            Write(writer, audio, i, MemoryMarshal.AsBytes(wave.AsSpan()));
        }
        Check(((delegate* unmanaged[Stdcall]<nint, int>)writer[11])(writer), "封装测试视频");
    }

    static int Add(Com writer, Com output)
    {
        int index;
        Check(((delegate* unmanaged[Stdcall]<nint, nint, int*, int>)writer[3])(writer, output, &index), "添加轨道");
        return index;
    }

    static Com VideoType(bool h264)
    {
        var type = AudioType(Format(h264 ? 0x34363248 : 0x3231564e)); // H264 or NV12
        try
        {
            type.Set(Major, Format(0x73646976)); // MFMediaType_Video
            type.Set(new Guid("e2724bb8-e676-4806-b4b2-a8d6efb44ccd"), 2); // Progressive
            if (h264) type.Set(new Guid("20332624-fb0d-4d9e-bd0d-cbf6786c102e"), 100000);
            SetPair("1652c33d-d6b2-4012-b834-72030849a37d", 160, 128); // frame size
            SetPair("c459a2e8-3d2c-4e44-b132-fee5156c7bb0", 10, 1); // fps
            SetPair("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6", 1, 1); // pixel aspect ratio
            return type;
        }
        catch { type.Dispose(); throw; }

        void SetPair(string name, int x, int y)
        {
            Guid key = new(name);
            Check(((delegate* unmanaged[Stdcall]<nint, Guid*, long, int>)type[22])(type, &key, ((long)x << 32) + y), "设置视频格式");
        }
    }

    static void Write(Com writer, int stream, int frame, ReadOnlySpan<byte> data)
    {
        using var buffer = new Com(MFCreateMemoryBuffer(data.Length, out var b), b, "创建缓冲区");
        byte* p = buffer.Lock(out _);
        try { data.CopyTo(new Span<byte>(p, data.Length)); }
        finally { buffer.Unlock(); }
        Check(((delegate* unmanaged[Stdcall]<nint, int, int>)buffer[6])(buffer, data.Length), "设置长度");
        using var sample = new Com(MFCreateSample(out var s), s, "创建测试样本");
        Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)sample[42])(sample, buffer), "关联数据");
        Check(((delegate* unmanaged[Stdcall]<nint, long, int>)sample[36])(sample, frame * 1000000), "设置测试时间戳");
        Check(((delegate* unmanaged[Stdcall]<nint, long, int>)sample[38])(sample, 1000000), "设置测试时长");
        Check(((delegate* unmanaged[Stdcall]<nint, int, nint, int>)writer[6])(writer, stream, sample), "写入测试样本");
    }
}
