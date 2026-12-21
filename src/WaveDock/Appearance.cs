using Microsoft.UI;
using Microsoft.UI.Xaml;

namespace WaveDock;

public sealed partial class MainWindow
{
#if WINDOW_TEST
    private string AppearancePath => Path.Combine(AppContext.BaseDirectory, "window-test-theme.txt");
#else
    private string AppearancePath => Path.Combine(Path.GetDirectoryName(settings)!, "theme.txt");
#endif

    private ElementTheme ReadAppearance()
    {
        try
        {
            if (File.Exists(AppearancePath))
                return File.ReadAllText(AppearancePath).Trim() switch
                {
                    "Dark" => ElementTheme.Dark,
                    "Light" => ElementTheme.Light,
                    _ => ElementTheme.Default
                };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return ElementTheme.Default;
    }

    private void SelectTheme(object sender, RoutedEventArgs e)
    {
        var mode = ReferenceEquals(sender, DarkTheme) ? ElementTheme.Dark :
                   ReferenceEquals(sender, LightTheme) ? ElementTheme.Light : ElementTheme.Default;
        ApplyAppearance(mode);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(AppearancePath)!);
            File.WriteAllText(AppearancePath, mode.ToString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Message("外观已切换", "无法保存主题偏好，关闭应用后将恢复原设置。", false);
        }
    }

    private void ApplyAppearance(ElementTheme mode)
    {
        // Keep Default intact so the window follows Windows while it is running.
        Root.RequestedTheme = mode;
        var selected = mode switch
        {
            ElementTheme.Dark => DarkTheme,
            ElementTheme.Light => LightTheme,
            _ => AutoTheme
        };
        selected.IsChecked = true;
        ThemeText.Text = selected.Text;
        ThemeIcon.Glyph = mode switch
        {
            ElementTheme.Dark => "\uE708",
            ElementTheme.Light => "\uE706",
            _ => "\uE7F4"
        };
        UpdateCaption();
    }

    private void UpdateCaption()
    {
        bool dark = Root.ActualTheme == ElementTheme.Dark;
        var title = AppWindow.TitleBar;
        title.ButtonForegroundColor = dark ? Colors.White : ColorHelper.FromArgb(255, 20, 41, 56);
        title.ButtonInactiveForegroundColor = dark ? Colors.Silver : Colors.DimGray;
        title.ButtonHoverForegroundColor = title.ButtonPressedForegroundColor = title.ButtonForegroundColor;
        title.ButtonHoverBackgroundColor = dark ? ColorHelper.FromArgb(255, 50, 60, 70) : ColorHelper.FromArgb(255, 223, 229, 234);
        title.ButtonPressedBackgroundColor = dark ? ColorHelper.FromArgb(255, 65, 74, 84) : ColorHelper.FromArgb(255, 206, 215, 222);
    }
}
