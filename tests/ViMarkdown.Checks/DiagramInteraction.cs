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
        try{return target.GetType().GetMethod(method,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic)!.Invoke(target,args);}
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
    public static void Drag(DiagramEditorWindow editor,Point from,Point to,RawInputModifiers modifiers=RawInputModifiers.None,
        RawInputModifiers? pressModifiers=null)
    {
        var canvas=Canvas(editor);var a=canvas.TranslatePoint(from,editor)!.Value;var b=canvas.TranslatePoint(to,editor)!.Value;
        editor.MouseDown(a,MouseButton.Left,pressModifiers ?? modifiers);editor.MouseMove(b,modifiers|RawInputModifiers.LeftMouseButton);editor.MouseUp(b,MouseButton.Left,modifiers);DiagramTestSession.Pump();
    }
}
