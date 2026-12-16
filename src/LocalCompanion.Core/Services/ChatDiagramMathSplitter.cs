using System.Text.RegularExpressions;
using LocalCompanion.Models;

namespace LocalCompanion.Services;

/// <summary>フェンスの無い D2 と LaTeX を、本文から分ける。</summary>
public static partial class ChatDiagramMathSplitter
{
    public readonly record struct Piece(ChatDisplayBlockKind Kind, string Text);

    public static IReadOnlyList<Piece> Split(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return Array.Empty<Piece>();

        var source = text.Replace("\r\n", "\n").Replace('\r', '\n');
        var pieces = new List<Piece>();
        var index = 0;
        foreach (Match match in LatexDocumentRegex().Matches(source))
        {
            if (match.Index > index)
                pieces.AddRange(SplitDiagramAndProse(source[index..match.Index]));

            pieces.Add(new Piece(ChatDisplayBlockKind.Math, match.Value));
            index = match.Index + match.Length;
        }

        if (index < source.Length)
            pieces.AddRange(SplitDiagramAndProse(source[index..]));

        return pieces.Count > 0 ? pieces : [new Piece(ChatDisplayBlockKind.Paragraph, source)];
    }

    private static IReadOnlyList<Piece> SplitDiagramAndProse(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return Array.Empty<Piece>();

        if (!ChatD2Diagram.LooksLike(text))
            return [new Piece(ChatDisplayBlockKind.Paragraph, text)];

        var repaired = ChatD2Diagram.Repair(text);
        var lines = repaired.Split('\n');
        var pieces = new List<Piece>();
        var prose = new List<string>();
        var diagram = new List<string>();

        void FlushProse()
        {
            var joined = string.Join('\n', prose).Trim();
            if (joined.Length > 0)
                pieces.Add(new Piece(ChatDisplayBlockKind.Paragraph, joined));
            prose.Clear();
        }

        void FlushDiagram()
        {
            var joined = string.Join('\n', diagram).Trim();
            if (joined.Length == 0)
            {
                diagram.Clear();
                return;
            }

            if (ChatD2Diagram.Parse(joined).Nodes.Count > 0)
            {
                FlushProse();
                pieces.Add(new Piece(ChatDisplayBlockKind.Diagram, joined));
            }
            else
            {
                prose.AddRange(diagram);
            }

            diagram.Clear();
        }

        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0)
            {
                if (diagram.Count > 0)
                    FlushDiagram();
                else
                    prose.Add(raw);
                continue;
            }

            if (IsDiagramLine(line))
            {
                diagram.Add(line);
                continue;
            }

            if (diagram.Count > 0)
                FlushDiagram();
            prose.Add(raw);
        }

        if (diagram.Count > 0)
            FlushDiagram();
        FlushProse();
        return pieces.Count > 0 ? pieces : [new Piece(ChatDisplayBlockKind.Paragraph, text)];
    }

    private static bool IsDiagramLine(string line)
    {
        if (line.StartsWith('#') || line.StartsWith("style ", StringComparison.OrdinalIgnoreCase))
            return true;
        if (line.StartsWith("subgraph", StringComparison.OrdinalIgnoreCase)
            || line.Equals("end", StringComparison.OrdinalIgnoreCase)
            || line.StartsWith("direction", StringComparison.OrdinalIgnoreCase))
            return true;
        if (line.Contains("->", StringComparison.Ordinal))
            return true;
        return NodeLineRegex().IsMatch(line);
    }

    [GeneratedRegex(@"\\documentclass\s*\{[\s\S]*?\\end\s*\{\s*document\s*\}", RegexOptions.IgnoreCase)]
    private static partial Regex LatexDocumentRegex();

    [GeneratedRegex(@"^[A-Za-z][\w]*\s*\[")]
    private static partial Regex NodeLineRegex();
}
