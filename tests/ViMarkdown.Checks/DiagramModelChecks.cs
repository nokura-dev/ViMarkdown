using System.Text.Json.Nodes;
using ViMarkdown;

internal static class DiagramModelChecks
{
    public static void Run(Action<bool, string> check)
    {
        var original = DiagramTestSession.Example("日本語\n\"引用\" 😀");
        var json = original.ToJson();
        var restored = DiagramDocument.FromJson(json);
        check(restored.Shapes.Single().Text == original.Shapes[0].Text && restored.Shapes[0].Id == original.Shapes[0].Id,
            "図形ID・日本語・改行・引用符・絵文字をJSONで保持");
        restored.Shapes[0].Text = "独立した編集";
        check(original.Shapes[0].Text != restored.Shapes[0].Text, "読み込みは元のオブジェクトから独立");
        check(DiagramDocument.FromJson(new DiagramDocument().ToJson()).Shapes.Count == 0, "ステップ1の空図面を保持");
        foreach (var property in new[] { "format", "schemaVersion", "shapes", "connectors", "assets" })
        {
            var node = JsonNode.Parse(json)!.AsObject(); node.Remove(property);
            check(DiagramTestSession.Rejects(() => DiagramDocument.FromJson(node.ToJsonString())), "外枠の必須項目を拒否: " + property);
        }
        foreach (var property in new[] { "id", "kind", "x", "y", "width", "height", "text" })
        {
            var node = JsonNode.Parse(json)!; node["shapes"]![0]!.AsObject().Remove(property);
            check(DiagramTestSession.Rejects(() => DiagramDocument.FromJson(node.ToJsonString())), "図形の必須項目を拒否: " + property);
        }
        foreach (var invalid in new[] { "[]", "null", "{}", "{broken", json.Replace("\"schemaVersion\": 4", "\"schemaVersion\": 999"),
            json.Replace("\"rectangle\"", "\"unknown\""), json.Replace("\"format\":", "\"format\":\"duplicate\",\"format\":") })
            check(DiagramTestSession.Rejects(() => DiagramDocument.FromJson(invalid)), "不正・未対応のJSONを拒否");
        foreach (var width in new[] { double.NaN, double.PositiveInfinity, 0, -1, 8193 })
        {
            var doc = DiagramTestSession.Example(); doc.Shapes[0].Width = width;
            check(DiagramTestSession.Rejects(() => doc.ToJson()), "不正な寸法を保存前に拒否: " + width);
        }
        var duplicate = DiagramTestSession.Example(); duplicate.Shapes.Add(new() { Id = duplicate.Shapes[0].Id });
        check(DiagramTestSession.Rejects(() => duplicate.ToJson()), "重複図形IDを拒否");
        var future = JsonNode.Parse(json)!; future["futureMemo"] = "保持";
        check(JsonNode.Parse(DiagramDocument.FromJson(future.ToJsonString()).ToJson())!["futureMemo"]!.GetValue<string>() == "保持",
            "未使用の追加情報を往復で破棄しない");
    }
}
