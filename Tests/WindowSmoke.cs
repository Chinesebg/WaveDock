using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml;
using Windows.Graphics.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;

namespace WaveDock;
public sealed partial class MainWindow
{
    private async Task WindowSmoke()
    {
        string dir = System.IO.Path.GetFullPath(System.IO.Path.Combine(AppContext.BaseDirectory, "../../../../obj"));
        string log = System.IO.Path.Combine(dir, "ui-test.log");
        string layout = System.IO.Path.Combine(dir, "layout-test.log");
        File.WriteAllText(layout, "");
        File.WriteAllText(log, "RUNNING\n");
        async Task Capture(string name)
        {
            await Task.Delay(420);
            var render = new RenderTargetBitmap();
            int width = (int)Math.Min(1300, Root.ActualWidth * Root.XamlRoot.RasterizationScale);
            await render.RenderAsync(Root, width, (int)Math.Round(width * Root.ActualHeight / Root.ActualWidth));
            var origin = RecorderPanel.TransformToVisual(Viewport).TransformPoint(new Windows.Foundation.Point(0,0));
            var bottom = StorageCard.TransformToVisual(Viewport).TransformPoint(new Windows.Foundation.Point(0, StorageCard.ActualHeight));
            double left = origin.X, right = Viewport.ActualWidth - left - RecorderPanel.ActualWidth;
            double top = origin.Y, gap = Viewport.ActualHeight - bottom.Y;
            File.AppendAllText(layout, $"{name} {Viewport.ActualWidth:0}x{Viewport.ActualHeight:0} margins L{left:0} R{right:0} T{top:0} B{gap:0} clock {Clock.FontSize:0}\n");
            var pixels = (await render.GetPixelsAsync()).ToArray();
            using (var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream())
            {
                var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
                encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
                    (uint)render.PixelWidth, (uint)render.PixelHeight, 96, 96, pixels);
                await encoder.FlushAsync();
                stream.Seek(0);
                using var file = File.Create(System.IO.Path.Combine(dir, name + ".png"));
                await stream.AsStreamForRead().CopyToAsync(file);
            }
        }
        try
        {
            await Task.Delay(500);
            void Check(bool value)
            {
                if (!value) throw new Exception(ThemeText.Text + " / " + Summary.Text + Environment.StackTrace);
            }
            Check(MainButton.IsEnabled);
            format = new();
            SelectTheme(LightTheme, null!);
            await Capture("light");
            Check(Root.ActualTheme == ElementTheme.Light && LightTheme.IsChecked && ReadAppearance() == ElementTheme.Light);
            await ShowFormat();
            SelectTheme(DarkTheme, null!);
            await Capture("dark");
            Check(Root.ActualTheme == ElementTheme.Dark && DarkTheme.IsChecked && ReadAppearance() == ElementTheme.Dark);
            Check(MicToggle.IsOn && SystemToggle.IsOn);
            await ShowFormat();
            var presenter = (Microsoft.UI.Windowing.OverlappedPresenter)AppWindow.Presenter;
            presenter.Maximize();
            await Task.Delay(380);
            await Capture("max-dark");
            Check(Math.Abs(RecorderPanel.TransformToVisual(Viewport).TransformPoint(new Windows.Foundation.Point(0,0)).X
                - (Viewport.ActualWidth - RecorderPanel.ActualWidth) / 2) < 2);
            Check(Clock.FontSize >= 62 && Viewport.ScrollableHeight < 2);
            SelectTheme(LightTheme, null!);
            await Capture("max-light");
            presenter.Restore();
            await Task.Delay(450);
            SelectTheme(DarkTheme, null!);
            MicToggle.IsOn = false;
            Check(!MicList.IsEnabled && MainButton.IsEnabled && SystemList.IsEnabled);
            SystemToggle.IsOn = false;
            Check(!MainButton.IsEnabled);
            MicToggle.IsOn = true;
            Check(MainButton.IsEnabled && MicList.IsEnabled && !SystemList.IsEnabled);
            await SwitchMode(true);
            Check(!MainButton.IsEnabled && SystemList.SelectedIndex == -1);
            await SwitchMode(false);
            Check(MainButton.IsEnabled);
            AppWindow.Resize(new Windows.Graphics.SizeInt32(760, 680));
            await Task.Delay(350);
            await Capture("compact");
            Check(Mode.TransformToVisual(SystemToggle).TransformPoint(new Windows.Foundation.Point(Mode.ActualWidth, 0)).X < 0);
            MicToggle.IsOn = false;
            await SwitchMode(true);
            var self = new WaveDock.Audio.Source("self", "self", Environment.ProcessId);
            SystemList.ItemsSource = new[] { self };
            SystemList.SelectedIndex = 0;
            Check(MainButton.IsEnabled && !MicToggle.IsOn && ReferenceEquals(SystemList.SelectedItem, self));
            folder = System.IO.Path.Combine(dir, "ui-audio");
            RecordClick(this, null!);
            for(int i = 0; recording != null && !recording.Started && i < 100; i++) await Task.Delay(100);
            await Task.Delay(420);
            Check(recording?.Started == true && !SystemList.IsEnabled);
            var active = recording;
            SelectTheme(LightTheme, null!);
            await Task.Delay(200);
            Check(recording == active && Root.ActualTheme == ElementTheme.Light && !SystemToggle.IsEnabled && !MicToggle.IsOn);
            SelectTheme(AutoTheme, null!);
            Check(AutoTheme.IsChecked && Root.RequestedTheme == ElementTheme.Default && ReadAppearance() == ElementTheme.Default);
            PauseClick(this, null!);
            await Task.Delay(200);
            Check(recording?.Paused == true);
            PauseClick(this, null!);
            await Task.Delay(300);
            Finish();
            for(int i = 0; recording != null && i < 100; i++) await Task.Delay(50);
            Check(Notice.IsOpen && saved != null && new FileInfo(saved).Length > 44100);
            File.Delete(saved!);
            File.AppendAllText(log, "PASS maximized and restored, light/dark/system, live theme, dialogs, mic only, system only, no source, app, both, narrow layout, isolated capture + pause + resume + save.\n");
            foreach(int rate in new[] { 44100, 48000 })
            foreach(int channels in new[] { 1, 2 })
            foreach(int bitrate in channels == 1 ? new[] {128} : new[] { 128, 192, 320 })
            {
                format = new(rate, 16, channels, bitrate);
                RecordClick(this, null!);
                for(int i = 0; recording != null && !recording.Started && i < 100; i++) await Task.Delay(50);
                await Task.Delay(460);
                Finish();
                for(int i = 0; recording != null && i < 200; i++) await Task.Delay(50);
                if (recording != null || saved == null || !saved.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"Export failed: {format.Caption} {Notice.Message}");
                var bytes = File.ReadAllBytes(saved);
                int idx = 0;
                if (bytes.AsSpan(0,3).SequenceEqual("ID3"u8))
                    idx = 10 + (bytes[6]<<21) + (bytes[7]<<14) + (bytes[8]<<7) + bytes[9];
                while(idx < bytes.Length - 4 && !(bytes[idx]==255 && (bytes[idx+1]&0xfe)==0xfa)) idx++;
                Check(idx <= bytes.Length - 4 && bytes[idx] == 255 && (bytes[idx+1] & 0xfe) == 0xfa);
                int kbps = new[] { 0,32,40,48,56,64,80,96,112,128,160,192,224,256,320,0 }[bytes[idx+2]>>4];
                int hz = new[] {44100,48000,32000,0}[(bytes[idx+2]>>2)&3];
                int ch = (bytes[idx+3]>>6)==3 ? 1 : 2;
                File.AppendAllText(log, $"{format.Caption} => {hz}/{ch}/{kbps} bytes {bytes.Length}\n");
                Check(ch == channels && hz == rate && bitrate == kbps);
                File.Delete(saved);
            }
            File.AppendAllText(log, "PASS all MP3 formats\n");
        }
        catch(Exception ex)
        {
            Environment.ExitCode = 1;
            File.AppendAllText(log, "FAILED " + ex);
        }
        Close();
    }
}
