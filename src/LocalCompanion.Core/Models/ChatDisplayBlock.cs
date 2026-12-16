namespace LocalCompanion.Models;

public enum ChatDisplayBlockKind
{
    Paragraph,
    List,
    Table,
    Code,
    Heading,
    Rule,
    Diagram,
    Math,
}

public sealed class ChatDisplayBlock
{
    public ChatDisplayBlockKind Kind { get; init; }

    public IReadOnlyList<string> ParagraphLines { get; init; } = Array.Empty<string>();

    public IReadOnlyList<string> ListItems { get; init; } = Array.Empty<string>();

    public bool ListOrdered { get; init; }

    /// <summary>番号リストの先頭番号。広げた「3. …」を 1. に描き直さない。</summary>
    public int ListStartNumber { get; init; } = 1;

    public IReadOnlyList<string> TableHeader { get; init; } = Array.Empty<string>();

    public IReadOnlyList<IReadOnlyList<string>> TableRows { get; init; } =
        Array.Empty<IReadOnlyList<string>>();

    /// <summary>フェンス付きコードブロック（表示専用・原文は変更しない）。</summary>
    public string CodeText { get; init; } = string.Empty;

    /// <summary>Markdown 見出しの段。1 が一番大きい。</summary>
    public int HeadingLevel { get; init; }

    /// <summary># を外した見出し本文（表示専用）。</summary>
    public string HeadingText { get; init; } = string.Empty;
}
