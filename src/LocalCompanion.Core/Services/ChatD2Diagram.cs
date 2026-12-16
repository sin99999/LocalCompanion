using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace LocalCompanion.Services;

/// <summary>
/// 会話に出た D2 風の図を、表示用の SVG にする。
/// 保存した本文は変えない。D2 本体は使わない。
/// </summary>
public static partial class ChatD2Diagram
{
    public static bool IsLanguage(string? language) =>
        string.Equals(language, "d2", StringComparison.OrdinalIgnoreCase);

    public static bool LooksLike(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var repaired = Repair(text);
        var arrows = ArrowRegex().Matches(repaired).Count;
        if (arrows == 0)
            return false;

        return StyleRegex().IsMatch(repaired)
               || repaired.Contains("subgraph", StringComparison.OrdinalIgnoreCase)
               || NodeDeclRegex().IsMatch(repaired)
               || arrows >= 2;
    }

    public static string Repair(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var t = text.Replace("\r\n", "\n").Replace('\r', '\n');
        if (t.StartsWith("graph ", StringComparison.OrdinalIgnoreCase))
            t = t[6..];
        t = StatementBreakRegex().Replace(t, ";\n");
        t = StyleBreakRegex().Replace(t, "\nstyle ");
        t = SubgraphBreakRegex().Replace(t, "\nsubgraph ");
        t = CommentBreakRegex().Replace(t, "\n#");
        t = AfterBracketBreakRegex().Replace(t, "$1\n");
        t = AfterBraceBreakRegex().Replace(t, "$1\n");
        t = AfterClassBreakRegex().Replace(t, "$1\n");
        t = EndBreakRegex().Replace(t, "\nend\n");
        t = HexNodeBreakRegex().Replace(t, "$1\n");
        t = NodeDeclBreakRegex().Replace(t, "\n$1");
        t = NodeBreakRegex().Replace(t, "\n$1");
        t = SubgraphNodeBreakRegex().Replace(t, "$1\n$2");
        t = DoubledTargetRegex().Replace(t, "$1$2\n");
        t = ArrowJoinRegex().Replace(t, "$1 ");
        return t.Trim();
    }

    public static string ToSvg(string? text)
    {
        var graph = Parse(text);
        if (graph.Nodes.Count == 0)
            return string.Empty;

        var ranks = Rank(graph);
        var rankCount = ranks.Count == 0 ? 1 : ranks.Values.Max() + 1;
        var byRank = Enumerable.Range(0, rankCount)
            .Select(r => graph.Nodes.Where(n => ranks[n.Id] == r).ToList())
            .ToList();

        const int nodeW = 228;
        const int nodeH = 68;
        const int gapX = 28;
        const int gapY = 52;
        const int pad = 16;
        var maxCols = Math.Max(1, byRank.Max(r => r.Count));
        var width = pad * 2 + maxCols * nodeW + Math.Max(0, maxCols - 1) * gapX;
        var height = pad * 2 + rankCount * nodeH + Math.Max(0, rankCount - 1) * gapY;

        var positions = new Dictionary<string, (int X, int Y)>(StringComparer.Ordinal);
        for (var r = 0; r < byRank.Count; r++)
        {
            var row = byRank[r];
            var rowWidth = row.Count * nodeW + Math.Max(0, row.Count - 1) * gapX;
            var startX = pad + Math.Max(0, (width - pad * 2 - rowWidth) / 2);
            var y = pad + r * (nodeH + gapY);
            for (var i = 0; i < row.Count; i++)
                positions[row[i].Id] = (startX + i * (nodeW + gapX), y);
        }

        var sb = new StringBuilder();
        sb.Append("<svg class=\"chat-d2\" xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 ")
            .Append(width).Append(' ').Append(height)
            .Append("\" width=\"100%\" role=\"img\">");

        foreach (var edge in graph.Edges)
        {
            if (!positions.TryGetValue(edge.From, out var a) || !positions.TryGetValue(edge.To, out var b))
                continue;

            var x1 = a.X + nodeW / 2;
            var y1 = a.Y + nodeH;
            var x2 = b.X + nodeW / 2;
            var y2 = b.Y;
            var mid = (y1 + y2) / 2;
            sb.Append("<path d=\"M").Append(x1).Append(' ').Append(y1)
                .Append(" C").Append(x1).Append(' ').Append(mid)
                .Append(' ').Append(x2).Append(' ').Append(mid)
                .Append(' ').Append(x2).Append(' ').Append(y2)
                .Append("\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.8\" stroke-linecap=\"round\"/>");
            sb.Append("<polygon points=\"")
                .Append(x2).Append(',').Append(y2).Append(' ')
                .Append(x2 - 5).Append(',').Append(y2 - 9).Append(' ')
                .Append(x2 + 5).Append(',').Append(y2 - 9)
                .Append("\" fill=\"currentColor\"/>");
        }

        foreach (var node in graph.Nodes)
        {
            if (!positions.TryGetValue(node.Id, out var p))
                continue;

            var fill = FillFor(node, graph);
            sb.Append("<rect x=\"").Append(p.X).Append("\" y=\"").Append(p.Y)
                .Append("\" width=\"").Append(nodeW).Append("\" height=\"").Append(nodeH)
                .Append("\" rx=\"10\" fill=\"").Append(fill)
                .Append("\" stroke=\"currentColor\" stroke-width=\"1.2\"/>");
            AppendLabel(sb, p.X + nodeW / 2, p.Y, node.Label);
        }

        sb.Append("</svg>");
        return sb.ToString();
    }

