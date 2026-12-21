using WaveDock.Audio;

static void Check(bool value, string name)
{
    if (!value) throw new Exception("Failed: " + name);
    Console.WriteLine("PASS " + name);
}

static short Sample(byte[] file, int frame, int channel = 0) =>
    BitConverter.ToInt16(file, 44 + 4 * frame + channel * 2);

static void VerifyHeader(byte[] data, int frames)
{
    Check(data.Length == 44 + frames * 4 && data.AsSpan(0, 4).SequenceEqual("RIFF"u8)
        && data.AsSpan(8, 4).SequenceEqual("WAVE"u8)
        && BitConverter.ToInt32(data, 4) == data.Length - 8
        && BitConverter.ToInt32(data, 40) == frames * 4
        && BitConverter.ToInt32(data, 24) == 48000
        && BitConverter.ToInt16(data, 22) == 2
        && BitConverter.ToInt16(data, 34) == 16, "WAV header and frame count");
}

var temp = Path.Combine(Path.GetTempPath(), "WaveDockTest_" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(temp);
try
{
    string path;
    const long start = 100_000_000;
    const int n = 480;
    var mic = Enumerable.Repeat(8000f / 32768, n * 2).ToArray();
    var app = Enumerable.Range(0, n * 2).Select(i => (i % 2 == 0 ? 12000f : -12000f) / 32768).ToArray();
    using (var file = new WaveFile(temp))
    {
        path = file.PathName;
        var mixer = new Mixer(start);
        mixer.Push(0, mic, n, start, 0, .5f);
        mixer.Push(0, mic, n, start + 100_000, 0, 1);
        mixer.Push(1, app, n, start + 100_000, 0, 1);
        mixer.Push(1, app, n, start + 400_000, 0, 1);
        mixer.Flush(5 * n, file);
        mixer.Push(0, mic, n, start + 500_000, 0, 1.5f);
        mixer.Push(1, Enumerable.Repeat(1f, n * 2).ToArray(), n, start + 500_000, 0, 1);
        mixer.Flush(n * 6, file);
        for (int i = 6; i < 500; i++) mixer.Flush(n * (i + 1), file);
        mixer.Push(1, app, n, start + 50_000_000, 0, 1);
        mixer.Flush(501 * n, file);
    }
    var data = File.ReadAllBytes(path);
    VerifyHeader(data, 501 * n);
    Check(Sample(data, 10) == 4000, "mic gain");
    Check(Sample(data, n) == 20000 && Sample(data, n, 1) == -4000, "stereo summing");
    Check(Sample(data, n * 3) == 0 && Sample(data, n * 4) == 12000, "silent gap, then desktop only");
    Check(Sample(data, n * 5) > 30000, "no integer overflow at high levels");
    Check(Sample(data, n * 400) == 0 && Sample(data, n * 500, 1) == -12000, "ring wrap, no stale sound");
    string parts = Path.Combine(temp, "parts");
    using (var file = new WaveFile(parts, 400))
    {
        bool rejected = false;
        try { file.Write(new byte[3]); }
        catch (ArgumentException) { rejected = true; }
        Check(rejected && file.TotalBytes == 0, "reject partial PCM frames before writing");
        file.Write(new byte[880]);
    }
    var files = Directory.GetFiles(parts).OrderBy(s => s, StringComparer.Ordinal).ToList();
    Check(files.Count == 3, "automatic split");
    VerifyHeader(File.ReadAllBytes(files[0]), 100);
    VerifyHeader(File.ReadAllBytes(files[2]), 20);
    foreach (var rate in new[] {44100, 48000})
    foreach (var channels in new[] {1, 2})
    foreach (var bits in new[] {16, 24})
    {
        var format = new AudioOptions(rate, bits, channels);
        string testFile;
        var spectrum = new Spectrum(rate);
        using (var file = new WaveFile(temp, options: format))
        {
            testFile = file.PathName;
            const int length = Spectrum.Size + 1;
            var mix = new Mixer(start, format, spectrum);
            var samples = new float[length * 2];
            for (int i = 0; i < length; i++)
            {
                samples[2*i] = .65f * MathF.Sin(2 * MathF.PI * 440 * i / rate);
                samples[2*i+1] = channels == 1 ? 0 : -samples[2*i];
            }
            mix.Push(1, samples, length, start, 0, 1);
            mix.Flush(length, file);
            var levels = new float[80];
            Check(Math.Abs(spectrum.Read(levels) - 440) < 6 && levels.Max() > .65,
                $"FFT 440 Hz {rate}/{channels}/{bits}");
            spectrum.Reset();
            Check(spectrum.Read(levels) == 0 && levels.Max() == 0, "silent reset");
        }
        byte[] wave = File.ReadAllBytes(testFile);
        int bytes = (Spectrum.Size + 1) * format.FrameBytes;
        Check(BitConverter.ToInt32(wave, 24) == rate && BitConverter.ToInt16(wave, 22) == channels &&
            BitConverter.ToInt16(wave, 34) == bits && BitConverter.ToInt32(wave, 28) == rate * format.FrameBytes &&
            BitConverter.ToInt32(wave, 40) == bytes && wave.Length == 44 + bytes + bytes % 2 &&
            BitConverter.ToInt32(wave, 4) == wave.Length - 8, "format, data, RIFF padding");
        if (bits == 24) Check(wave[44 + format.FrameBytes] != 0, "24-bit precision");
    }
    var empty = new Recording(null, null, temp);
    await empty.Run();
    Check(empty.Error != null && empty.SavedPath == null, "reject missing source");
    if (args.Contains("--probe"))
    {
        Console.WriteLine($"Inputs {Devices.Endpoints(true).Count}, outputs {Devices.Endpoints(false).Count}");
        foreach (var device in Devices.Endpoints(false))
        {
            foreach (var rate in new[] {44100, 48000})
            {
                using var probe = new Wasapi(device, false, rate);
                probe.Start();
                probe.Stop(); // Validate initialization only. Never read live endpoint samples.
            }
            Console.WriteLine("Output format OK");
        }
        var own = new Source("self", "self", Environment.ProcessId);
        foreach(var rate in new[] {44100, 48000})
        using (var stream = new Wasapi(own, false, rate))
        {
            stream.Start();
            Thread.Sleep(180);
            int frames = 0;
            stream.Drain((_, count, _, _) => frames += count);
            stream.Stop();
            Console.WriteLine($"Process loopback packet frames: {frames}");
        }
        var invalid = new Recording(null, own, path);
        await invalid.Run();
        Check(invalid.Error?.Contains("无法写入") == true && !invalid.Error.Contains("麦克风"), "directory error only");
        var session = new Recording(null, own, path, fallbackFolders: [temp]);
        Task run = session.Run();
        for (int i = 0; !session.Started && !run.IsCompleted && i < 200; i++) await Task.Delay(50);
        Check(session.Started, "session started " + session.Error);
        Check(session.Redirected && session.ActiveFolder == temp, "recording folder fallback");
        await Task.Delay(460);
        session.SetPaused(true);
        await Task.Delay(220);
        var paused = session.Duration;
        await Task.Delay(250);
        Check(session.Paused && session.Duration == paused, "time frozen on pause");
        session.SetPaused(false);
        await Task.Delay(420);
        session.Stop();
        await run.WaitAsync(TimeSpan.FromSeconds(5));
        Check(session.Error == null && session.SavedPath != null, "stop and finalize " + session.Error);
        Check(session.Duration > paused + TimeSpan.FromMilliseconds(200), "resume");
        VerifyHeader(File.ReadAllBytes(session.SavedPath!), (int)Math.Round(session.Duration.TotalSeconds * 48000));
    }
}
finally
{
    foreach (var file in Directory.EnumerateFiles(temp, "*.wav", SearchOption.AllDirectories)) File.Delete(file);
    string parts = Path.Combine(temp, "parts");
    if (Directory.Exists(parts)) Directory.Delete(parts);
    Directory.Delete(temp);
}
