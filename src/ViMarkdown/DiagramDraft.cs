namespace ViMarkdown;

public sealed record DiagramInsertionTarget(long PageId, int Offset);

public sealed record DiagramInsertionBinding(Action<string> Insert, Func<DiagramInsertionTarget> CaptureTarget);

public sealed record StoredDiagramDraft(string Id, string Name, string Json, bool IsNew,
    DiagramInsertionTarget? InsertionTarget, bool ReferencePending, DateTimeOffset UpdatedAt)
{
    public override string ToString() => (string.IsNullOrWhiteSpace(Name) ? "名称未設定" : Name) +
        (IsNew ? "（新規）" : "（編集）") + " — " + UpdatedAt.LocalDateTime.ToString("MM/dd HH:mm");
}
