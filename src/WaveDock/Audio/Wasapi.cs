using System.Runtime.InteropServices;

namespace WaveDock.Audio;

internal sealed class Wasapi : IDisposable
{
    private readonly IAudioClient client;
    private readonly ICapture reader;
    private readonly AutoResetEvent? signal;
    private float[] buffer = new float[8192];
    private bool started;

    public Wasapi(Source source, bool microphone, int rate = 48000)
    {
        client = source.Pid > 0 ? Native.OpenProcess(source.Pid) : Native.OpenDevice(source.Id);
        try
        {
            const uint loopback = 0x20000, eventCallback = 0x40000;
            const uint autoConvert = 0x80000000, highQuality = 0x08000000;
            // Let the shared-mode engine map native sample rates and channel layouts to PCM.
            uint flags = microphone ? 0 : loopback;
            flags |= source.Pid > 0 ? eventCallback : autoConvert | highQuality;
            var format = new WaveFormat { Tag = 3, Channels = 2, Rate = rate,
                BytesPerSecond = rate * 8, Align = 8, Bits = 32 };
            client.Initialize(0, flags, 2_000_000, 0, format, IntPtr.Zero);
            if (source.Pid > 0)
            {
                signal = new AutoResetEvent(false);
                client.SetEventHandle(signal.SafeWaitHandle.DangerousGetHandle());
            }
            client.GetService(typeof(ICapture).GUID, out var service);
            reader = (ICapture)service;
        }
        catch { Native.Release(client); signal?.Dispose(); throw; }
    }

    public void Start() { client.Start(); started = true; }
    public void Stop()
    {
        if (!started) return;
        client.Stop();
        started = false;
        client.Reset();
    }

    public void Drain(Action<float[], int, long, uint> consume)
    {
        for (int packet = 0; packet < 128; packet++)
        {
            reader.GetNextPacketSize(out uint pending);
            if (pending == 0) return;
            reader.GetBuffer(out var data, out uint frames, out uint flags, out _, out ulong qpc);
            if (frames == 0) return;
            int samples = checked((int)frames * 2);
            try
            {
                if (buffer.Length < samples) buffer = new float[samples];
                if ((flags & 2) != 0) Array.Clear(buffer, 0, samples);
                else Marshal.Copy(data, buffer, 0, samples);
            }
            finally { reader.ReleaseBuffer(frames); }
            consume(buffer, (int)frames, (long)qpc, flags);
        }
    }

    public void Dispose()
    {
        if (started) { try { client.Stop(); } catch (Exception) { } }
        Native.Release(reader);
        Native.Release(client);
        signal?.Dispose();
    }
}
