using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using System.Diagnostics;
using System.Runtime.InteropServices;
using WaveDock.Audio;
using Windows.Graphics;
using Windows.Storage.Pickers;
using Path = System.IO.Path;
using Source = WaveDock.Audio.Source;

namespace WaveDock;

public sealed partial class MainWindow : Window
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private readonly float[] bands = new float[512];
    private readonly string settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WaveDock", "folder.txt");
    private string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "WaveDock");
    private string? saved;
    private bool initialized, busy, appMode, closing, stopping, pauseRequested;
    private Recording? recording;
    private string? deviceId, appId;
    private readonly IntPtr handle;

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    public MainWindow()
    {
        InitializeComponent();
        handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(DragArea);
        Root.ActualThemeChanged += (_, _) => UpdateCaption();
        ApplyAppearance(ReadAppearance());
        AppWindow.TitleBar.ButtonBackgroundColor = Colors.Transparent;
        AppWindow.TitleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        double scale = GetDpiForWindow(handle) / 96.0;
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        int width = Math.Min((int)(920 * scale), area.Width);
        int height = Math.Min((int)(724 * scale), area.Height);
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = Math.Min((int)(758 * scale), width);
            presenter.PreferredMinimumHeight = Math.Min((int)(480 * scale), height);
        }
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - width) / 2,
            area.Y + (area.Height - height) / 2, width, height));
        AppWindow.Closing += (_, e) =>
        {
            if (recording == null) return;
            e.Cancel = true;
            closing = true;
            Finish();
        };
        try
        {
            if (File.Exists(settings))
            {
                string path = File.ReadAllText(settings);
                if (Path.IsPathFullyQualified(path)) folder = path;
            }
        }
        catch (Exception) { /* Use the default folder when preferences are unavailable. */ }
        LoadFormat();
        UpdatePath();
        timer.Tick += (_, _) => Tick();
        AppMenu.IsEnabled = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348);
        Root.Loaded += async (_, _) =>
        {
            if (initialized) return;
            initialized = true;
            UpdateCaption();
            await Refresh(true);
#if WINDOW_TEST
            await WindowSmoke();
#endif
        };
    }

    private async Task Refresh(bool first = false)
    {
        busy = true;
        UpdateControls();
        try
        {
            var micId = (MicList.SelectedItem as Source)?.Id;
            var sources = await Task.Run(() => (Devices.Endpoints(true),
                appMode ? Devices.Apps() : Devices.Endpoints(false)));
            Bind(MicList, sources.Item1, micId, true);
            Bind(SystemList, sources.Item2, appMode ? appId : deviceId, !appMode);
            if (first)
            {
                MicToggle.IsOn = MicList.SelectedIndex >= 0;
                SystemToggle.IsOn = SystemList.SelectedIndex >= 0;
            }
            SystemList.PlaceholderText = appMode ? "请选择正在运行的应用" : "未检测到播放设备";
        }
        catch (Exception ex) { Message("刷新失败", ex.Message, true); }
        finally { busy = false; UpdateControls(); }
    }

    private static void Bind(ComboBox box, List<Source> sources, string? id, bool fallback)
    {
        box.ItemsSource = sources;
        int index = sources.FindIndex(x => x.Id == id);
        box.SelectedIndex = index < 0 && fallback && sources.Count > 0 ? 0 : index;
    }

    private void UpdateControls()
    {
        if (!initialized) return;
        bool idle = recording == null;
        bool mic = MicToggle.IsOn, desktop = SystemToggle.IsOn;
        MicToggle.IsEnabled = SystemToggle.IsEnabled = Mode.IsEnabled =
            FormatButton.IsEnabled = RefreshButton.IsEnabled = ChangeButton.IsEnabled = idle && !busy;
        MicList.IsEnabled = mic && idle && !busy;
        SystemList.IsEnabled = desktop && idle && !busy;
        MicSlider.IsEnabled = mic;
        SystemSlider.IsEnabled = desktop;
        bool valid = (mic || desktop) && (!mic || MicList.SelectedIndex >= 0) &&
                     (!desktop || SystemList.SelectedIndex >= 0);
        Summary.Text = busy ? "正在查找设备…" :
            !mic && !desktop ? "请至少开启一个来源" :
            !valid ? "请选择已开启的声源" :
            mic && desktop ? (appMode ? "麦克风与应用混录" : "麦克风与电脑混录") :
            mic ? "仅录制麦克风" : appMode ? "仅录制指定应用" : "仅录制电脑声音";
        MainButton.IsEnabled = !busy && !stopping && (!idle || valid);
        MainText.Text = idle ? "开始录音" : stopping ? "正在保存…" : "停止并保存";
        RecordIcon.CornerRadius = new CornerRadius(idle ? 8 : 3);
        PauseButton.Visibility = idle ? Visibility.Collapsed : Visibility.Visible;
        PauseButton.IsEnabled = !idle && !stopping && recording!.Started;
        PauseText.Text = pauseRequested ? "继续" : "暂停";
        PauseIcon.Glyph = pauseRequested ? "\uE768" : "\uE769";
        if (idle) SetStatus(busy ? "正在加载" : valid ? "准备就绪" : "等待选择", 0);
        else SetStatus(stopping ? "正在保存" : pauseRequested ? "已暂停" :
            recording!.Started ? "正在录音" : "正在连接设备", pauseRequested ? 2 : 1);
    }

    private void SetStatus(string text, int state)
    {
        Status.Text = text;
        StatusDot.Fill = new SolidColorBrush(state switch
        {
            1 => ColorHelper.FromArgb(255, 255, 104, 105),
            2 => ColorHelper.FromArgb(255, 255, 202, 107),
            _ => ColorHelper.FromArgb(255, 102, 227, 192)
        });
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await Refresh();
    private async void DeviceModeClick(object sender, RoutedEventArgs e) => await SwitchMode(false);
    private async void AppModeClick(object sender, RoutedEventArgs e) => await SwitchMode(true);
    private async Task SwitchMode(bool app)
    {
        if (appMode) appId = (SystemList.SelectedItem as Source)?.Id;
        else deviceId = (SystemList.SelectedItem as Source)?.Id;
        appMode = app;
        Mode.Content = app ? "应用" : "设备";
        SystemToggle.IsOn = true;
        SystemList.ItemsSource = null;
        await Refresh();
    }

    private void SourceChanged(object sender, RoutedEventArgs e) => UpdateControls();
    private void SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!initialized || busy) return;
        if (ReferenceEquals(sender, SystemList))
        {
            if (appMode) appId = (SystemList.SelectedItem as Source)?.Id;
            else deviceId = (SystemList.SelectedItem as Source)?.Id;
        }
        UpdateControls();
    }

    private void GainChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (!initialized) return;
        MicValue.Text = $"{MicSlider.Value:0}%";
        SystemValue.Text = $"{SystemSlider.Value:0}%";
        if (recording == null) return;
        recording.MicGain = (float)MicSlider.Value / 100;
        recording.SystemGain = (float)SystemSlider.Value / 100;
    }

    private async void RecordClick(object sender, RoutedEventArgs e)
    {
        if (recording != null) { Finish(); return; }
        var session = new Recording(MicToggle.IsOn ? MicList.SelectedItem as Source : null,
            SystemToggle.IsOn ? SystemList.SelectedItem as Source : null, folder, format,
            [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Recordings", "WaveDock"),
             Path.Combine(AppContext.BaseDirectory, "Recordings"),
             Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WaveDock", "Recordings")])
        {
            MicGain = (float)MicSlider.Value / 100,
            SystemGain = (float)SystemSlider.Value / 100
        };
        recording = session;
        Notice.IsOpen = false;
        Clock.Text = "00:00:00";
        UpdateControls();
        timer.Start();
        await session.Run();
        timer.Stop();
        saved = session.SavedPath;
        string? error = session.Error;
        if (session.Redirected)
        {
            folder = session.ActiveFolder;
            UpdatePath();
        }
        if (saved != null && session.Format.IsMp3 && error == null)
        {
            SetStatus("正在转换 MP3", 0);
            try { saved = await Mp3Export.ConvertAsync(session); }
            catch (Exception ex) { error = $"MP3 转换失败，原始 WAV 已保留。{ex.Message}"; }
        }
        recording = null;
        stopping = pauseRequested = false;
        Clock.Text = Elapsed(session.Duration);
        Array.Clear(bands);
        Draw();
        MicMeter.Value = SystemMeter.Value = 0;
        UpdateControls();
        if (error != null)
            Message(saved == null ? "录音失败" : "请检查已保存的文件", error, true, saved != null);
        else if (saved != null)
        {
            SetStatus("已保存", 0);
            Message(session.Parts > 1 ? $"已保存 {session.Parts} 段录音" : "录音已保存",
                session.Redirected ? $"原目录不可写，已保存至 {saved}" : Path.GetFileName(saved), false, true);
        }
        if (closing && error == null && !session.Redirected) Close();
        closing = false;
    }

    private void PauseClick(object sender, RoutedEventArgs e)
    {
        pauseRequested = !pauseRequested;
        recording?.SetPaused(pauseRequested);
        UpdateControls();
    }

    private void Finish()
    {
        stopping = true;
        recording?.Stop();
        UpdateControls();
    }

    private static string Elapsed(TimeSpan time) => $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}";

    private void Tick()
    {
        var session = recording;
        if (session == null) return;
        if (session.Started && !PauseButton.IsEnabled && !stopping) UpdateControls();
        Clock.Text = Elapsed(session.Duration);
        float mic = session.ReadMic(), desktop = session.ReadSystem();
        MicMeter.Value = Math.Max(MicMeter.Value * .78, Math.Sqrt(mic));
        SystemMeter.Value = Math.Max(SystemMeter.Value * .78, Math.Sqrt(desktop));
        if (session.Redirected && folder != session.ActiveFolder)
        {
            folder = session.ActiveFolder;
            UpdatePath();
            Message("已切换保存位置", $"原目录不可写，正在录入 {folder}", false);
        }
        Draw();
    }

    private void ViewportChanged(object sender, SizeChangedEventArgs e)
    {
        // Work in WinUI effective pixels. The scroll content always fills the
        // viewport, so centering happens in exactly one coordinate space.
        double w = e.NewSize.Width, h = e.NewSize.Height;
        if (w <= 0 || h <= 0) return;
        LayoutSlot.MinHeight = h;
        double space = Math.Clamp(Math.Min((w - 900) / 670, (h - 660) / 340), 0, 1.5);
        double gutter = Math.Clamp((w - 900) * .075 + 24, 18, 100);
        Dashboard.Width = Math.Floor(Math.Max(1, Math.Min(w - 2 * gutter, Math.Min(1850, Math.Max(1180, 1.65 * h)))));
        Dashboard.Margin = new Thickness(0, 10, 0, 16);

        RecorderPanel.Padding = new Thickness(26 + 12 * space, 17 + 16 * space, 26 + 12 * space, 22 + 18 * space);
        SpectrumRow.Height = 106 + 105 * space;
        Clock.FontSize = 62 + 32 * space;
        Frequency.FontSize = 12 + 2 * space;
        MainButton.Width = 164 + 32 * space;
        MainButton.Height = PauseButton.Height = 46 + 10 * space;
        MainButton.CornerRadius = PauseButton.CornerRadius = new CornerRadius(MainButton.Height / 2);
        MainText.FontSize = 16 + 2 * space;

        SourceHeading.Margin = new Thickness(2, 16 + 10 * space, 2, 10 + 6 * space);
        SourceCards.ColumnSpacing = 16 + 8 * space;
        double pad = 20 + 10 * space, vertical = 18 + 9 * space;
        MicCard.Padding = OutputCard.Padding = new Thickness(pad, vertical, pad, vertical);
        MicRows.RowSpacing = OutputRows.RowSpacing = 7 * space;
        MicList.Height = SystemList.Height = 38 + 5 * space;
        StorageCard.Margin = new Thickness(0, 16 + 8 * space, 0, 0);
        StorageCard.Padding = new Thickness(pad, vertical - 4, pad, vertical - 4);
    }

    private void WaveSize(object sender, SizeChangedEventArgs e)
    {
        var canvas = (Canvas)sender;
        int count = Math.Min(bands.Length / 2, (int)(e.NewSize.Width / 6));
        var color = new SolidColorBrush(ColorHelper.FromArgb(255, 111, 230, 208));
        while (canvas.Children.Count > count) canvas.Children.RemoveAt(canvas.Children.Count - 1);
        for (int i = canvas.Children.Count; i < count; i++)
        {
            var bar = new Rectangle { RadiusX = 2, RadiusY = 2, Width = 3, Fill = color,
                Opacity = .88 };
            Canvas.SetLeft(bar, i * 6);
            canvas.Children.Add(bar);
        }
        Draw();
    }

    private void Draw()
    {
        if (LeftWave == null || RightWave == null || Frequency == null) return;
        int count = LeftWave.Children.Count + RightWave.Children.Count;
        double hz = 0;
        if (recording is { Started: true, Paused: false } session && !pauseRequested)
            hz = session.Analyzer.Read(bands.AsSpan(0, count));
        else Array.Clear(bands);
        Frequency.Text = recording == null ? "实时频谱" : pauseRequested ? "已暂停" :
            hz == 0 ? "静音" : hz >= 1000 ? $"主频  {hz/1000:0.00} kHz" : $"主频  {hz:0} Hz";
        int k = 0;
        foreach (Canvas surface in new[] { LeftWave, RightWave })
        {
            for (int i = 0; i < surface.Children.Count; i++)
            {
                var bar = (Rectangle)surface.Children[i];
                double h = 3 + Math.Max(0, surface.ActualHeight - 10) * bands[k++];
                bar.Height = h;
                Canvas.SetTop(bar, (surface.ActualHeight - h) / 2);
            }
        }
    }

    private void UpdatePath()
    {
        DirectoryText.Text = folder;
        ToolTipService.SetToolTip(DirectoryText, folder);
    }

    private async void ChangeClick(object sender, RoutedEventArgs e)
    {
        string candidate;
        try
        {
            var picker = new FolderPicker();
            picker.FileTypeFilter.Add("*");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, handle);
            var selected = await picker.PickSingleFolderAsync();
            if (selected == null || string.IsNullOrEmpty(selected.Path)) return;
            candidate = selected.Path;
        }
        catch (Exception)
        {
            var entry = new TextBox { Text = folder, Header = "文件夹选择器不可用，请输入完整路径", MinWidth = 340 };
            var prompt = new ContentDialog { Title = "更改保存位置", XamlRoot = Root.XamlRoot, RequestedTheme = Root.RequestedTheme,
                PrimaryButtonText = "使用此文件夹", CloseButtonText = "取消", Content = entry };
            if (await prompt.ShowAsync() != ContentDialogResult.Primary) return;
            candidate = entry.Text.Trim().Trim('"');
        }
        try
        {
            if (!Path.IsPathFullyQualified(candidate)) throw new IOException("请使用完整的文件夹路径。");
            Directory.CreateDirectory(candidate);
            using (new FileStream(Path.Combine(candidate, $".wavedock-{Guid.NewGuid():N}"),
                       FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
            folder = candidate;
            UpdatePath();
            Notice.IsOpen = false;
        }
        catch (Exception ex) { Message("无法写入所选文件夹", ex.Message, true); return; }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(settings)!);
            File.WriteAllText(settings, folder);
        }
        catch (Exception) { Message("保存位置已更改", "无法保存偏好，这次选择仅在本次运行中有效。", false); }
    }

    private void FolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch (Exception ex) { Message("无法打开目录", ex.Message, true); }
    }

    private void ShowFileClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (saved == null || !File.Exists(saved)) throw new FileNotFoundException("录音文件已被移动或删除。");
            Process.Start("explorer.exe", $"/select,\"{saved}\"");
        }
        catch (Exception ex) { Message("无法打开录音", ex.Message, true); }
    }

    private void Message(string title, string text, bool error, bool showFile = false)
    {
        Notice.Severity = error ? InfoBarSeverity.Error : InfoBarSeverity.Success;
        Notice.Title = title;
        Notice.Message = text;
        ShowFileButton.Visibility = showFile ? Visibility.Visible : Visibility.Collapsed;
        Notice.IsOpen = true;
        DispatcherQueue.TryEnqueue(() => Notice.StartBringIntoView());
    }
}
