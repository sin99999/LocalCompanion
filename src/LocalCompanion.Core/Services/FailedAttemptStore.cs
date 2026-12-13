using System.Text.Json;

namespace LocalCompanion.Services;

/// <summary>通らなかった確認を、データフォルダの JSON に残す。中身の判断は <see cref="FailedAttemptNotes"/>。</summary>
internal sealed class FailedAttemptStore
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    private readonly string _path;
    private readonly object _lock = new();

    public FailedAttemptStore(string dataDirectory)
    {
        _path = Path.Combine(dataDirectory, "failed-attempts.json");
    }

    public IReadOnlyList<FailedAttempt> List(string? scope)
    {
        lock (_lock)
        {
            var file = Read();
            return file.Scopes.TryGetValue(ScopeKey(scope), out var rows)
                ? ToNotes(rows)
                : Array.Empty<FailedAttempt>();
        }
    }

    public void Remember(string? scope, FailedAttempt note)
    {
        lock (_lock)
        {
            var file = Read();
            var key = ScopeKey(scope);
            IReadOnlyList<FailedAttempt> current = file.Scopes.TryGetValue(key, out var rows)
                ? ToNotes(rows)
                : Array.Empty<FailedAttempt>();
            file.Scopes[key] = ToRows(FailedAttemptNotes.Add(current, note));
            Write(file);
        }
    }

    public void ForgetMatching(string? scope, string? request, string? failedCheck)
    {
        lock (_lock)
        {
            var file = Read();
            var key = ScopeKey(scope);
            if (!file.Scopes.TryGetValue(key, out var rows))
                return;

            var next = FailedAttemptNotes.WithoutMatch(ToNotes(rows), request, failedCheck);
            if (next.Count == rows.Count)
                return;

            if (next.Count == 0)
                file.Scopes.Remove(key);
            else
                file.Scopes[key] = ToRows(next);
            Write(file);
        }
    }

    private FailedAttemptFile Read()
    {
        if (!File.Exists(_path))
            return new FailedAttemptFile();

        try
        {
            var json = File.ReadAllText(_path);
            return JsonSerializer.Deserialize<FailedAttemptFile>(json, JsonOpts) ?? new FailedAttemptFile();
        }
        catch
        {
            return new FailedAttemptFile();
        }
    }

    private void Write(FailedAttemptFile file)
    {
        try
        {
            AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(file, JsonOpts));
        }
        catch
        {
            // 記録の失敗で会話を止めない。
        }
    }

    private static string ScopeKey(string? scope)
    {
        var key = scope?.Trim();
        return string.IsNullOrEmpty(key) ? "_" : key;
    }

    private static List<FailedAttempt> ToNotes(List<FailedAttemptRow> rows)
    {
        var list = new List<FailedAttempt>(rows.Count);
        foreach (var row in rows)
        {
            var note = FailedAttemptNotes.TryCreate(row.Request, row.Given, row.FailedCheck);
            if (note is not null)
                list.Add(note.Value);
        }

        return list;
    }

    private static List<FailedAttemptRow> ToRows(IReadOnlyList<FailedAttempt> notes)
    {
        var rows = new List<FailedAttemptRow>(notes.Count);
        foreach (var note in notes)
        {
            rows.Add(new FailedAttemptRow
            {
                Request = note.Request,
                Given = note.Given,
                FailedCheck = note.FailedCheck,
            });
        }

        return rows;
    }

    private sealed class FailedAttemptFile
    {
        public Dictionary<string, List<FailedAttemptRow>> Scopes { get; set; } = new(StringComparer.Ordinal);
    }

    private sealed class FailedAttemptRow
    {
        public string Request { get; set; } = "";
        public string Given { get; set; } = "";
        public string FailedCheck { get; set; } = "";
    }
}
