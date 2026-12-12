using System.Text;
using ViMarkdown;

internal static class DiagramFileRoundTripChecks
{
    public static void Run(Action<bool,string> check)
    {
        using var fixture=new DiagramTestSession();fixture.Open();var editor=fixture.Editor;var canvas=DiagramInteraction.Canvas(editor);var id=editor.DiagramId;
        DiagramTestSession.AddRectangle(editor);DiagramTestSession.Name(editor,"固定名");
        check(DiagramTestSession.Save(editor),"外部ファイルを開く前に既存図面を確定");var body=fixture.Session.Editor.Text;
        var path=Path.Combine(fixture.DirectoryPath,"external.json");var source=DiagramConnectorChecks.Example();
        DiagramFileOutput.Write(path,new UTF8Encoding(false).GetBytes(source.ToJson()));
        var task=DiagramFileOutput.ReadJsonAsync(path);DiagramTestSession.Complete(task);var imported=task.Result;imported.ReassignIds();
        DiagramInteraction.Do(canvas,"ReplaceContents",imported);
        check(editor.DiagramId==id && DiagramTestSession.Field<Avalonia.Controls.TextBox>(editor,"_name").Text=="固定名","外部内容の置換でも編集ID・名前を固定");
        check(fixture.Session.Editor.Text==body && DiagramTestSession.Field<bool>(editor,"_dirty"),"内容置換は未保存で本文を変更しない");
        var snapshot=DiagramTestSession.Document(editor).ToJson();
        var jsonOut=Path.Combine(fixture.DirectoryPath,"out.json");
        DiagramFileOutput.Write(jsonOut,Encoding.UTF8.GetBytes(snapshot));
        check(DiagramTestSession.Document(editor).ToJson()==snapshot && fixture.Session.Editor.Text==body,"書き出しでは図面・本文を変更しない");
        check(DiagramTestSession.Save(editor) && fixture.Session.Editor.Text==body,"取り込み後の保存でも本文参照を重複させない");
        check(fixture.Store.GetDiagram(id)!.Name=="固定名" && DiagramDocument.FromJson(fixture.Store.GetDiagram(id)!.Json).Connectors.Count==1,"既存の保存先へ線付き内容を確定");
    }
}
