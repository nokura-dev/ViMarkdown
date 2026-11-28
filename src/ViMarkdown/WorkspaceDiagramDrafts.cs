namespace ViMarkdown;

public sealed partial class WorkspaceStore
{
    public List<StoredDiagramDraft> DiagramDrafts()
    {
        using var command = CreateCommand("SELECT diagram_id,name,json,is_new,page_id,insertion_offset,reference_pending,updated_at FROM diagram_drafts ORDER BY updated_at DESC,diagram_id");
        using var reader = command.ExecuteReader();
        var result = new List<StoredDiagramDraft>();
        while (reader.Read()) result.Add(ReadDiagramDraft(reader));
        return result;
    }

    public StoredDiagramDraft? GetDiagramDraft(string id)
    {
        using var command = CreateCommand("SELECT diagram_id,name,json,is_new,page_id,insertion_offset,reference_pending,updated_at FROM diagram_drafts WHERE diagram_id=$id", ("$id", id));
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadDiagramDraft(reader) : null;
    }

    private static StoredDiagramDraft ReadDiagramDraft(Microsoft.Data.Sqlite.SqliteDataReader reader) => new(
        reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetBoolean(3),
        reader.IsDBNull(4) || reader.IsDBNull(5) ? null : new(reader.GetInt64(4), reader.GetInt32(5)),
        reader.GetBoolean(6), new DateTimeOffset(reader.GetInt64(7), TimeSpan.Zero));

    public void SaveDiagramDraft(StoredDiagramDraft draft)
    {
        if (!Guid.TryParseExact(draft.Id, "N", out _) || draft.InsertionTarget is { Offset: < 0 } ||
            draft.ReferencePending && draft.InsertionTarget is null)
            throw new ArgumentException("図面の下書き情報が不正です。");
        _ = DiagramDocument.FromJson(draft.Json);
        Execute("INSERT INTO diagram_drafts(diagram_id,name,json,is_new,page_id,insertion_offset,reference_pending,updated_at) " +
            "VALUES($id,$name,$json,$new,$page,$offset,$pending,$updated) ON CONFLICT(diagram_id) DO UPDATE SET " +
            "name=excluded.name,json=excluded.json,is_new=excluded.is_new,page_id=excluded.page_id," +
            "insertion_offset=excluded.insertion_offset,reference_pending=excluded.reference_pending,updated_at=excluded.updated_at",
            ("$id", draft.Id), ("$name", draft.Name), ("$json", draft.Json), ("$new", draft.IsNew),
            ("$page", draft.InsertionTarget?.PageId), ("$offset", draft.InsertionTarget?.Offset),
            ("$pending", draft.ReferencePending), ("$updated", draft.UpdatedAt.UtcTicks));
    }

    public void DeleteDiagramDraft(string id) => Execute("DELETE FROM diagram_drafts WHERE diagram_id=$id", ("$id", id));
}
