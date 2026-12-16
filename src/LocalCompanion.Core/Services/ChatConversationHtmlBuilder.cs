using System.Net;
using System.Text;
using LocalCompanion.Models;

namespace LocalCompanion.Services;

/// <summary>
/// 会話ログを WebView2 向け HTML にする（DOM 選択で発言またぎコピー可能）。
/// Cursor / VS Code チャットと同様、選択エンジンはブラウザ側。
/// </summary>
public static class ChatConversationHtmlBuilder
{
    public readonly record struct Line(
        string Header,
        string? ReasoningText,
        string BodyText,
        bool ApplySentenceBreaks,
        string? ReasoningLabel = null,
        bool LiveStream = false,
        bool ShowReasoningPanel = false);

    private const string CopyIconSvg =
        "<svg class=\"chat-copy-icon\" viewBox=\"0 0 16 16\" aria-hidden=\"true\">"
        + "<rect x=\"5.1\" y=\"5.1\" width=\"8.4\" height=\"8.4\" rx=\"1.4\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.35\"/>"
        + "<rect x=\"2.5\" y=\"2.5\" width=\"8.4\" height=\"8.4\" rx=\"1.4\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.35\"/>"
        + "</svg>";

    public static string BuildShell(
        string fontFamily,
        double fontSize,
        string? copyLabel = null,
        string? copiedLabel = null)
    {
        var family = string.IsNullOrWhiteSpace(fontFamily) ? "Segoe UI" : fontFamily.Trim();
        var size = fontSize > 0 ? fontSize : 14;
        var familyCss = WebUtility.HtmlEncode(family);
        var copy = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(copyLabel) ? "コピー" : copyLabel.Trim());
        var copied = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(copiedLabel) ? "コピーした" : copiedLabel.Trim());
        return $$"""
<!DOCTYPE html>
<html lang="ja" data-copy-label="{{copy}}" data-copied-label="{{copied}}">
<head>
<meta charset="utf-8" />
<meta name="viewport" content="width=device-width, initial-scale=1" />
<style>
:root {
  --chat-fg: #f3f3f3;
  --chat-fg-secondary: rgba(243, 243, 243, 0.78);
  --chat-link: #60cdff;
  --chat-font: "{{familyCss}}", "Yu Gothic UI", sans-serif;
  --chat-size: {{size.ToString(System.Globalization.CultureInfo.InvariantCulture)}}px;
  --chat-bg: transparent;
  --chat-reasoning-border: rgba(96, 205, 255, 0.55);
  --chat-reasoning-bg: rgba(255, 255, 255, 0.06);
  --chat-reasoning-live-border: rgba(96, 205, 255, 0.95);
  --chat-reasoning-live-bg: rgba(96, 205, 255, 0.08);
  --chat-msg-bg: rgba(255, 255, 255, 0.02);
  --chat-line: rgba(255, 255, 255, 0.18);
  --chat-th-bg: rgba(255, 255, 255, 0.08);
  --chat-code-bg: rgba(0, 0, 0, 0.28);
  --chat-code-line: rgba(255, 255, 255, 0.12);
  --chat-copy-bg: rgba(0, 0, 0, 0.45);
  --chat-copy-line: rgba(255, 255, 255, 0.22);
  --chat-copy-hover: rgba(96, 205, 255, 0.22);
}
html.lc-paper {
  --chat-fg: #1a1a1a;
  --chat-fg-secondary: rgba(26, 26, 26, 0.78);
  --chat-link: #0b5cab;
  --chat-bg: #ffffff;
  --chat-reasoning-border: rgba(11, 92, 171, 0.55);
  --chat-reasoning-bg: rgba(0, 0, 0, 0.04);
  --chat-reasoning-live-border: rgba(11, 92, 171, 0.95);
  --chat-reasoning-live-bg: rgba(11, 92, 171, 0.08);
  --chat-msg-bg: transparent;
  --chat-line: rgba(0, 0, 0, 0.18);
  --chat-th-bg: rgba(0, 0, 0, 0.06);
  --chat-code-bg: rgba(0, 0, 0, 0.05);
  --chat-code-line: rgba(0, 0, 0, 0.12);
  --chat-copy-bg: rgba(0, 0, 0, 0.06);
  --chat-copy-line: rgba(0, 0, 0, 0.22);
  --chat-copy-hover: rgba(11, 92, 171, 0.16);
}
@media print {
  html, html.lc-paper {
    --chat-fg: #1a1a1a;
    --chat-fg-secondary: rgba(26, 26, 26, 0.78);
    --chat-link: #0b5cab;
    --chat-bg: #ffffff;
    --chat-reasoning-border: rgba(11, 92, 171, 0.55);
    --chat-reasoning-bg: rgba(0, 0, 0, 0.04);
    --chat-reasoning-live-border: rgba(11, 92, 171, 0.95);
    --chat-reasoning-live-bg: rgba(11, 92, 171, 0.08);
    --chat-msg-bg: transparent;
    --chat-line: rgba(0, 0, 0, 0.18);
    --chat-th-bg: rgba(0, 0, 0, 0.06);
    --chat-code-bg: rgba(0, 0, 0, 0.05);
    --chat-code-line: rgba(0, 0, 0, 0.12);
    --chat-copy-bg: rgba(0, 0, 0, 0.06);
    --chat-copy-line: rgba(0, 0, 0, 0.22);
    --chat-copy-hover: rgba(11, 92, 171, 0.16);
  }
}
html, body {
  margin: 0;
  padding: 8px 4px 16px 0;
  background: var(--chat-bg);
  color: var(--chat-fg);
  print-color-adjust: exact;
  -webkit-print-color-adjust: exact;
  font-family: var(--chat-font);
  font-size: var(--chat-size);
  line-height: 1.55;
  -webkit-user-select: text;
  user-select: text;
  word-wrap: break-word;
  overflow-wrap: break-word;
  line-break: strict;
}
#log { min-height: 100%; }
.msg { margin: 0 0 14px 0; }
.msg .header {
  font-weight: 600;
  margin: 0 0 4px 0;
  user-select: text;
}
.msg .reasoning {
  color: var(--chat-fg-secondary);
  font-size: 0.92em;
  margin: 0 0 10px 0;
  padding: 8px 10px;
  border-left: 3px solid var(--chat-reasoning-border);
  background: var(--chat-reasoning-bg);
  border-radius: 0 6px 6px 0;
}
.msg .reasoning.live {
  border-left-color: var(--chat-reasoning-live-border);
  background: var(--chat-reasoning-live-bg);
}
.msg .reasoning-label {
  font-weight: 600;
  font-size: 0.85em;
  letter-spacing: 0.02em;
  margin: 0 0 6px 0;
  color: var(--chat-link);
  user-select: text;
}
.msg .reasoning-body {
  white-space: pre-wrap;
  margin: 0;
}
.msg .stream-caret {
  display: inline-block;
  width: 0.55em;
  margin-left: 1px;
  animation: lcCaret 1s step-end infinite;
  color: var(--chat-link);
}
@keyframes lcCaret {
  50% { opacity: 0; }
}
.msg a {
  color: var(--chat-link);
  cursor: pointer;
}
p { margin: 0.45em 0; }
.msg {
  background: var(--chat-msg-bg);
}
ul.chat-list, ol.chat-list {
  list-style: none;
  margin: 0.45em 0;
  padding-left: 0;
}
.chat-list li {
  margin: 0.2em 0;
  -webkit-user-select: text;
  user-select: text;
}
.list-mark {
  -webkit-user-select: text;
  user-select: text;
}
table.chat-table {
  width: 100%;
  max-width: 100%;
  border-collapse: collapse;
  table-layout: fixed;
  margin: 0.6em 0;
}
table.chat-table th,
table.chat-table td {
  border: 1px solid var(--chat-line);
  padding: 6px 8px;
  vertical-align: top;
  word-wrap: break-word;
  overflow-wrap: anywhere;
}
table.chat-table th {
  background: var(--chat-th-bg);
  font-weight: 600;
  font-size: 0.93em;
}
.chat-code-wrap {
  position: relative;
  margin: 0.6em 0;
}
pre.chat-code {
  margin: 0.6em 0;
  padding: 10px 12px;
  background: var(--chat-code-bg);
  border: 1px solid var(--chat-code-line);
  border-radius: 6px;
  font-family: "Cascadia Mono", Consolas, "Courier New", monospace;
  font-size: 0.93em;
  line-height: 1.45;
  white-space: pre-wrap;
  overflow-wrap: anywhere;
}
.chat-code-wrap > pre.chat-code {
  margin: 0;
  padding-right: 2.8em;
}
button.chat-copy {
  position: absolute;
  top: 6px;
  right: 6px;
  z-index: 1;
  width: 28px;
  height: 28px;
  padding: 0;
  display: flex;
  align-items: center;
  justify-content: center;
  border: 1px solid var(--chat-copy-line);
  background: var(--chat-copy-bg);
  color: var(--chat-fg);
  border-radius: 4px;
  cursor: pointer;
  -webkit-user-select: none;
  user-select: none;
}
button.chat-copy:hover {
  background: var(--chat-copy-hover);
}
button.chat-copy.copied {
  border-color: var(--chat-link);
}
.chat-copy-icon {
  width: 14px;
  height: 14px;
  display: block;
  pointer-events: none;
}
code {
  font-family: "Cascadia Mono", Consolas, "Courier New", monospace;
  font-size: 0.93em;
  background: var(--chat-code-bg);
  border: 1px solid var(--chat-code-line);
  border-radius: 4px;
  padding: 0.1em 0.35em;
}
strong { font-weight: 700; }
em { font-style: italic; }
p.chat-heading {
  font-weight: 700;
  margin: 0.85em 0 0.25em;
  padding-left: 0.45em;
  border-left: 3px solid var(--chat-link);
  line-height: 1.35;
}
p.chat-heading.lv1 { font-size: 1.22em; }
p.chat-heading.lv2 { font-size: 1.1em; }
p.chat-heading.lv3 { font-size: 1.02em; }
hr.chat-rule {
  border: 0;
  border-top: 1px solid var(--chat-line);
  margin: 0.8em 0;
  height: 0;
}
.chat-diagram {
  margin: 0.6em 0;
  padding: 8px;
  overflow: auto;
  max-height: min(70vh, 720px);
  background: var(--chat-code-bg);
  border: 1px solid var(--chat-code-line);
  border-radius: 6px;
}
.chat-diagram svg.chat-d2 {
  display: block;
  max-width: 100%;
  height: auto;
  color: var(--chat-fg);
}
.chat-math-block,
.chat-math,
.chat-math-inline {
  font-family: "Cambria Math", "Times New Roman", serif;
}
.chat-math {
  margin: 0.5em 0;
  text-align: center;
  font-size: 1.15em;
}
.chat-math-inline { font-size: 1.05em; }
.chat-math var,
.chat-math-inline var { font-style: italic; }
.chat-frac {
  display: inline-flex;
  flex-direction: column;
  align-items: center;
  vertical-align: middle;
  margin: 0 0.15em;
}
.chat-frac > span:first-child {
  border-bottom: 1px solid currentColor;
  padding: 0 0.2em;
}
.chat-math-item { margin: 0.15em 0; }
</style>
<script>
function lcApplyHostChrome() {
  var protocol = String(location.protocol || "");
  var href = String(location.href || "");
  var paper = protocol === "file:" || href.indexOf("file:") === 0;
  document.documentElement.classList.toggle("lc-paper", paper);
}
lcApplyHostChrome();
</script>
</head>
<body>
<div id="log"></div>
<script>
function lcScrollEnd() {
  window.scrollTo(0, document.body.scrollHeight);
}
function lcIsNearEnd() {
  var gap = document.documentElement.scrollHeight - (window.scrollY + window.innerHeight);
  return gap < 48;
}
function lcNotifyScroll() {
  try {
    if (window.chrome && window.chrome.webview) {
      window.chrome.webview.postMessage({ type: 'scroll', atEnd: lcIsNearEnd() });
    }
  } catch (e) { /* ignore */ }
}
function lcCopyLabels() {
  var el = document.documentElement;
  return {
    copy: el.getAttribute('data-copy-label') || 'コピー',
    copied: el.getAttribute('data-copied-label') || 'コピーした'
  };
}
function lcSetCopyLabels(copy, copied) {
  var el = document.documentElement;
  if (copy) el.setAttribute('data-copy-label', copy);
  if (copied) el.setAttribute('data-copied-label', copied);
  lcFillCopyButtons();
}
function lcFillCopyButtons() {
  var labels = lcCopyLabels();
  var buttons = document.querySelectorAll('button.chat-copy');
  for (var i = 0; i < buttons.length; i++) {
    var btn = buttons[i];
    var label = btn.classList.contains('copied') ? labels.copied : labels.copy;
    btn.setAttribute('aria-label', label);
    btn.setAttribute('title', label);
  }
}
function lcCopyBlock(btn) {
  var wrap = btn.closest('.chat-code-wrap');
  var pre = wrap && wrap.querySelector('pre.chat-code');
  var text = pre ? (pre.innerText || '') : '';
  if (!text) return;
  try {
    if (window.chrome && window.chrome.webview) {
      window.chrome.webview.postMessage({ type: 'copy', text: text });
    }
  } catch (e) { /* ignore */ }
  btn.classList.add('copied');
  lcFillCopyButtons();
  setTimeout(function () {
    btn.classList.remove('copied');
    lcFillCopyButtons();
  }, 1400);
}
function lcHasTextSelection() {
  var sel = window.getSelection();
  return !!(sel && sel.rangeCount > 0 && !sel.isCollapsed);
}
function lcApplyLog(html, scroll) {
  document.getElementById('log').innerHTML = html || '';
  lcFillCopyButtons();
  if (scroll) lcScrollEnd();
}
function lcSetLog(html, scroll) {
  if (lcHasTextSelection()) {
    window.__lcPendingLog = html || '';
    window.__lcPendingScroll = !!scroll;
    window.__lcPendingPatch = null;
    return 'deferred';
  }
  window.__lcPendingLog = null;
  window.__lcPendingPatch = null;
  lcApplyLog(html, !!scroll);
  return 'ok';
}
function lcPatchLastArticle(html, scroll) {
  if (lcHasTextSelection()) {
    window.__lcPendingPatch = html || '';
    window.__lcPendingScroll = !!scroll;
    return 'deferred';
  }
  window.__lcPendingPatch = null;
  var log = document.getElementById('log');
  var articles = log.querySelectorAll('article.msg');
  if (articles.length === 0) {
    log.insertAdjacentHTML('beforeend', html || '');
  } else {
    articles[articles.length - 1].outerHTML = html || '';
  }
  if (scroll) lcScrollEnd();
  lcFillCopyButtons();
  return 'ok';
}
function lcSetAppearance(family, size) {
  document.documentElement.style.setProperty('--chat-font', '"' + family + '", "Yu Gothic UI", sans-serif');
  document.documentElement.style.setProperty('--chat-size', size + 'px');
}
document.addEventListener('selectionchange', function () {
  if (lcHasTextSelection()) return;
  if (window.__lcPendingLog != null) {
    var pending = window.__lcPendingLog;
    var scroll = !!window.__lcPendingScroll;
    window.__lcPendingLog = null;
    window.__lcPendingPatch = null;
    lcApplyLog(pending, scroll);
    return;
  }
  if (window.__lcPendingPatch != null) {
    var patch = window.__lcPendingPatch;
    var pscroll = !!window.__lcPendingScroll;
    window.__lcPendingPatch = null;
    lcPatchLastArticle(patch, pscroll);
  }
});
window.addEventListener('scroll', lcNotifyScroll, { passive: true });
document.getElementById('log').addEventListener('click', function (ev) {
  var btn = ev.target && ev.target.closest ? ev.target.closest('button.chat-copy') : null;
  if (!btn) return;
  ev.preventDefault();
  lcCopyBlock(btn);
});
</script>
</body>
</html>
""";
    }

    public static string BuildLogHtml(IReadOnlyList<Line> lines)
    {
        if (lines.Count == 0)
            return string.Empty;

        var sb = new StringBuilder();
        for (var i = 0; i < lines.Count; i++)
            sb.Append(BuildArticleHtml(lines[i]));
        return sb.ToString();
    }

    public static string BuildArticleHtml(Line line)
    {
        var sb = new StringBuilder();
        sb.Append("<article class=\"msg\">");
        if (!string.IsNullOrWhiteSpace(line.Header))
            sb.Append("<div class=\"header\">").Append(Esc(line.Header)).Append("</div>");

        var showReasoning = line.ShowReasoningPanel;
        if (showReasoning)
        {
            sb.Append("<div class=\"")
                .Append(line.LiveStream ? "reasoning live" : "reasoning")
                .Append("\">");
            if (!string.IsNullOrWhiteSpace(line.ReasoningLabel))
            {
                sb.Append("<div class=\"reasoning-label\">")
                    .Append(Esc(line.ReasoningLabel))
                    .Append("</div>");
            }

            if (line.LiveStream)
            {
                sb.Append("<p class=\"reasoning-body\">")
                    .Append(Esc(ChatRichTextDisplayNormalizer.Normalize(line.ReasoningText)))
                    .Append("<span class=\"stream-caret\">▍</span></p>");
            }
            else if (!string.IsNullOrWhiteSpace(line.ReasoningText))
            {
                sb.Append(BuildBodyWithLinks(line.ReasoningText, sentenceBreaks: true));
            }

            sb.Append("</div>");
        }

        if (!string.IsNullOrWhiteSpace(line.BodyText))
        {
            sb.Append(line.LiveStream
                ? BuildStreamingBody(line.BodyText, line.ApplySentenceBreaks)
                : BuildBodyWithLinks(line.BodyText, line.ApplySentenceBreaks));
        }

        sb.Append("</article>");
        return sb.ToString();
    }

    /// <summary>段落内の http(s) を &lt;a&gt; にする（選択は DOM のまま）。</summary>
    public static string BuildBodyWithLinks(string? sourceText, bool sentenceBreaks)
    {
        if (string.IsNullOrWhiteSpace(sourceText))
            return string.Empty;

        var normalized = ChatRichTextDisplayNormalizer.Normalize(sourceText);
        if (!sentenceBreaks)
            return BuildPlainLinkedBody(normalized);

        var blocks = ChatRichContentParser.ParseBlocks(normalized, sentenceBreaks);
        if (blocks.Count == 0)
            return $"<p>{LinkifyEscaped(normalized)}</p>";

        var sb = new StringBuilder();
        foreach (var block in blocks)
            AppendRichBlock(sb, block);

        return sb.Length > 0 ? sb.ToString() : $"<p>{ChatInlineMarkupHtml.Format(normalized)}</p>";
    }

    /// <summary>ユーザー本文。表・リスト・コピー箱にしない。</summary>
    private static string BuildPlainLinkedBody(string normalized)
    {
        var lines = normalized.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var sb = new StringBuilder();
        foreach (var line in lines)
        {
            if (line.Length == 0)
                continue;
            sb.Append("<p>").Append(LinkifyEscaped(line)).Append("</p>");
        }

        return sb.Length > 0 ? sb.ToString() : $"<p>{LinkifyEscaped(normalized)}</p>";
    }

    /// <summary>閉じたブロックはリッチ。最後の未閉じ（伸びてるリスト・表・段落）はプレーン。</summary>
    private static string BuildStreamingBody(string? sourceText, bool sentenceBreaks)
    {
        if (string.IsNullOrWhiteSpace(sourceText))
            return string.Empty;

        var normalized = ChatRichTextDisplayNormalizer.Normalize(sourceText);
        var blocks = ChatRichContentParser.ParseBlocks(normalized, sentenceBreaks);
        if (blocks.Count == 0)
        {
            return "<p class=\"reasoning-body\">"
                + Esc(normalized)
                + "</p>";
        }

        var sb = new StringBuilder();
        for (var i = 0; i < blocks.Count; i++)
        {
            var last = i == blocks.Count - 1;
            if (!last || IsClosedTail(blocks[i]))
                AppendRichBlock(sb, blocks[i]);
            else
            {
                sb.Append("<p class=\"reasoning-body\">")
                    .Append(Esc(FormatBlockPlain(blocks[i])))
                    .Append("</p>");
            }
        }

        return sb.Length > 0
            ? sb.ToString()
            : "<p class=\"reasoning-body\">" + Esc(normalized) + "</p>";
    }

    private static bool IsClosedTail(ChatDisplayBlock block) =>
        block.Kind == ChatDisplayBlockKind.Code
        || block.Kind == ChatDisplayBlockKind.Diagram
        || block.Kind == ChatDisplayBlockKind.Math
        || block.Kind == ChatDisplayBlockKind.Rule
        || (block.Kind == ChatDisplayBlockKind.Table && block.TableRows.Count >= 1);

    private static int HeadingVisualLevel(int level)
    {
        if (level <= 1)
            return 1;
        if (level == 2)
            return 2;
        return 3;
    }

    private static int OrderedListStart(ChatDisplayBlock block) =>
        block.ListStartNumber > 0 ? block.ListStartNumber : 1;

    private static string ListMark(bool ordered, int number, int itemCount)
    {
        if (!ordered)
            return "・ ";
        if (itemCount >= 2)
            return $"・{number}. ";
        return $"{number}. ";
    }

    private static string FormatBlockPlain(ChatDisplayBlock block)
    {
        switch (block.Kind)
        {
            case ChatDisplayBlockKind.List:
                if (!block.ListOrdered)
                    return string.Join('\n', block.ListItems.Select(item => "- " + item));
                var plainStart = OrderedListStart(block);
                return string.Join('\n', block.ListItems.Select((item, i) =>
                    ListMark(ordered: true, plainStart + i, block.ListItems.Count) + item));
            case ChatDisplayBlockKind.Table:
                var lines = new List<string>();
                if (block.TableHeader.Count > 0)
                {
                    lines.Add("| " + string.Join(" | ", block.TableHeader) + " |");
                    lines.Add("| " + string.Join(" | ", block.TableHeader.Select(_ => "---")) + " |");
                }

                foreach (var row in block.TableRows)
                    lines.Add("| " + string.Join(" | ", row) + " |");
                return string.Join('\n', lines);
            case ChatDisplayBlockKind.Code:
            case ChatDisplayBlockKind.Diagram:
            case ChatDisplayBlockKind.Math:
                return block.CodeText;
            case ChatDisplayBlockKind.Heading:
                return block.HeadingText;
            case ChatDisplayBlockKind.Rule:
                return string.Empty;
            default:
                return string.Join('\n', block.ParagraphLines);
        }
    }

    private static void AppendRichBlock(StringBuilder sb, ChatDisplayBlock block)
    {
        switch (block.Kind)
        {
            case ChatDisplayBlockKind.Rule:
                sb.Append("<hr class=\"chat-rule\">");
                break;
            case ChatDisplayBlockKind.Heading:
                sb.Append("<p class=\"chat-heading lv")
                    .Append(HeadingVisualLevel(block.HeadingLevel))
                    .Append("\">")
                    .Append(ChatInlineMarkupHtml.Format(block.HeadingText))
                    .Append("</p>");
                break;
            case ChatDisplayBlockKind.Paragraph:
                foreach (var paragraphLine in block.ParagraphLines)
                {
                    if (paragraphLine.Length > 0)
                        sb.Append("<p>").Append(ChatInlineMarkupHtml.Format(paragraphLine)).Append("</p>");
                }
                break;
            case ChatDisplayBlockKind.List:
                var start = OrderedListStart(block);
                if (!block.ListOrdered)
                    sb.Append("<ul class=\"chat-list\">");
                else if (start == 1)
                    sb.Append("<ol class=\"chat-list\">");
                else
                    sb.Append("<ol class=\"chat-list\" start=\"").Append(start).Append("\">");
                for (var i = 0; i < block.ListItems.Count; i++)
                {
                    var mark = ListMark(block.ListOrdered, start + i, block.ListItems.Count);
                    sb.Append("<li><span class=\"list-mark\">")
                        .Append(Esc(mark))
                        .Append("</span>")
                        .Append(ChatInlineMarkupHtml.Format(block.ListItems[i]))
                        .Append("</li>");
                }

                sb.Append(block.ListOrdered ? "</ol>" : "</ul>");
                break;
            case ChatDisplayBlockKind.Table:
                sb.Append(BuildTableHtml(block.TableHeader, block.TableRows));
                break;
            case ChatDisplayBlockKind.Code:
                sb.Append("<div class=\"chat-code-wrap\">")
                    .Append("<button type=\"button\" class=\"chat-copy\">")
                    .Append(CopyIconSvg)
                    .Append("</button>")
                    .Append("<pre class=\"chat-code\">")
                    .Append(Esc(block.CodeText))
                    .Append("</pre></div>");
                break;
            case ChatDisplayBlockKind.Diagram:
                var svg = ChatD2Diagram.ToSvg(block.CodeText);
                if (svg.Length == 0)
                {
                    sb.Append("<pre class=\"chat-code\">").Append(Esc(block.CodeText)).Append("</pre>");
                }
                else
                {
                    sb.Append("<div class=\"chat-diagram\">").Append(svg).Append("</div>");
                }
                break;
            case ChatDisplayBlockKind.Math:
                sb.Append(ChatLatexHtml.ToBlockHtml(block.CodeText));
                break;
        }
    }

    private static string BuildTableHtml(
        IReadOnlyList<string> header,
        IReadOnlyList<IReadOnlyList<string>> rows)
    {
        if (header.Count == 0)
            return string.Empty;

        var columnCount = Math.Max(header.Count, rows.Count > 0 ? rows.Max(r => r.Count) : 0);
        if (columnCount == 0)
            return string.Empty;

        var sb = new StringBuilder();
        sb.Append("<table class=\"chat-table\"><thead><tr>");
        for (var c = 0; c < columnCount; c++)
        {
            var cell = c < header.Count ? cellSanitize(header[c]) : string.Empty;
            sb.Append("<th>").Append(ChatInlineMarkupHtml.Format(cell)).Append("</th>");
        }

        sb.Append("</tr></thead><tbody>");
        foreach (var row in rows)
        {
            sb.Append("<tr>");
            for (var c = 0; c < columnCount; c++)
            {
                var cell = c < row.Count ? cellSanitize(row[c]) : string.Empty;
                sb.Append("<td>").Append(ChatInlineMarkupHtml.Format(cell)).Append("</td>");
            }

            sb.Append("</tr>");
        }

        sb.Append("</tbody></table>");
        return sb.ToString();

        static string cellSanitize(string? text) => ChatTableBoxFormatter.SanitizeCell(text);
    }

    internal static string LinkifyEscaped(string text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        if (text.IndexOf("http", StringComparison.OrdinalIgnoreCase) < 0)
            return Esc(text);

        var sb = new StringBuilder();
        foreach (var segment in ChatMessageUrlExtractor.SplitByUrls(text))
        {
            if (segment.IsUrl
                && Uri.TryCreate(segment.Text, UriKind.Absolute, out var uri)
                && uri.Scheme is "http" or "https")
            {
                sb.Append("<a href=\"")
                    .Append(Esc(uri.AbsoluteUri))
                    .Append("\">")
                    .Append(Esc(segment.Text))
                    .Append("</a>");
            }
            else
            {
                sb.Append(Esc(segment.Text));
            }
        }

        return sb.ToString();
    }

    private static string Esc(string text) => WebUtility.HtmlEncode(text);
}
