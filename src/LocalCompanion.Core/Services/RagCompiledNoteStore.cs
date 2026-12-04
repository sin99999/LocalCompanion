using Microsoft.Data.Sqlite;

namespace LocalCompanion.Services;

/// <summary>知識ノートの保存。追記だけ行い、完成した行は更新しない。</summary>
internal static class RagCompiledNoteStore
{
    public static void Ensure(SqliteConnection conn)
    {
        var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS rag_compiled_notes (
              id INTEGER PRIMARY KEY,
              source TEXT NOT NULL,
              title TEXT NOT NULL,
              claim TEXT NOT NULL,
              conflicts_with INTEGER,
              created_at TEXT NOT NULL
            );
            """;
        cmd.ExecuteNonQuery();
    }

    public static List<RagCompiledNote> Load(SqliteConnection conn, int limit = 200)
    {
        Ensure(conn);
        var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, source, title, claim, conflicts_with
            FROM rag_compiled_notes
            ORDER BY id
            LIMIT $n
            """;
        cmd.Parameters.AddWithValue("$n", limit);
        var list = new List<RagCompiledNote>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            long? conflict = reader.IsDBNull(4) ? null : reader.GetInt64(4);
            list.Add(new RagCompiledNote(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                conflict));
        }

        return list;
    }

    public static void Insert(SqliteConnection conn, RagCompiledNote note, SqliteTransaction? tx = null)
    {
        Ensure(conn);
        var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT OR IGNORE INTO rag_compiled_notes (id, source, title, claim, conflicts_with, created_at)
            VALUES ($id, $source, $title, $claim, $conflict, $at)
            """;
        cmd.Parameters.AddWithValue("$id", note.Id);
        cmd.Parameters.AddWithValue("$source", note.Source);
        cmd.Parameters.AddWithValue("$title", note.Title);
        cmd.Parameters.AddWithValue("$claim", note.Claim);
        cmd.Parameters.AddWithValue("$conflict", (object?)note.ConflictsWith ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$at", DateTime.UtcNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    public static bool SourceStillUsed(SqliteConnection conn, string source)
    {
        var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT 1
            FROM rag_chunks c
            LEFT JOIN rag_source_prefs p ON p.source = c.source
            WHERE c.source = $s AND COALESCE(p.enabled, 1) != 0
            LIMIT 1
            """;
        cmd.Parameters.AddWithValue("$s", source);
        var found = cmd.ExecuteScalar();
        return found is not null;
    }
}
