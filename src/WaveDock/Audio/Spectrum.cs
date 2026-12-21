using System.Numerics;

namespace WaveDock.Audio;

// Pack L and R into one complex FFT. Combining energy at ±k preserves anti-phase stereo.
internal sealed class Spectrum
{
    internal const int Size = 4096;
    private static readonly double[] Window = Enumerable.Range(0, Size)
        .Select(i => .5 - .5 * Math.Cos(2 * Math.PI * i / Size)).ToArray();
    private static readonly Complex[] Twiddles = Enumerable.Range(0, Size/2)
        .Select(k => Complex.FromPolarCoordinates(1, -2 * Math.PI * k / Size)).ToArray();
    private readonly Complex[] input = new Complex[Size], work = new Complex[Size];
    private readonly double[] power = new double[Size/2];
    private readonly int rate;
    private int cursor, since;
    internal double PeakHz { get; private set; }

    public Spectrum(int rate) => this.rate = rate;

    public void Add(float left, float right)
    {
        input[cursor] = new(left, right);
        cursor = (cursor + 1) % Size;
        if (++since < Size / 2) return;
        since = 0;
        int reverse = 0;
        for (int i = 0; i < Size; i++)
        {
            work[reverse] = input[(cursor + i) % Size] * Window[i];
            int bit = Size >> 1;
            while ((reverse & bit) != 0) { reverse ^= bit; bit >>= 1; }
            reverse |= bit;
        }
        for (int span = 2; span <= Size; span *= 2)
        {
            for (int start = 0; start < Size; start += span)
            for (int k = 0; k < span / 2; k++)
            {
                int a = start + k, b = a + span / 2;
                Complex t = work[b] * Twiddles[k * Size / span];
                work[b] = work[a] - t;
                work[a] += t;
            }
        }
        lock (power)
        {
            int peak = 0;
            for (int i = 1; i < Size / 2; i++)
            {
                double hz = (double)i * rate / Size;
                if (hz < 30 || hz > 20000) continue;
                power[i] = (Energy(work[i]) + Energy(work[Size-i])) * 4 / (Size * Size);
                if (power[i] > power[peak]) peak = i;
            }
            PeakHz = power[peak] < 1e-7 ? 0 : peak * (double)rate / Size;
        }
    }

    private static double Energy(Complex z) => z.Real * z.Real + z.Imaginary * z.Imaginary;

    public double Read(Span<float> bands)
    {
        bands.Clear();
        if (bands.IsEmpty) return 0;
        lock (power)
        {
            for (int i = 1; i < power.Length; i++)
            {
                if (power[i] < 1e-7) continue;
                double hz = i * (double)rate / Size;
                int index = (int)(Math.Log(hz / 30) / Math.Log(20000.0 / 30) * bands.Length);
                index = Math.Clamp(index, 0, bands.Length - 1);
                float value = (float)Math.Clamp(1 + 10 * Math.Log10(power[i]) / 70, 0, 1);
                bands[index] = Math.Max(bands[index], value);
            }
            return PeakHz;
        }
    }

    public void Reset()
    {
        cursor = since = 0;
        Array.Clear(input);
        lock (power) { Array.Clear(power); PeakHz = 0; }
    }
}
