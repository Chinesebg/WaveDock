using System.Buffers.Binary;

namespace WaveDock.Audio;

internal sealed class WaveFile : IDisposable
{
    private readonly string directory, stem;
    private readonly int limit;
    private readonly AudioOptions format;
    internal List<string> Paths { get; } = new();
    private FileStream stream;
    private long checkpoint;
    public string PathName => stream.Name;
    public int Parts { get; private set; }
    public long TotalBytes { get; private set; }

    public WaveFile(string directory, int limit = 2_000_000_000, AudioOptions? options = null)
    {
        this.directory = directory;
        format = options ?? new();
        if (!format.Valid || limit < format.FrameBytes) throw new ArgumentException("录音参数无效。");
        this.limit = limit - limit % format.FrameBytes;
        Directory.CreateDirectory(directory);
        stem = $"录音_{DateTime.Now:yyyyMMdd_HHmmss_fff}_{Guid.NewGuid().ToString("N")[..4]}";
        stream = Create();
    }

    private FileStream Create()
    {
        Parts++;
        string suffix = Parts == 1 ? "" : $"_{Parts:D2}";
        var file = new FileStream(Path.Combine(directory, stem + suffix + ".wav"),
            FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536);
        try
        {
            Span<byte> header = stackalloc byte[44];
            header.Clear();
            "RIFF"u8.CopyTo(header);
            BinaryPrimitives.WriteUInt32LittleEndian(header[4..], 36);
            "WAVEfmt "u8.CopyTo(header[8..]);
            header[16] = 16;
            header[20] = 1;
            header[22] = (byte)format.Channels;
            BinaryPrimitives.WriteInt32LittleEndian(header[24..], format.Rate);
            BinaryPrimitives.WriteInt32LittleEndian(header[28..], format.Rate * format.FrameBytes);
            header[32] = (byte)format.FrameBytes;
            header[34] = (byte)format.Bits;
            "data"u8.CopyTo(header[36..]);
            file.Write(header);
            file.Flush();
            Paths.Add(file.Name);
            checkpoint = 44;
            return file;
        }
        catch { file.Dispose(); throw; }
    }

    public void Write(ReadOnlySpan<byte> data)
    {
        if (data.Length % format.FrameBytes != 0)
            throw new ArgumentException("PCM 数据必须包含完整的音频帧。", nameof(data));
        while (!data.IsEmpty)
        {
            int remaining = limit - (int)(stream.Position - 44);
            if (remaining == 0)
            {
                Close();
                stream = Create();
                remaining = limit;
            }
            int n = Math.Min(remaining, data.Length);
            stream.Write(data[..n]);
            TotalBytes += n;
            data = data[n..];
            if (stream.Position - checkpoint >= format.Rate * format.FrameBytes * 5) UpdateHeader();
        }
    }

    private void UpdateHeader()
    {
        long end = stream.Position;
        int pad = (int)(end & 1);
        if (pad != 0) stream.WriteByte(0);
        Span<byte> size = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(size, (int)(end + pad - 8));
        stream.Position = 4;
        stream.Write(size);
        BinaryPrimitives.WriteInt32LittleEndian(size, (int)(end - 44));
        stream.Position = 40;
        stream.Write(size);
        stream.Position = checkpoint = end;
        stream.Flush();
    }

    private void Close()
    {
        if (!stream.CanWrite) return;
        try { UpdateHeader(); }
        finally { stream.Dispose(); }
    }

    public void Dispose() => Close();
}
