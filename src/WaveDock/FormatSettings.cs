using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Text.Json;
using WaveDock.Audio;

namespace WaveDock;

public sealed partial class MainWindow
{
    private AudioOptions format = new();
    private string FormatPath => Path.ChangeExtension(settings, "json");

    private void LoadFormat()
    {
        try
        {
            if (File.Exists(FormatPath) && JsonSerializer.Deserialize<AudioOptions>(File.ReadAllText(FormatPath)) is { Valid: true } savedFormat)
                format = savedFormat;
        }
        catch (Exception) { /* Invalid preferences leave the default PCM format intact. */ }
        FormatLabel.Text = format.Caption;
    }

    private static ComboBox Choice(string label, string[] items, int selected)
        => new() { Header = label, ItemsSource = items, SelectedIndex = selected,
            HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 160 };

    private async void FormatClick(object sender, RoutedEventArgs e) => await ShowFormat();

    private async Task ShowFormat()
    {
        if (recording != null) return;
        var codec = Choice("文件格式", ["WAV  ·  无损", "MP3  ·  压缩"], format.IsMp3 ? 1 : 0);
        var rate = Choice("采样率", ["44.1 kHz", "48 kHz"], format.Rate == 44100 ? 0 : 1);
        var bits = Choice("位深", ["16 bit", "24 bit"], format.Bits == 24 ? 1 : 0);
        var bitrate = Choice("码率", ["128 kbps", "192 kbps", "320 kbps"], format.Mp3Kbps switch { 128 => 0, 320 => 2, _ => 1 });
        var channels = Choice("声道", ["单声道", "立体声"], format.Channels - 1);
        var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13, Opacity = .78, MaxWidth = 354 };
        var grid = new Grid { RowSpacing = 15, ColumnSpacing = 14, MinWidth = 350 };
        for (int i = 0; i < 3; i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        void Place(FrameworkElement item, int row, int column)
        {
            Grid.SetRow(item, row);
            Grid.SetColumn(item, column);
            grid.Children.Add(item);
        }
        Place(codec, 0, 0); Place(rate, 0, 1); Place(bits, 1, 0);
        Place(bitrate, 1, 0); Place(channels, 1, 1); Place(hint, 2, 0);
        Grid.SetColumnSpan(hint, 2);

        AudioOptions Read() => new(rate.SelectedIndex == 0 ? 44100 : 48000,
            codec.SelectedIndex == 0 && bits.SelectedIndex == 1 ? 24 : 16,
            channels.SelectedIndex + 1,
            codec.SelectedIndex == 0 ? 0 : bitrate.SelectedIndex switch { 0 => 128, 2 => 320, _ => 192 });
        void Preview()
        {
            // Windows' MP3 encoder caps mono at 128 kbps.
            bitrate.IsEnabled = channels.SelectedIndex != 0;
            if (!bitrate.IsEnabled && bitrate.SelectedIndex != 0) bitrate.SelectedIndex = 0;
            var selected = Read();
            bits.Visibility = selected.IsMp3 ? Visibility.Collapsed : Visibility.Visible;
            bitrate.Visibility = selected.IsMp3 ? Visibility.Visible : Visibility.Collapsed;
            double bytes = selected.IsMp3 ? selected.Mp3Kbps * 125 : selected.Rate * selected.FrameBytes;
            hint.Text = $"每分钟约 {bytes * 60 / 1e6:0.##} MB。" +
                (selected.IsMp3 && selected.Channels == 1 ? "单声道 MP3 使用 128 kbps。" : "") +
                (selected.IsMp3 ? "录音先写入 WAV，停止后转为 MP3。转换失败时保留 WAV。" : "录音直接写入 WAV 文件。");
        }
        foreach (var item in new[] { codec, rate, bits, bitrate, channels }) item.SelectionChanged += (_, _) => Preview();
        Preview();
        var dialog = new ContentDialog { XamlRoot = Root.XamlRoot, Title = "录音设置", Content = grid,
            PrimaryButtonText = "应用", CloseButtonText = "取消", DefaultButton = ContentDialogButton.Primary,
            RequestedTheme = Root.RequestedTheme };
#if WINDOW_TEST
        var result = dialog.ShowAsync();
        await Task.Delay(500);
        if (dialog.ActualTheme != Root.ActualTheme) throw new Exception("Dialog theme mismatch");
        codec.SelectedIndex = 1;
        rate.SelectedIndex = 0;
        channels.SelectedIndex = 0;
        await Task.Delay(250);
        if (Read() != new AudioOptions(44100, 16, 1, 128) || bits.Visibility != Visibility.Collapsed || bitrate.IsEnabled)
            throw new Exception("Format selection failed");
        dialog.Hide();
        await result;
        return;
#else
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        format = Read();
        FormatLabel.Text = format.Caption;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(settings)!);
            File.WriteAllText(FormatPath, JsonSerializer.Serialize(format));
        }
        catch (Exception) { Message("设置已应用", "无法写入偏好文件，这些设置仅在本次运行中生效。", false); }
#endif
    }
}