    internal static Graph Parse(string? text)
    {
        var graph = new Graph();
        var repaired = Repair(text);
        if (repaired.Length == 0)
            return graph;

        var lines = repaired.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.EndsWith("->", StringComparison.Ordinal) || line.EndsWith("-->", StringComparison.Ordinal))
            {
                if (i + 1 < lines.Length)
                    line = line + " " + lines[++i].Trim();
            }

            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith("direction", StringComparison.OrdinalIgnoreCase))
                continue;
            if (line.StartsWith("subgraph", StringComparison.OrdinalIgnoreCase) || line.Equals("end", StringComparison.OrdinalIgnoreCase))
                continue;

            var style = StyleLineRegex().Match(line);
            if (style.Success)
            {
                var fill = FillRegex().Match(line);
                if (fill.Success)
                    graph.Styles[style.Groups[1].Value] = fill.Groups[1].Value;
                continue;
            }

            var edge = EdgeRegex().Match(line);
            if (edge.Success)
            {
                var from = ReadNodeToken(edge.Groups[1].Value, graph);
                var to = ReadNodeToken(edge.Groups[2].Value, graph);
                if (from.Length > 0 && to.Length > 0)
                    graph.Edges.Add(new Edge(from, to));
                continue;
            }

            if (StandaloneNodeRegex().IsMatch(line))
                ReadNodeToken(line, graph);
        }

        MergeUnlabeledSuffixIds(graph);
        return graph;
    }

    private static void MergeUnlabeledSuffixIds(Graph graph)
    {
        var unlabeled = graph.Nodes
            .Where(node => string.Equals(node.Label, node.Id, StringComparison.Ordinal))
            .ToList();
        foreach (var shortNode in unlabeled)
        {
            var matches = graph.Nodes
                .Where(node =>
                    !string.Equals(node.Id, shortNode.Id, StringComparison.Ordinal)
                    && node.Id.EndsWith(shortNode.Id, StringComparison.Ordinal)
                    && !string.Equals(node.Label, node.Id, StringComparison.Ordinal))
                .ToList();
            if (matches.Count != 1)
                continue;

            var keep = matches[0].Id;
            for (var i = 0; i < graph.Edges.Count; i++)
            {
                var edge = graph.Edges[i];
                var from = string.Equals(edge.From, shortNode.Id, StringComparison.Ordinal) ? keep : edge.From;
                var to = string.Equals(edge.To, shortNode.Id, StringComparison.Ordinal) ? keep : edge.To;
                graph.Edges[i] = new Edge(from, to);
            }

            graph.Nodes.Remove(shortNode);
            graph.Index.Remove(shortNode.Id);
        }
    }

    private static string ReadNodeToken(string token, Graph graph)
    {
        var match = NodeTokenRegex().Match(token.Trim());
        if (!match.Success)
            return string.Empty;

        var id = match.Groups[1].Value;
        var label = match.Groups[2].Success ? match.Groups[2].Value
            : match.Groups[3].Success ? match.Groups[3].Value
            : id;
        var style = match.Groups[4].Success ? match.Groups[4].Value : string.Empty;
        if (!graph.Index.TryGetValue(id, out var node))
        {
            node = new Node(id, label, style);
            graph.Index[id] = node;
            graph.Nodes.Add(node);
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(label) && label != id)
                node.Label = label;
            if (!string.IsNullOrWhiteSpace(style))
                node.Style = style;
        }

        return id;
    }

    private static Dictionary<string, int> Rank(Graph graph)
    {
        var ranks = graph.Nodes.ToDictionary(n => n.Id, _ => 0, StringComparer.Ordinal);
        var changed = true;
        var guard = 0;
        while (changed && guard++ < graph.Nodes.Count + 2)
        {
            changed = false;
            foreach (var edge in graph.Edges)
            {
                if (!ranks.ContainsKey(edge.From) || !ranks.ContainsKey(edge.To))
                    continue;
                var next = ranks[edge.From] + 1;
                if (next > ranks[edge.To])
                {
                    ranks[edge.To] = next;
                    changed = true;
                }
            }
        }

        return ranks;
    }

    private static string FillFor(Node node, Graph graph)
    {
        if (!string.IsNullOrWhiteSpace(node.Style)
            && graph.Styles.TryGetValue(node.Style, out var declared)
            && declared.Length > 0)
            return declared;

        if (!string.IsNullOrWhiteSpace(node.Style))
        {
            if (node.Style.Contains("root", StringComparison.OrdinalIgnoreCase))
                return "#ffb4a8";
            if (node.Style.Contains("solu", StringComparison.OrdinalIgnoreCase))
                return "#b7e4b0";
            if (node.Style.Contains("cause", StringComparison.OrdinalIgnoreCase))
                return "#ffe08a";
            if (node.Style.Contains("sympt", StringComparison.OrdinalIgnoreCase))
                return "#ffc9c9";
        }

        return "#e8eef5";
    }

    private static void AppendLabel(StringBuilder sb, int cx, int y, string label)
    {
        var lines = WrapLabel(label);
        var startY = lines.Count switch
        {
            1 => y + 40,
            2 => y + 32,
            _ => y + 24,
        };
        sb.Append("<text text-anchor=\"middle\" font-size=\"12\" fill=\"#1a1a1a\">");
        for (var i = 0; i < lines.Count; i++)
        {
            sb.Append("<tspan x=\"").Append(cx).Append("\" y=\"").Append(startY + i * 15).Append("\">")
                .Append(Esc(lines[i])).Append("</tspan>");
        }

        sb.Append("</text>");
    }

    private static List<string> WrapLabel(string label)
    {
        var t = label.Trim();
        const int width = 18;
        if (t.Length <= width)
            return [t];
        if (t.Length <= width * 2)
            return [t[..width], t[width..]];
        if (t.Length <= width * 3)
            return [t[..width], t[width..(width * 2)], t[(width * 2)..]];
        return [t[..width], t[width..(width * 2)], t[(width * 2)..(width * 3 - 1)] + "…"];
    }

    private static string Esc(string text) => WebUtility.HtmlEncode(text);

    internal sealed class Graph
    {
        public List<Node> Nodes { get; } = [];
        public Dictionary<string, Node> Index { get; } = new(StringComparer.Ordinal);
        public List<Edge> Edges { get; } = [];
        public Dictionary<string, string> Styles { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    internal sealed class Node(string id, string label, string style)
    {
        public string Id { get; } = id;
        public string Label { get; set; } = label;
        public string Style { get; set; } = style;
    }

    internal readonly record struct Edge(string From, string To);

    [GeneratedRegex(@"-+>")]
    private static partial Regex ArrowRegex();

    [GeneratedRegex(@"\bstyle\s+\w+", RegexOptions.IgnoreCase)]
    private static partial Regex StyleRegex();

    [GeneratedRegex(@"\b[A-Za-z][\w]*\s*[\[{]")]
    private static partial Regex NodeDeclRegex();

    [GeneratedRegex(@";(?=\s*[A-Za-z])")]
    private static partial Regex StatementBreakRegex();

    [GeneratedRegex(@"(?<!\n)style\s+", RegexOptions.IgnoreCase)]
    private static partial Regex StyleBreakRegex();

    [GeneratedRegex(@"(?<!\n)subgraph\s+", RegexOptions.IgnoreCase)]
    private static partial Regex SubgraphBreakRegex();

    [GeneratedRegex(@"(?<=\])end\b", RegexOptions.IgnoreCase)]
    private static partial Regex EndBreakRegex();

    [GeneratedRegex(@"(:::[a-z][\w]*)(?=[A-Z]|#|end\b)")]
    private static partial Regex AfterClassBreakRegex();

    [GeneratedRegex(@"(\[[^\]]*\])(?=[A-Za-z#])")]
    private static partial Regex AfterBracketBreakRegex();

    [GeneratedRegex(@"(\{[^}]*\})(?=[A-Za-z#])")]
    private static partial Regex AfterBraceBreakRegex();

    [GeneratedRegex(@"(#[0-9A-Fa-f]{3,8})(?=[A-Za-z][\w]*\[)")]
    private static partial Regex HexNodeBreakRegex();

    [GeneratedRegex(@"(?<![\w])([A-Za-z][\w]*\[)")]
    private static partial Regex NodeDeclBreakRegex();

    [GeneratedRegex(@"(?<![\n\w])([A-Za-z][\w]*(?:\[[^\]]*])?(?::::[\w]+)?)(?=\s*-+>)")]
    private static partial Regex NodeBreakRegex();

    [GeneratedRegex(@"(subgraph[^\n]*?[）\)])\s*([A-Za-z][\w]*\[)", RegexOptions.IgnoreCase)]
    private static partial Regex SubgraphNodeBreakRegex();

    [GeneratedRegex(@"(-+>\s*)([A-Z]\d?)(?=[A-Z](?:\d)?\s*-+>)")]
    private static partial Regex DoubledTargetRegex();

    [GeneratedRegex(@"(-+>)\s*\n\s*")]
    private static partial Regex ArrowJoinRegex();

    [GeneratedRegex(@"(?<!\n)#(?=\s|-)")]
    private static partial Regex CommentBreakRegex();

    [GeneratedRegex(@"^style\s+(\w+)\b", RegexOptions.IgnoreCase)]
    private static partial Regex StyleLineRegex();

    [GeneratedRegex(@"fill:\s*(#[0-9A-Fa-f]{3,8})")]
    private static partial Regex FillRegex();

    [GeneratedRegex(@"^(.+?)\s*-+>\s*(.+)$")]
    private static partial Regex EdgeRegex();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]*(?:\[[^\]]*]|\{[^}]*\})?(?::::[\w]+)?\s*$")]
    private static partial Regex StandaloneNodeRegex();

    [GeneratedRegex(@"^([A-Za-z][A-Za-z0-9_]*)(?:\[""?([^\]""]*)""?\]|\{""?([^}""]*)""?\})?(?::::([\w]+))?")]
    private static partial Regex NodeTokenRegex();
}
