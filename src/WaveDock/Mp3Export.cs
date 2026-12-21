using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using WaveDock.Audio;

namespace WaveDock;

internal static class Mp3Export
{
    public static async Task<string> ConvertAsync(Recording session)
    {
        string last = "";
        foreach (string path in session.Paths)
        {
            using var input = File.OpenRead(path);
            string destination = Path.ChangeExtension(path, ".mp3");
            var output = new FileStream(destination, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            try
            {
                using (output)
                using (var source = input.AsRandomAccessStream())
                using (var target = output.AsRandomAccessStream())
                {
                    var profile = MediaEncodingProfile.CreateMp3(AudioEncodingQuality.High);
                    profile.Audio = AudioEncodingProperties.CreateMp3((uint)session.Format.Rate,
                        (uint)session.Format.Channels, (uint)session.Format.Mp3Kbps * 1000);
                    var job = await new MediaTranscoder().PrepareStreamTranscodeAsync(source, target, profile);
                    if (!job.CanTranscode) throw new IOException($"Windows 编码器不可用（{job.FailureReason}）。");
                    await job.TranscodeAsync();
                    await target.FlushAsync();
                    if (target.Size < 128) throw new IOException("MP3 内容为空。");
                }
                last = destination;
            }
            catch
            {
                try { File.Delete(destination); } catch { }
                throw;
            }
        }
        // Keep all originals until every part is encoded.
        foreach (string path in session.Paths)
        {
            try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        return last;
    }
}
