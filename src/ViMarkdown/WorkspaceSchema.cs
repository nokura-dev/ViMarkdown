namespace ViMarkdown;

public sealed partial class WorkspaceStore
{
    private void InitializeSchema()
    {
        if (HasColumn("items", "parent_id"))
        {
            using var migration = _connection.BeginTransaction();
            Execute("ALTER TABLE items RENAME COLUMN parent_id TO note_id; ALTER TABLE items RENAME COLUMN is_folder TO is_note; UPDATE items SET note_id=NULL WHERE is_note=1; INSERT INTO settings(key,value) SELECT 'note',value FROM settings WHERE key='folder' ON CONFLICT(key) DO NOTHING; DELETE FROM settings WHERE key='folder';");
            migration.Commit();
        }

        Execute("PRAGMA journal_mode=WAL; CREATE TABLE IF NOT EXISTS items(id INTEGER PRIMARY KEY, note_id INTEGER REFERENCES items(id) ON DELETE CASCADE, name TEXT NOT NULL, is_note INTEGER NOT NULL, body TEXT NOT NULL DEFAULT ''); CREATE TABLE IF NOT EXISTS images(id TEXT PRIMARY KEY, data BLOB NOT NULL); CREATE TABLE IF NOT EXISTS settings(key TEXT PRIMARY KEY, value TEXT);");
        Execute("CREATE TABLE IF NOT EXISTS edit_history_pending(page_id INTEGER PRIMARY KEY REFERENCES items(id) ON DELETE CASCADE, baseline TEXT NOT NULL)");
        Execute("CREATE TABLE IF NOT EXISTS diagrams(id TEXT PRIMARY KEY, name TEXT NOT NULL, json TEXT NOT NULL, is_draft INTEGER NOT NULL DEFAULT 1, updated_at INTEGER NOT NULL, deleted_at INTEGER)");
        Execute("CREATE TABLE IF NOT EXISTS diagram_drafts(diagram_id TEXT PRIMARY KEY, name TEXT NOT NULL, json TEXT NOT NULL, is_new INTEGER NOT NULL, page_id INTEGER, insertion_offset INTEGER, reference_pending INTEGER NOT NULL, updated_at INTEGER NOT NULL)");
        if (!HasColumn("items", "updated_at"))
            Execute("ALTER TABLE items ADD COLUMN updated_at INTEGER NOT NULL DEFAULT 0");
        if (!HasColumn("items", "deleted_at"))
            Execute("ALTER TABLE items ADD COLUMN deleted_at INTEGER");
        if (!HasColumn("diagrams", "deleted_at"))
            Execute("ALTER TABLE diagrams ADD COLUMN deleted_at INTEGER");
    }

    private bool HasColumn(string table, string name)
    {
        using var command = CreateCommand(
            "SELECT COUNT(*) FROM pragma_table_info($table) WHERE name=$name", ("$table", table), ("$name", name));
        return (long)command.ExecuteScalar()! > 0;
    }
}
