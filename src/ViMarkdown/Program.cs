using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Themes.Fluent;
using Avalonia.Styling;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Platform;
using Avalonia.Threading;

namespace ViMarkdown;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args) => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? DesktopStartup.Run(args) :
        AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
}

public sealed class App : Application
{
    private readonly Action<MainWindow>? _startInstanceListener;

    static App() => Window.KeyDownEvent.AddClassHandler<Window>(HandleWindowShortcut, RoutingStrategies.Tunnel);

    public App() : this(null) { }

    internal App(Action<MainWindow>? startInstanceListener)
    {
        _startInstanceListener = startInstanceListener;
        Name = "ViMarkdown";
        var aboutItem = new NativeMenuItem("About ViMarkdown");
        aboutItem.Click += async (_, _) =>
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime
                { MainWindow: { IsVisible: true } mainWindow } && !mainWindow.OwnedWindows.Any(w => w.IsVisible))
                await HelpDialogs.ShowAbout(mainWindow);
        };
        NativeMenu.SetMenu(this, new NativeMenu { aboutItem });
    }

    private static void HandleWindowShortcut(Window window, KeyEventArgs e)
    {
        if (OperatingSystem.IsWindows() && e.Key == Key.F4 && e.KeyModifiers == KeyModifiers.Alt &&
            Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: MainWindow workspace })
        {
            e.Handled = true;
            Dispatcher.UIThread.Post(workspace.ExitApplication);
            return;
        }

        if (e.Key != Key.W) return;
        var mac = OperatingSystem.IsMacOS();
        var modifier = mac ? KeyModifiers.Meta : KeyModifiers.Control;
        var supportsControlOnMac = window is MainWindow { IsDetachedEditor: true } or DiagramEditorWindow or ScreenCaptureEditorWindow;
        if (e.KeyModifiers != modifier && !(mac && supportsControlOnMac && e.KeyModifiers == KeyModifiers.Control)) return;

        e.Handled = true;
        if (window is MainWindow editor) editor.CloseFromShortcut();
        else window.Close();
    }

    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        // Fluent reserves 16px at either end for line buttons even while their
        // icons are hidden. Let vertical thumbs use the entire pane height.
        foreach (var name in new[] { "PART_LineUpButton", "PART_LineDownButton" })
            Styles.Add(new Style(x => x.OfType<ScrollBar>().Class(":vertical")
                .Template().OfType<RepeatButton>().Name(name))
            {
                Setters = { new Setter(Visual.IsVisibleProperty, false) }
            });
        Styles.Add(new Style(x => x.OfType<ScrollViewer>())
        {
            Setters = { new Setter(ScrollActivity.EnabledProperty, true) }
        });
        // AvaloniaEdit supplies its own templates; FluentTheme alone does not
        // create TextEditor/TextArea's visual tree.
        Styles.Add(new StyleInclude(new Uri("avares://ViMarkdown/"))
        {
            Source = new Uri("avares://AvaloniaEdit/Themes/Fluent/AvaloniaEdit.xaml")
        });
        // Include separate dialog/tooltip roots as well as the main window.
        var controlTypography = new Style(x => x.Is<TemplatedControl>())
        {
            Setters = { new Setter(TemplatedControl.FontSizeProperty, Typography.Ui) }
        };
        var textTypography = new Style(x => x.OfType<TextBlock>())
        {
            Setters = { new Setter(TextBlock.FontSizeProperty, Typography.Ui) }
        };
        controlTypography.Setters.Add(new Setter(TemplatedControl.FontFamilyProperty, Typography.BodyFont));
        textTypography.Setters.Add(new Setter(TextBlock.FontFamilyProperty, Typography.BodyFont));
        Styles.Add(controlTypography);
        Styles.Add(textTypography);
        RequestedThemeVariant = ThemeVariant.Light;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
            {
                window.ConfigureTrayIcon(this);
                desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            }
            if (OperatingSystem.IsMacOS())
            {
                // The native Quit menu (Cmd+Q) requests shutdown. Let the workspace finish saving first.
                void RequestWorkspaceShutdown(object? sender, ShutdownRequestedEventArgs e)
                {
                    e.Cancel = true;
                    Dispatcher.UIThread.Post(window.ExitApplication);
                }
                desktop.ShutdownRequested += RequestWorkspaceShutdown;
                window.Closed += (_, _) => desktop.ShutdownRequested -= RequestWorkspaceShutdown;
                if (this.TryGetFeature<IActivatableLifetime>() is { } activatable)
                    activatable.Activated += (_, e) =>
                    {
                        if (e.Kind == ActivationKind.Reopen) Dispatcher.UIThread.Post(window.ShowFromTray);
                    };
            }
            if (OperatingSystem.IsWindows() && desktop.Args?.Contains("--tray", StringComparer.OrdinalIgnoreCase) == true)
            {
                // Set the window after the lifetime's initial ShowMainWindow call.
                desktop.Startup += (_, _) => Dispatcher.UIThread.Post(() => desktop.MainWindow = window);
            }
            else
            {
                var waitingForMacLogin = MacLoginLaunch.TryObserve(login => Dispatcher.UIThread.Post(() =>
                {
                    desktop.MainWindow = window;
                    if (!login) window.ShowFromTray();
                }));
                if (!waitingForMacLogin) desktop.MainWindow = window;
            }
            _startInstanceListener?.Invoke(window);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
