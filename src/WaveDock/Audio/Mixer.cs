using System.Diagnostics;
using System.Buffers.Binary;

namespace WaveDock.Audio;

// One clock and one output timeline for both inputs, including loopback gaps.
internal sealed class Mixer
{
    private const int Capacity = 96000;
    private readonly float[] mix = new float[Capacity * 2];
    private readonly byte[] output = new byte[4800 * 6];
    private readonly long[] next = [-1, -1];
    private readonly long origin;
    private readonly AudioOptions format;
    private readonly Spectrum? spectrum;
    private long written;

    public Mixer(long origin, AudioOptions? format = null, Spectrum? spectrum = null)
    {
        this.origin = origin;
        this.format = format ?? new();
        this.spectrum = spectrum;
    }

    public static long Now => (long)(Stopwatch.GetTimestamp() * (10_000_000.0 / Stopwatch.Frequency));
    public long FrameAt(long stamp) => (stamp - origin) * format.Rate / 10_000_000;

    public float Push(int channel, float[] data, int count, long stamp, uint flags, float gain)
    {
        long frame = FrameAt(stamp);
        if ((flags & 4) != 0 || stamp == 0 || frame < written - format.Rate || frame > written + Capacity - count)
            frame = FrameAt(Now) - count;
        if (next[channel] >= 0 && Math.Abs(frame - next[channel]) <= 48) frame = next[channel];
        next[channel] = frame + count;
        float peak = 0;
        for (int i = 0; i < count; i++, frame++)
        {
            if (frame < written || frame >= written + Capacity) continue;
            int pos = (int)(frame % Capacity) * 2;
            float l = data[2 * i] * gain, r = data[2 * i + 1] * gain;
            peak = Math.Max(peak, Math.Max(Math.Abs(l), Math.Abs(r)));
            mix[pos] += l;
            mix[pos + 1] += r;
        }
        return Math.Min(1, peak);
    }

    public void Flush(long untilFrame, WaveFile file)
    {
        while (written < untilFrame)
        {
            int count = (int)Math.Min(untilFrame - written, 4800);
            int offset = 0;
            for (int i = 0; i < count; i++)
            {
                int p = (int)((written + i) % Capacity) * 2;
                float l = mix[p], r = mix[p+1];
                mix[p] = mix[p + 1] = 0;
                if (format.Channels == 1) l = r = (l + r) * .5f;
                l = Limit(l);
                r = Limit(r);
                Pack(l, ref offset);
                if (format.Channels == 2) Pack(r, ref offset);
                spectrum?.Add(l, r);
            }
            file.Write(output.AsSpan(0, offset));
            written += count;
        }
    }

    private void Pack(float sample, ref int offset)
    {
        if (format.Bits == 16)
        {
            BinaryPrimitives.WriteInt16LittleEndian(output.AsSpan(offset),
                (short)Math.Clamp((int)MathF.Round(sample * 32768), -32768, 32767));
            offset += 2;
        }
        else
        {
            int pcm = Math.Clamp((int)MathF.Round(sample * 8388608), -8388608, 8388607);
            output[offset++] = (byte)pcm;
            output[offset++] = (byte)(pcm >> 8);
            output[offset++] = (byte)(pcm >> 16);
        }
    }

    private static float Limit(float value)
    {
        float level = Math.Abs(value);
        if (level <= .92f) return value;
        return MathF.CopySign(.92f + .08f * MathF.Tanh((level - .92f) / .08f), value);
    }
}
