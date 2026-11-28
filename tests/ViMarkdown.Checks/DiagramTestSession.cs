using System.Diagnostics;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Data.Sqlite;
using ViMarkdown;

internal sealed class DiagramTestSession : IDisposable
{
    public string DirectoryPath { get; } = Path.Combine(Path.GetTempPath(), "ViMarkdown-diagram-check-" + Guid.NewGuid().ToString("N"));
    public string DatabasePath => Path.Combine(DirectoryPath, "ViMarkdown.db");
    public EditorSession Session { get; }
    public MainWindow Main => Session.Window;
    public WorkspaceStore Store => Field<WorkspaceStore>(Main, "_store");
    public long PageId { get; }
    public DiagramEditorWindow Editor => Field<DiagramEditorWindow>(Main, "_diagramEditor");
    public static readonly BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;

    public DiagramTestSession(Action<WorkspaceStore, long>? seed = null)
    {
        Directory.CreateDirectory(DirectoryPath);
        using (var store = new WorkspaceStore(DatabasePath))
        {
            PageId = store.Create("本文", false, null, "本文\n\n");
            store.SetSetting("initialized", "1"); store.SetSetting("active", PageId.ToString());
            seed?.Invoke(store, PageId);
        }
        Session = new EditorSession(DatabasePath);
    }
    public static T Field<T>(object instance, string name) => (T)instance.GetType().GetField(name, Flags)!.GetValue(instance)!;
    public static object? Call(object instance, string name, params object?[] args)
    {
        try { return instance.GetType().GetMethod(name, Flags)!.Invoke(instance, args); }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        { ExceptionDispatchInfo.Capture(ex.InnerException).Throw(); throw; }
    }
    public static DiagramDocument Document(DiagramEditorWindow editor) => Field<DiagramDocument>(editor, "_document");
    public static void Click(Window window, string label)
    {
        window.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, label))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
    }
    public static void Pump() => Dispatcher.UIThread.RunJobs();
    public static void Complete(Task task)
    {
        var elapsed = Stopwatch.StartNew();
        while (!task.IsCompleted && elapsed.Elapsed < TimeSpan.FromSeconds(5)) { Pump(); Thread.Sleep(1); }
        if (!task.IsCompleted) throw new TimeoutException("ダイアグラム操作が完了しません。");
        task.GetAwaiter().GetResult(); Pump();
    }
    public static bool Until(Func<bool> condition)
    {
        var elapsed = Stopwatch.StartNew();
        while (!condition() && elapsed.Elapsed < TimeSpan.FromSeconds(5)) { Pump(); Thread.Sleep(1); }
        Pump();
        return condition();
    }
    public static void Wait(TimeSpan time)
    {
        using var timeout = new CancellationTokenSource(time);
        Dispatcher.UIThread.MainLoop(timeout.Token);
        Pump();
    }
    public void Open(string? id = null)
    {
        Call(Main, "OpenDiagramEditor", new object?[] { id });
        Pump();
    }
    public void SelectPage(long id) { Call(Main, "OpenPage", id); Call(Main, "ReloadLists", false); Pump(); }
    public static void AddRectangle(DiagramEditorWindow editor)
    {
        Click(editor, "四角形");
    }
    public static bool Save(DiagramEditorWindow editor) { var result = (bool)Call(editor, "Save")!; Pump(); return result; }
    public static void Name(DiagramEditorWindow editor, string name) { Field<TextBox>(editor, "_name").Text = name; Pump(); }
    public static void Text(DiagramEditorWindow editor, string text) { Field<TextBox>(editor, "_shapeText").Text = text; Pump(); }
    public static Task Import(DiagramEditorWindow editor) => (Task)Call(editor, "ImportAsync")!;
    public static Window Dialog(Window owner) { Pump(); return owner.OwnedWindows.Single(w => w.IsVisible); }
    public static DiagramDocument Example(string text = "申請") => new() { Shapes = [new() { X = 30, Y = 20, Text = text }] };
    public static bool Rejects(Action action)
    {
        try { action(); return false; }
        catch (Exception ex) when (ex is System.Xml.XmlException or FormatException or System.Text.Json.JsonException or ArgumentException or InvalidOperationException or SqliteException) { return true; }
    }
    // Failure cleanup only: tests themselves exercise the real save/discard/cancel paths.
    public static void Abandon(Window window)
    {
        foreach (var child in window.OwnedWindows.ToArray()) Abandon(child);
        if (window is DiagramEditorWindow) window.GetType().GetField("_closingApproved", Flags)!.SetValue(window, true);
        if (window.IsVisible) window.Close(); Pump();
    }
    public void Dispose()
    {
        Abandon(Main);
        SqliteConnection.ClearAllPools();
        Directory.Delete(DirectoryPath, recursive: true);
    }
}
