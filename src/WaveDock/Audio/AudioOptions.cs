namespace WaveDock.Audio;

internal sealed record AudioOptions(int Rate = 48000, int Bits = 16, int Channels = 2, int Mp3Kbps = 0)
{
    public int FrameBytes => Channels * Bits / 8;
    public bool IsMp3 => Mp3Kbps > 0;
    public bool Valid => Rate is 44100 or 48000 && Channels is 1 or 2 &&
        (IsMp3 ? Bits == 16 && (Mp3Kbps == 128 || Channels == 2 && Mp3Kbps is 192 or 320)
            : Bits is 16 or 24 && Mp3Kbps == 0);
    public string Caption => string.Join("  /  ", IsMp3 ? "MP3" : "WAV",
        Rate == 48000 ? "48 kHz" : "44.1 kHz", IsMp3 ? $"{Mp3Kbps} kbps" : $"{Bits} bit",
        Channels == 2 ? "立体声" : "单声道");
}
