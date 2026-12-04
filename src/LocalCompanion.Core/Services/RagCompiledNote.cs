namespace LocalCompanion.Services;

/// <summary>
/// 取り込み済み資料の横に残す主張。識別子はプログラムが振る。完成した本文は書き換えない。
/// </summary>
internal sealed record RagCompiledNote(
    long Id,
    string Source,
    string Title,
    string Claim,
    long? ConflictsWith);

/// <summary>モデルが返した1件。ファイル名は持たない。</summary>
internal sealed record RagCompiledProposal(
    string Title,
    string Claim,
    string? ConflictsWithTitle);
