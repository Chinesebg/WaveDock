namespace WaveDock.Audio;

internal sealed class Recording(Source? mic, Source? system, string directory,
    AudioOptions? options = null, string[]? fallbackFolders = null)
{
    public AudioOptions Format { get; } = options ?? new();
    public Spectrum Analyzer { get; } = new(options?.Rate ?? 48000);
    private volatile string? activeFolder;
    public string ActiveFolder => activeFolder ?? directory;
    public bool Redirected => !StringComparer.OrdinalIgnoreCase.Equals(ActiveFolder, directory);
    private volatile bool stop, pause;
    public volatile bool Paused, Started;
    public volatile float MicGain = 1, SystemGain = 1;
    private float micPeak, systemPeak;
    private long frames;
    public TimeSpan Duration => TimeSpan.FromSeconds(Interlocked.Read(ref frames) / (double)Format.Rate);
    public IReadOnlyList<string> Paths { get; private set; } = [];
    public string? SavedPath => Paths.LastOrDefault();
    public int Parts => Paths.Count;
    public string? Error { get; private set; }
    public float ReadMic() => Interlocked.Exchange(ref micPeak, 0);
    public float ReadSystem() => Interlocked.Exchange(ref systemPeak, 0);
    public void SetPaused(bool value) => pause = value;
    public void Stop() => stop = true;

    public Task Run() => Task.Factory.StartNew(Record, CancellationToken.None,
        TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private static T Device<T>(Source source, bool input, string stage, Func<T> operation)
    {
        try { return operation(); }
        catch (Exception ex)
        {
            string advice = input ? "请检查麦克风权限或更换输入设备" :
                source.Pid > 0 ? "请确认应用仍在运行，刷新后重新选择" : "请刷新并选择实际播放声音的设备";
            throw new InvalidOperationException($"{stage}失败（{source.Name}），{advice}。0x{ex.HResult:X8}", ex);
        }
    }

    private Wasapi? Open(Source? source, bool input) => source == null ? null :
        Device(source, input, "打开声源", () => new Wasapi(source, input, Format.Rate));

    private WaveFile CreateFile()
    {
        Exception? first = null;
        foreach (string path in new[] { directory }.Concat(fallbackFolders ?? []).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Path.IsPathFullyQualified(path)) continue;
            try
            {
                var file = new WaveFile(path, options: Format);
                activeFolder = path;
                return file;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                first ??= ex;
            }
        }
        throw new IOException($"无法写入“{directory}”。请点“更改”选择可写目录。0x{first?.HResult:X8}", first);
    }

    private void Record()
    {
        if (mic == null && system == null) { Error = "请至少选择一个声源。"; return; }
        try
        {
            using var input = Open(mic, true);
            using var desktop = Open(system, false);
            if (stop) return;
            using var file = CreateFile();
            try
            {
                while (!stop)
                {
                    Analyzer.Reset();
                    var mixer = new Mixer(Mixer.Now, Format, Analyzer);
                    if (input != null) Device(mic!, true, "启动麦克风", () => { input.Start(); return true; });
                    if (desktop != null) Device(system!, false, "启动电脑回录", () => { desktop.Start(); return true; });
                    Paused = false;
                    Started = true;
                    long before = file.TotalBytes / Format.FrameBytes;
                    void Input(float[] data, int n, long time, uint flags) =>
                        micPeak = Math.Max(micPeak, mixer.Push(0, data, n, time, flags, MicGain));
                    void Desktop(float[] data, int n, long time, uint flags) =>
                        systemPeak = Math.Max(systemPeak, mixer.Push(1, data, n, time, flags, SystemGain));
                    Action<float[], int, long, uint> sendInput = Input, sendDesktop = Desktop;
                    void Drain()
                    {
                        try
                        {
                            input?.Drain(sendInput);
                            desktop?.Drain(sendDesktop);
                        }
                        catch (Exception ex)
                        {
                            mixer.Flush(Math.Min(mixer.FrameAt(Mixer.Now), Interlocked.Read(ref frames) - before + Format.Rate), file);
                            throw new InvalidOperationException($"音频读取中断，请刷新声源后重试。0x{ex.HResult:X8}", ex);
                        }
                    }

                    long last = 0;
                    while (!stop && !pause)
                    {
                        Drain();
                        long now = mixer.FrameAt(Mixer.Now);
                        if (now - last > Format.Rate * 5)
                            throw new InvalidOperationException("系统长时间挂起，录音已中断。");
                        last = now;
                        // A short hold permits packets from both devices to reach the timeline.
                        mixer.Flush(now - Format.Rate / 10, file);
                        Interlocked.Exchange(ref frames, before + now);
                        Thread.Sleep(6);
                    }
                    long end = Math.Min(mixer.FrameAt(Mixer.Now), last + Format.Rate);
                    Thread.Sleep(35);
                    Drain();
                    mixer.Flush(end, file);
                    Interlocked.Exchange(ref frames, file.TotalBytes / Format.FrameBytes);
                    input?.Stop();
                    desktop?.Stop();
                    Paused = true;
                    while (pause && !stop) Thread.Sleep(15);
                }
            }
            finally
            {
                if (file.TotalBytes > 0) Paths = file.Paths.ToArray();
                else
                {
                    file.Dispose();
                    File.Delete(file.PathName);
                }
            }
        }
        catch (Exception ex)
        {
            Error = ex switch
            {
                UnauthorizedAccessException => $"无法写入“{ActiveFolder}”，请更改保存位置。0x{ex.HResult:X8}",
                System.Runtime.InteropServices.COMException => $"音频设备中断，请刷新后重试。0x{ex.HResult:X8}",
                _ => ex.Message
            };
        }
    }
}
