using Microsoft.Data.Sqlite;

namespace ViMarkdown;

public sealed partial class WorkspaceStore
{
    public List<StoredDiagram> Diagrams() => ReadDiagrams(trashed: false);

    internal List<StoredDiagram> TrashedDiagrams() => ReadDiagrams(trashed: true);

    private List<StoredDiagram> ReadDiagrams(bool trashed)
    {
        using var command = CreateCommand(
            "SELECT id,name,json,is_draft,updated_at,deleted_at FROM diagrams WHERE deleted_at IS " +
            (trashed ? "NOT NULL ORDER BY deleted_at DESC,id" : "NULL ORDER BY updated_at DESC,id"));
        using var reader = command.ExecuteReader();
        var result = new List<StoredDiagram>();
        while (reader.Read()) result.Add(ReadDiagram(reader));
        return result;
    }

    private static StoredDiagram ReadDiagram(SqliteDataReader reader) => new(
        reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetBoolean(3),
        new DateTimeOffset(reader.GetInt64(4), TimeSpan.Zero))
    {
        DeletedAt = reader.IsDBNull(5) ? null : new DateTimeOffset(reader.GetInt64(5), TimeSpan.Zero)
    };

    internal void RestoreDiagram(string id) => Execute(
        "UPDATE diagrams SET deleted_at=NULL WHERE id=$id AND deleted_at IS NOT NULL", ("$id", id));

    internal List<StoredDiagram> UnusedDiagrams(IEnumerable<string> protectedIds)
    {
        var used = ReferencedDiagramIds(protectedIds);
        return Diagrams().Where(diagram => !diagram.IsDraft && !used.Contains(diagram.Id)).ToList();
    }

    internal int TrashUnusedDiagrams(IEnumerable<string> ids, IEnumerable<string> protectedIds)
    {
        using var transaction = _connection.BeginTransaction();
        var used = ReferencedDiagramIds(protectedIds, transaction);
        var moved = 0;
        var deletedAt = DateTimeOffset.UtcNow.Ticks;
        foreach (var id in ids.Distinct(StringComparer.Ordinal))
        {
            if (used.Contains(id)) continue;
            using var command = CreateCommand(
                "UPDATE diagrams SET deleted_at=$deletedAt WHERE id=$id AND is_draft=0 AND deleted_at IS NULL",
                ("$id", id), ("$deletedAt", deletedAt));
            command.Transaction = transaction;
            moved += command.ExecuteNonQuery();
        }
        transaction.Commit();
        return moved;
    }

    private HashSet<string> ReferencedDiagramIds(IEnumerable<string> protectedIds, SqliteTransaction? transaction = null)
    {
        var used = new HashSet<string>(protectedIds, StringComparer.Ordinal);
        // Include trashed pages since they may still be restored.
        using (var command = CreateCommand("SELECT body FROM items WHERE is_note=0 AND instr(body,'diagram://')>0"))
        {
            command.Transaction = transaction;
            using var reader = command.ExecuteReader();
            while (reader.Read())
                used.UnionWith(DiagramReferenceIds(Projection.Build(reader.GetString(0))));
        }

        using (var command = CreateCommand("SELECT diagram_id FROM diagram_drafts"))
        {
            command.Transaction = transaction;
            using var reader = command.ExecuteReader();
            while (reader.Read()) used.Add(reader.GetString(0));
        }

        return used;
    }

    internal static IEnumerable<string> DiagramReferenceIds(IEnumerable<DisplayUnit> units)
    {
        foreach (var unit in units)
        {
            if (DiagramRenderer.IdFromUrl(unit.ImageUrl) is { } id) yield return id;
            if (unit.Table is not { } rows) continue;
            foreach (var row in rows)
                foreach (var cell in row)
                    foreach (var nestedId in DiagramReferenceIds(cell)) yield return nestedId;
        }
    }

    public StoredDiagram? GetDiagram(string id)
    {
        using var command = CreateCommand(
            "SELECT id,name,json,is_draft,updated_at,deleted_at FROM diagrams WHERE id=$id AND deleted_at IS NULL", ("$id", id));
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadDiagram(reader) : null;
    }

    public void SaveDiagram(string id, string name, DiagramDocument document, bool create = false)
    {
        ValidateName(name);
        var json = document.ToJson();
        if (!Guid.TryParseExact(id, "N", out _)) throw new ArgumentException("図面IDが不正です。", nameof(id));
        using var command = CreateCommand(create
            ? "INSERT INTO diagrams(id,name,json,is_draft,updated_at) VALUES($id,$name,$json,0,$updated)"
            : "UPDATE diagrams SET name=$name,json=$json,is_draft=0,updated_at=$updated WHERE id=$id AND deleted_at IS NULL",
            ("$id", id), ("$name", name.Trim()), ("$json", json), ("$updated", DateTimeOffset.UtcNow.Ticks));
        if (command.ExecuteNonQuery() != 1) throw new InvalidOperationException("保存先の図面が見つかりません。");
    }
}
