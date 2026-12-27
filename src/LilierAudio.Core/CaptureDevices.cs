using static LilierAudio.Core.AudioLanguage;
using System.Runtime.InteropServices;

namespace LilierAudio.Core;

public sealed record AudioDevice(string Id, string Name, bool IsDefault, int Rate, int Channels)
{
    internal int InputChannels { get; init; } = Channels;
    private readonly string _name = Name;
    public string Name
    {
        get
        {
            string name = string.IsNullOrEmpty(_name) ? T("音频设备", "Audio device") : _name;
            if (InputChannels > 2)
                name += T($"（{InputChannels} → 2 声道）", $" ({InputChannels} → 2 channels)");
            return name;
        }
        init => _name = value;
    }

    public override string ToString() => Name;
}

public sealed partial class Capture
{
    public static IReadOnlyList<AudioDevice> Devices(bool microphone)
    {
        var devices = new List<AudioDevice>();
        var enumerator = (IEndpointEnumerator)new Endpoints();
        IEndpointList? list = null;
        try
        {
            string? defaultId = null;
            try { defaultId = DefaultId(enumerator, microphone); }
            catch (COMException e) when ((uint)e.HResult == 0x80070490) { }
            enumerator.Enumerate(microphone ? 1 : 0, 1, out list);
            list.Count(out int count);
            Exception? deviceFailure = null;
            for (int i = 0; i < count; i++)
            {
                IEndpoint? device = null;
                IProperties? store = null;
                IAudio? audio = null;
                try
                {
                    list.Item(i, out device);
                    device.Id(out string id);
                    device.Properties(0, out store);
                    var key = new PropertyKey { Id = new("a45c254e-df1c-4efd-8020-67d146a850e0"), Index = 14 };
                    store.Get(ref key, out var value);
                    string name;
                    try { name = value.Type == 31 ? Marshal.PtrToStringUni(value.Pointer) ?? "" : ""; }
                    finally { PropVariantClear(ref value); }
                    var format = Open(device, out audio);
                    devices.Add(new(id, name, id == defaultId, format.Rate, format.Channels)
                        { InputChannels = format.InputChannels });
                }
                catch (Exception e) when (e is COMException or NotSupportedException or UnauthorizedAccessException)
                {
                    deviceFailure = e;
                }
                finally { Release(audio); Release(store); Release(device); }
            }
            if (devices.Count == 0 && deviceFailure != null)
                throw new InvalidOperationException(Describe(deviceFailure), deviceFailure);
            return devices.OrderByDescending(x => x.IsDefault).ToArray();
        }
        finally { Release(list); Release(enumerator); }
    }

    private static string DefaultId(IEndpointEnumerator enumerator, bool mic)
    {
        enumerator.Default(mic ? 1 : 0, 0, out var device);
        try { device.Id(out string id); return id; }
        finally { Release(device); }
    }

    private readonly record struct MixFormat(int Rate, int InputChannels, int Bits, bool Float,
        (float Left, float Right)[] Matrix)
    {
        public int Channels => Math.Min(2, InputChannels);

        public unsafe void Decode(IntPtr data, Span<float> destination)
        {
            if (Float && InputChannels <= 2)
            {
                new ReadOnlySpan<float>((void*)data, destination.Length).CopyTo(destination);
                return;
            }
            var source = (byte*)data;
            for (int i = 0; i < destination.Length; i += Channels)
            {
                float l = 0, r = 0;
                for (int c = 0; c < InputChannels; c++, source += Bits / 8)
                {
                    float x = Float ? *(float*)source : Bits switch
                    {
                        16 => *(short*)source / 32768f,
                        24 => ((source[0] << 8) | (source[1] << 16) | (source[2] << 24)) / 2147483648f,
                        _ => *(int*)source / 2147483648f
                    };
                    l += Matrix[c].Left * x;
                    r += Matrix[c].Right * x;
                }
                destination[i] = l;
                if (Channels > 1) destination[i + 1] = r;
            }
        }
    }

    // WAVEFORMATEXTENSIBLE speaker bits in ascending order. Give the front
    // speakers priority and normalize each output to avoid adding gain.
    private static (float Left, float Right)[] FoldDown(int channels, uint mask)
    {
        if (channels == 1) return [(1f, 0f)];
        if (channels == 2) return [(1f, 0f), (0f, 1f)];
        var matrix = new (float Left, float Right)[channels];
        if (System.Numerics.BitOperations.PopCount(mask) != channels)
            mask = channels switch { 3 => 7, 4 => 0x33, 5 => 0x37, 6 => 0x3f, 8 => 0x63f, _ => 3 };
        float left = 0, right = 0;
        for (int i = 0; i < channels; i++)
        {
            uint speaker = mask & (0u - mask);
            mask &= ~speaker;
            matrix[i] = speaker switch
            {
                1 => (1f, 0f),
                2 => (0f, 1f),
                0x10 or 0x40 or 0x200 or 0x1000 or 0x8000 => (.707f, 0f),
                0x20 or 0x80 or 0x400 or 0x4000 or 0x20000 => (0f, .707f),
                8 => (.5f, .5f),
                _ => (.707f, .707f)
            };
            left += matrix[i].Left;
            right += matrix[i].Right;
        }
        for (int i = 0; i < channels; ++i)
        {
            matrix[i].Left /= Math.Max(1, left);
            matrix[i].Right /= Math.Max(1, right);
        }
        return matrix;
    }

