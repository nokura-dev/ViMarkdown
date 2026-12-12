using System.Reflection;
using System.Runtime.ExceptionServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using ViMarkdown;

internal static class DiagramInteraction
{
    public static Control Canvas(DiagramEditorWindow editor)=>DiagramTestSession.Field<Control>(editor,"_canvas");
    public static object? Do(object target,string method,params object?[] args)
    {
        var command = target.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Single(candidate => candidate.Name == method && candidate.GetParameters().Length == args.Length);
        try{return command.Invoke(target,args);}
        catch(TargetInvocationException ex) when(ex.InnerException is not null){ExceptionDispatchInfo.Capture(ex.InnerException).Throw();throw;}
    }
    public static T Get<T>(object target,string name)=>(T)target.GetType().GetProperty(name)!.GetValue(target)!;
    public static void Tool(DiagramEditorWindow editor,string name)
    {
        editor.GetVisualDescendants().OfType<Button>().Single(b=>AutomationProperties.GetName(b)==name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));DiagramTestSession.Pump();
    }
    public static void MenuCommand(Control canvas, string category, string label)
    {
        var submenu = canvas.ContextMenu!.Items.OfType<MenuItem>().Single(item => Equals(item.Header, category));
        var command = submenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, label));
        command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        DiagramTestSession.Pump();
    }
    public static Point EditorPoint(DiagramEditorWindow editor, Point world)
    {
        var canvas = Canvas(editor);
        var zoom = Get<double>(canvas, "Zoom");
        var pan = Get<Vector>(canvas, "Pan");
        return canvas.TranslatePoint(new Point(world.X * zoom, world.Y * zoom) + pan, editor)!.Value;
    }

    public static void Drag(DiagramEditorWindow editor, Point from, Point to, RawInputModifiers modifiers = RawInputModifiers.None,
        RawInputModifiers? pressModifiers = null)
    {
        var start = EditorPoint(editor, from);
        var end = EditorPoint(editor, to);
        editor.MouseDown(start, MouseButton.Left, pressModifiers ?? modifiers);
        editor.MouseMove(end, modifiers | RawInputModifiers.LeftMouseButton);
        editor.MouseUp(end, MouseButton.Left, modifiers);
        DiagramTestSession.Pump();
    }
}
