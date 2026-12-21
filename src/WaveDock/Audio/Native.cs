using System.Runtime.InteropServices;

namespace WaveDock.Audio;

// Only the methods up to the last used vtable slot are declared.
[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IDeviceEnumerator
{
    void EnumAudioEndpoints(int flow, uint state, out IDevices list);
    void GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
    void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice device);
}

[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IDevices
{
    void GetCount(out uint count);
    void Item(uint index, out IDevice device);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IDevice
{
    void Activate(in Guid iid, uint context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    void OpenPropertyStore(int mode, out IProperties store);
    void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
}

[StructLayout(LayoutKind.Sequential)]
internal struct PropertyKey
{
    public Guid Id;
    public uint Index;
}

[StructLayout(LayoutKind.Explicit, Size = 24)]
internal struct Variant
{
    [FieldOffset(0)] public ushort Type;
    [FieldOffset(8)] public IntPtr String;
    [FieldOffset(8)] public uint BlobSize;
    [FieldOffset(16)] public IntPtr Blob;
}

[ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IProperties
{
    void GetCount(out uint count);
    void GetAt(uint index, out PropertyKey key);
    void GetValue(in PropertyKey key, out Variant value);
}

[StructLayout(LayoutKind.Sequential, Pack = 2)]
internal struct WaveFormat
{
    public ushort Tag, Channels;
    public int Rate, BytesPerSecond;
    public ushort Align, Bits, Extra;
}

[ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioClient
{
    void Initialize(int mode, uint flags, long duration, long period, in WaveFormat format, IntPtr session);
    void GetBufferSize(out uint frames);
    void GetStreamLatency(out long latency);
    void GetCurrentPadding(out uint padding);
    void IsFormatSupported(int mode, IntPtr format, out IntPtr closest);
    void GetMixFormat(out IntPtr format);
    void GetDevicePeriod(out long normal, out long minimum);
    void Start();
    void Stop();
    void Reset();
    void SetEventHandle(IntPtr handle);
    void GetService(in Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
}

[ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ICapture
{
    void GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong position, out ulong qpc);
    void ReleaseBuffer(uint frames);
    void GetNextPacketSize(out uint frames);
}

[ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IActivation
{
    void GetActivateResult(out int result, [MarshalAs(UnmanagedType.IUnknown)] out object client);
}

[ComVisible(true), Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface ICompletion
{
    [PreserveSig] int ActivateCompleted(IActivation operation);
}

[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
public sealed class Completion : ICompletion
{
    internal readonly TaskCompletionSource<IAudioClient> Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public int ActivateCompleted(IActivation operation)
    {
        try
        {
            operation.GetActivateResult(out int result, out object client);
            Marshal.ThrowExceptionForHR(result);
            Ready.TrySetResult((IAudioClient)client);
        }
        catch (Exception ex) { Ready.TrySetException(ex); }
        return 0;
    }
}

internal static class Native
{
    [DllImport("ole32.dll")] internal static extern int PropVariantClear(ref Variant value);

    [DllImport("Mmdevapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int ActivateAudioInterfaceAsync(string path, in Guid iid, in Variant args,
        ICompletion handler, out IActivation operation);

    internal static IDeviceEnumerator Enumerator() =>
        (IDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new("BCDE0395-E52F-467C-8E3D-C4579291692E"), true)!)!;

    internal static void Release(object? value)
    {
        if (value != null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value);
    }

    internal static IAudioClient OpenDevice(string id)
    {
        var enumerator = Enumerator();
        try
        {
            enumerator.GetDevice(id, out var device);
            try
            {
                device.Activate(typeof(IAudioClient).GUID, 23, IntPtr.Zero, out var client);
                return (IAudioClient)client;
            }
            finally { Release(device); }
        }
        finally { Release(enumerator); }
    }

    internal static IAudioClient OpenProcess(int pid)
    {
        var handler = new Completion();
        var args = new Variant { Type = 65, BlobSize = 12, Blob = Marshal.AllocCoTaskMem(12) };
        try
        {
            // AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK, PID, INCLUDE_TARGET_PROCESS_TREE
            Marshal.Copy(new[] { 1, pid, 0 }, 0, args.Blob, 3);
            Marshal.ThrowExceptionForHR(ActivateAudioInterfaceAsync(@"VAD\Process_Loopback",
                typeof(IAudioClient).GUID, args, handler, out var operation));
            try { return handler.Ready.Task.WaitAsync(TimeSpan.FromSeconds(8)).GetAwaiter().GetResult(); }
            finally { Release(operation); GC.KeepAlive(handler); }
        }
        finally { Marshal.FreeCoTaskMem(args.Blob); }
    }
}
