using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace ViMarkdown;

internal static class DiagramDialogs
{
    internal static Task<int> ShowChoiceAsync(Window owner, string title, Control body,
        (string Label, int Value)[] choices, double width = 440)
    {
        var dialog = new Window
        {
            Title = title, Width = width, SizeToContent = SizeToContent.Height, CanResize = false,
            Background = WorkspaceColors.Editor, Foreground = WorkspaceColors.Text,
            ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            FontFamily = Typography.JapaneseUiFont
        };
        ApplyControlAppearance(dialog);
        var panel = new StackPanel { Margin = new Thickness(16), Spacing = 12 };
        panel.Children.Add(new TextBlock { Text = title, FontWeight = FontWeight.SemiBold });
        panel.Children.Add(body);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        foreach (var (label, value) in choices)
        {
            var button = new Button { Content = label, Padding = new Thickness(10, 5) };
            button.Click += (_, _) => dialog.Close(value);
            buttons.Children.Add(button);
        }
        panel.Children.Add(buttons);
        dialog.Content = panel;
        return dialog.ShowDialog<int>(owner);
    }

    internal static void ApplyControlAppearance(Window window)
    {
        window.Resources["ButtonBackground"] = Brushes.White;
        window.Resources["ToggleButtonBackground"] = Brushes.White;
        window.Resources["ButtonBorderBrush"] = WorkspaceColors.Divider;
        window.Resources["ToggleButtonBorderBrush"] = WorkspaceColors.Divider;
        window.Resources["ButtonBorderThemeThickness"] = new Thickness(1);
        var disabledBackground = new SolidColorBrush(Color.Parse("#FAFAFA"));
        foreach (var key in new[] { "ButtonBackgroundDisabled", "ToggleButtonBackgroundDisabled",
            "ComboBoxBackgroundDisabled", "TextControlBackgroundDisabled", "ComboBoxDropDownBackgroundDisabled" })
            window.Resources[key] = disabledBackground;
    }
}