    private static MixFormat Open(IEndpoint device, out IAudio audio, bool? mic = null)
    {
        Guid iid = typeof(IAudio).GUID;
        device.Activate(ref iid, 23, IntPtr.Zero, out audio);
        audio.MixFormat(out var ptr);
        try
        {
            int tag = (ushort)Marshal.ReadInt16(ptr);
            int channels = Marshal.ReadInt16(ptr, 2), rate = Marshal.ReadInt32(ptr, 4);
            int bits = Marshal.ReadInt16(ptr, 14);
            uint mask = 0;
            if (tag == 0xfffe && Marshal.ReadInt16(ptr, 16) >= 22)
            {
                mask = (uint)Marshal.ReadInt32(ptr, 20);
                var sub = Marshal.PtrToStructure<Guid>(ptr + 24);
                if (sub == new Guid("00000003-0000-0010-8000-00aa00389b71")) tag = 3;
                if (sub == new Guid("00000001-0000-0010-8000-00aa00389b71")) tag = 1;
            }
            if (channels is < 1 or > 32 || rate is < 8000 or > 384000 ||
                !(tag == 3 && bits == 32 || tag == 1 && bits is 16 or 24 or 32) ||
                Marshal.ReadInt16(ptr, 12) != channels * bits / 8)
                throw new NotSupportedException(T("不支持设备的共享模式音频格式。", "The device's shared-mode audio format is unsupported."));
            if (mic.HasValue)
                audio.Initialize(0, mic.Value ? 0 : 0x20000, 2_000_000, 0, ptr, IntPtr.Zero);
            return new(rate, channels, bits, tag == 3, FoldDown(channels, mask));
        }
        finally { Marshal.FreeCoTaskMem(ptr); }
    }

    private static void Release(object? instance)
    {
        if (instance != null) Marshal.ReleaseComObject(instance);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey { public Guid Id; public int Index; }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct Variant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public IntPtr Pointer;
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref Variant value);

    [ComImport, Guid("bcde0395-e52f-467c-8e3d-c4579291692e")]
    private class Endpoints { }

    // Only the used prefix of each Windows COM interface is declared, in SDK vtable order.
    [ComImport, Guid("a95664d2-9614-4f35-a746-de8db63617e6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEndpointEnumerator
    {
        void Enumerate(int flow, uint states, out IEndpointList list);
        void Default(int flow, int role, out IEndpoint endpoint);
        void Get([MarshalAs(UnmanagedType.LPWStr)] string id, out IEndpoint device);
    }

    [ComImport, Guid("0bd7a1be-7a1a-44db-8397-cc5392387b5e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEndpointList
    {
        void Count(out int count);
        void Item(int i, out IEndpoint endpoint);
    }

    [ComImport, Guid("d666063f-1587-4e43-81f1-b948e807363f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEndpoint
    {
        void Activate(ref Guid iid, int context, IntPtr options, out IAudio audio);
        void Properties(int mode, out IProperties store);
        void Id([MarshalAs(UnmanagedType.LPWStr)] out string id);
        void State(out uint state);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IProperties
    {
        void Count(out int count);
        void At(int i, out PropertyKey key);
        void Get(ref PropertyKey key, out Variant value);
    }

    [ComImport, Guid("1cb9ad4c-dbfa-4c32-b178-c2f568a703b2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudio
    {
        void Initialize(int share, int flags, long duration, long period, IntPtr format, IntPtr session);
        void BufferSize(out int frames);
        void Latency(out long latency);
        void Padding(out int frames);
        void Supports(int mode, IntPtr format, out IntPtr closest);
        void MixFormat(out IntPtr format);
        void Period(out long normal, out long min);
        void Start();
        void Stop();
        void Reset();
        void SetEvent(IntPtr evt);
        void Service(ref Guid iid, out IPackets packets);
    }

    [ComImport, Guid("c8adbd64-e71e-48a0-a4de-185c395cd317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPackets
    {
        void Get(out IntPtr data, out int frames, out uint flags, out ulong position, out long qpc);
        void Release(int frames);
        void Next(out int frames);
    }
}
