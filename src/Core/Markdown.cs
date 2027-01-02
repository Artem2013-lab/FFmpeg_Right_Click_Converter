using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace FFmpegConverter;

/// <summary>
/// Markdown без сторонних библиотек: Markdown → HTML и обычный текст, HTML → Markdown, TXT → Markdown.
/// Поддерживаются заголовки, абзацы, списки (вложенные и с галочками), цитаты, таблицы, блоки кода,
/// ссылки, картинки и выделение. «Сырой» HTML внутри Markdown не выполняется, а показывается как текст.
/// </summary>
public static partial class Markdown
{
    private const int MaximumDepth = 32;

    // ---------- Markdown → HTML ----------

    public static string ToHtmlDocument(string markdown, string title, Func<string, string?>? image = null,
        CancellationToken token = default) =>
        "<!DOCTYPE html>\n<html>\n<head>\n<meta charset=\"utf-8\">\n<title>" + Escape(title) + "</title>\n<style>\n"
        + "body{font-family:'Segoe UI',Arial,sans-serif;line-height:1.45;max-width:52em;margin:2em auto;padding:0 1em}\n"
        + "pre,code{font-family:Consolas,'Courier New',monospace}\npre{background:#f4f4f4;padding:8px;white-space:pre-wrap}\n"
        + "blockquote{margin-left:0;padding-left:1em;border-left:3px solid #bbb}\n"
        + "table{border-collapse:collapse}\nth,td{border:1px solid #999;padding:4px 8px}\nimg{max-width:100%}\n"
        + "</style>\n</head>\n<body>\n" + ToHtml(markdown, image, token) + "</body>\n</html>\n";

    /// <summary>Обычный текст как веб-страница: все знаки, отступы и переносы строк сохраняются.</summary>
    public static string TextToHtmlDocument(string text, string title) =>
        "<!DOCTYPE html>\n<html>\n<head>\n<meta charset=\"utf-8\">\n<title>" + Escape(title) + "</title>\n<style>\n"
        + "body{margin:2em}\npre{font-family:Consolas,'Courier New',monospace;white-space:pre-wrap;overflow-wrap:anywhere}\n"
        // Первый перевод строки сразу после <pre> браузер отбрасывает, поэтому он добавлен отдельно.
        + "</style>\n</head>\n<body>\n<pre>\n" + Escape(text.Replace("\r\n", "\n").Replace('\r', '\n')) + "</pre>\n</body>\n</html>\n";

    /// <param name="image">Заменяет адрес картинки; null в ответе — вместо картинки остаётся подпись.</param>
    public static string ToHtml(string markdown, Func<string, string?>? image = null, CancellationToken token = default)
    {
        var lines = markdown.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "    ").Split('\n').ToList();
        var references = new Dictionary<string, (string Url, string Title)>(StringComparer.OrdinalIgnoreCase);
        var fenced = false;
        for (var i = 0; i < lines.Count; i++)
        {
            if (Fence().IsMatch(lines[i])) fenced = !fenced;
            if (fenced || Reference().Match(lines[i]) is not { Success: true } match) continue;
            references[match.Groups[1].Value] = (match.Groups[2].Value.Trim('<', '>'), match.Groups[3].Value);
            lines[i] = "";
        }
        var result = new StringBuilder();
        Blocks(lines, result, new Context(references, image, token), 0);
        return result.ToString();
    }

    private sealed record Context(Dictionary<string, (string Url, string Title)> References, Func<string, string?>? Image,
        CancellationToken Token);

    private static bool Blank(string line) => line.Trim().Length == 0;

    private static int Indent(string line) => line.Length - line.TrimStart(' ').Length;

    private static bool StartsBlock(string line) =>
        Heading().IsMatch(line) || Fence().IsMatch(line) || Rule().IsMatch(line) || line.TrimStart().StartsWith('>')
        || ListItem().Match(line) is { Success: true } item && (item.Groups[2].Value is "-" or "*" or "+" or "1." or "1)");

    private static void Blocks(IReadOnlyList<string> lines, StringBuilder result, Context context, int depth, bool tight = false)
    {
        if (depth > MaximumDepth)
        {
            result.Append("<p>").Append(Escape(string.Join(' ', lines))).Append("</p>\n");
            return;
        }
        var i = 0;
        while (i < lines.Count)
        {
            context.Token.ThrowIfCancellationRequested();
            var line = lines[i];
            if (Blank(line)) { i++; continue; }

            if (Fence().Match(line) is { Success: true } fence)
            {
                var marker = fence.Groups[2].Value;
                var indent = fence.Groups[1].Length;
                var code = new List<string>();
                for (i++; i < lines.Count; i++)
                {
                    var end = lines[i].Trim();
                    if (end.StartsWith(marker) && end.Trim(marker[0]).Length == 0) { i++; break; }
                    code.Add(lines[i][Math.Min(indent, Indent(lines[i]))..]);
                }
                Code(result, code, fence.Groups[3].Value.Trim().Split(' ')[0]);
            }
            else if (Indent(line) >= 4)
            {
                var code = new List<string>();
                while (i < lines.Count && (Blank(lines[i]) || Indent(lines[i]) >= 4))
                    code.Add(lines[i].Length >= 4 ? lines[i++][4..] : lines[i++]);
                while (code.Count > 0 && Blank(code[^1])) code.RemoveAt(code.Count - 1);
                Code(result, code, "");
            }
            else if (Heading().Match(line) is { Success: true } heading)
            {
                var level = heading.Groups[1].Length;
                result.Append($"<h{level}>").Append(Inline(heading.Groups[2].Value, context, 0)).Append($"</h{level}>\n");
                i++;
            }
            else if (Rule().IsMatch(line)) { result.Append("<hr>\n"); i++; }
            else if (line.TrimStart().StartsWith('>'))
            {
                var quoted = new List<string>();
                while (i < lines.Count && !Blank(lines[i])
                    && (lines[i].TrimStart().StartsWith('>') || quoted.Count > 0 && !StartsBlock(lines[i])))
                {
                    var text = lines[i++].TrimStart();
                    if (text.StartsWith('>')) text = text.Length > 1 && text[1] == ' ' ? text[2..] : text[1..];
                    quoted.Add(text);
                }
                result.Append("<blockquote>\n");
                Blocks(quoted, result, context, depth + 1);
                result.Append("</blockquote>\n");
            }
            else if (ListItem().IsMatch(line)) i = List(lines, i, result, context, depth);
            else if (i + 1 < lines.Count && line.Contains('|') && IsDivider(lines[i + 1])) i = Table(lines, i, result, context);
            else
            {
                var paragraph = new List<string>();
                var level = 0;
                while (i < lines.Count && !Blank(lines[i]))
                {
                    if (paragraph.Count > 0 && Setext().Match(lines[i]) is { Success: true } setext)
                    {
                        level = setext.Groups[1].Value[0] == '=' ? 1 : 2;
                        i++;
                        break;
                    }
                    if (paragraph.Count > 0 && StartsBlock(lines[i])) break;
                    paragraph.Add(lines[i++].TrimStart());
                }
                var html = new StringBuilder();
                for (var n = 0; n < paragraph.Count; n++)
                {
                    var text = paragraph[n];
                    var broken = n + 1 < paragraph.Count && (text.EndsWith("  ") || text.EndsWith('\\'));
                    html.Append(broken ? text.TrimEnd(' ', '\\') + "\u0001" : text.TrimEnd());
                    if (n + 1 < paragraph.Count) html.Append('\n');
                }
                var content = Inline(html.ToString(), context, 0).Replace("\u0001", "<br>");
                if (level > 0) result.Append($"<h{level}>{content}</h{level}>\n");
                else if (tight) result.Append(content).Append('\n');
                else result.Append("<p>").Append(content).Append("</p>\n");
            }
        }
    }

    private static void Code(StringBuilder result, List<string> code, string language)
    {
        var type = language.Length > 0 && language.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '+' or '#')
            ? $" class=\"language-{language}\"" : "";
        result.Append($"<pre><code{type}>").Append(Escape(string.Join('\n', code))).Append("</code></pre>\n");
    }

    private static int List(IReadOnlyList<string> lines, int i, StringBuilder result, Context context, int depth)
    {
        var first = ListItem().Match(lines[i]);
        var indent = first.Groups[1].Length;
        var ordered = char.IsDigit(first.Groups[2].Value[0]);
        var start = ordered ? first.Groups[2].Value.TrimEnd('.', ')') : "";
        var items = new List<List<string>>();
        var loose = false;
        while (i < lines.Count)
        {
            var match = ListItem().Match(lines[i]);
            if (!match.Success || match.Groups[1].Length >= indent + 2 || char.IsDigit(match.Groups[2].Value[0]) != ordered
                || Rule().IsMatch(lines[i])) break;
            var content = match.Groups[1].Length + match.Groups[2].Length + 1;
            var item = new List<string> { match.Groups[3].Value };
            i++;
            var blank = false;
            while (i < lines.Count)
            {
                if (Blank(lines[i])) { item.Add(""); blank = true; i++; continue; }
                var nested = Indent(lines[i]);
                if (nested >= Math.Min(content, indent + 2)) item.Add(lines[i][Math.Min(nested, content)..]);
                else if (!blank && !StartsBlock(lines[i]) && !ListItem().IsMatch(lines[i])) item.Add(lines[i].TrimStart());
                else break;
                blank = false;
                i++;
            }
            var trailing = 0;
            while (item.Count > 0 && Blank(item[^1])) { item.RemoveAt(item.Count - 1); trailing++; }
            // Пустая строка между пунктами делает список «свободным» (с абзацами).
            if (item.Any(Blank) || trailing > 0 && i < lines.Count && ListItem().Match(lines[i]) is { Success: true } next
                && next.Groups[1].Length < indent + 2) loose = true;
            items.Add(item);
        }
        var tag = ordered ? "ol" : "ul";
        result.Append(ordered && start is not ("1" or "") ? $"<ol start=\"{start}\">\n" : $"<{tag}>\n");
        foreach (var item in items)
        {
            var box = "";
            if (item.Count > 0 && Task().Match(item[0]) is { Success: true } task)
            {
                box = task.Groups[1].Value == " " ? "\u2610 " : "\u2611 ";
                item[0] = task.Groups[2].Value;
            }
            var inner = new StringBuilder();
            Blocks(item, inner, context, depth + 1, tight: !loose);
            var html = inner.ToString().TrimEnd('\n');
            if (box.Length > 0) html = html.StartsWith("<p>") ? "<p>" + box + html[3..] : box + html;
            result.Append("<li>").Append(html).Append("</li>\n");
        }
        result.Append($"</{tag}>\n");
        return i;
    }

    private static List<string> Cells(string line)
    {
        line = line.Trim();
        if (line.StartsWith('|')) line = line[1..];
        if (line.EndsWith('|') && !line.EndsWith("\\|")) line = line[..^1];
        return [.. CellSplit().Split(line).Select(c => c.Trim().Replace("\\|", "|"))];
    }

    private static bool IsDivider(string line) =>
        line.Contains('-') && (line.Contains('|') || line.Contains(':')) && Cells(line).All(c => Divider().IsMatch(c));

    private static int Table(IReadOnlyList<string> lines, int i, StringBuilder result, Context context)
    {
        var header = Cells(lines[i]);
        var align = Cells(lines[i + 1]).Select(c => c.StartsWith(':') && c.EndsWith(':') ? " align=\"center\""
            : c.EndsWith(':') ? " align=\"right\"" : "").ToList();
        void Row(List<string> cells, string tag)
        {
            result.Append("<tr>");
            for (var n = 0; n < header.Count; n++)
                result.Append($"<{tag}{(n < align.Count ? align[n] : "")}>")
                    .Append(n < cells.Count ? Inline(cells[n], context, 0) : "").Append($"</{tag}>");
            result.Append("</tr>\n");
        }
        result.Append("<table border=\"1\" cellspacing=\"0\" cellpadding=\"4\">\n<thead>\n");
        Row(header, "th");
        result.Append("</thead>\n<tbody>\n");
        for (i += 2; i < lines.Count && !Blank(lines[i]) && lines[i].Contains('|'); i++) Row(Cells(lines[i]), "td");
        result.Append("</tbody>\n</table>\n");
        return i;
    }

    public static string Escape(string text) =>
        text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    private static bool SafeUrl(string url)
    {
        var colon = url.IndexOf(':');
        if (colon < 0 || url.IndexOfAny(['/', '?', '#']) is var slash && slash >= 0 && slash < colon) return true;
        return url[..colon].ToLowerInvariant() is "http" or "https" or "mailto" or "ftp" or "tel";
    }

    /// <summary>Готовые куски HTML заменяются метками, чтобы следующие правила их не меняли.</summary>
    private static string Inline(string text, Context context, int depth, List<string>? shared = null)
    {
        if (depth > 8) return Escape(text);
        // Подпись ссылки разбирается с тем же списком меток: код внутри ссылки не теряется.
        var pieces = shared ?? [];
        string Keep(string html)
        {
            pieces.Add(html);
            return $"\u0002{pieces.Count - 1}\u0003";
        }
        if (shared is null) text = text.Replace("\u0002", "").Replace("\u0003", "");
        text = CodeSpan().Replace(text, m => Keep("<code>" + Escape(m.Groups[2].Value.Replace('\n', ' ').Trim(' ')) + "</code>"));
        text = Escaped().Replace(text, m => Keep(Escape(m.Groups[1].Value)));
        text = LineBreak().Replace(text, _ => Keep("<br>"));
        text = AutoLink().Replace(text, m => Keep($"<a href=\"{Escape(Address(m.Groups[1].Value))}\">{Escape(m.Groups[1].Value)}</a>"));

        string Link(bool picture, string label, string url, string title)
        {
            var attribute = title.Length > 0 ? $" title=\"{Escape(title)}\"" : "";
            if (picture)
            {
                var source = context.Image is null ? (SafeUrl(url) ? url : null) : context.Image(url);
                return source is null ? Keep("[" + Escape(label) + "]")
                    : Keep($"<img src=\"{Escape(source)}\" alt=\"{Escape(label)}\"{attribute}>");
            }
            var content = Inline(label, context, depth + 1, pieces);
            return SafeUrl(url) ? Keep($"<a href=\"{Escape(url)}\"{attribute}>{content}</a>") : Keep(content);
        }
        text = InlineLink().Replace(text, m => Link(m.Groups[1].Length > 0, m.Groups[2].Value,
            m.Groups[3].Value.Trim('<', '>'), m.Groups[4].Value));
        text = ReferenceLink().Replace(text, m =>
        {
            var key = m.Groups[3].Length > 0 ? m.Groups[3].Value : m.Groups[2].Value;
            return context.References.TryGetValue(key, out var target)
                ? Link(m.Groups[1].Length > 0, m.Groups[2].Value, target.Url, target.Title) : m.Value;
        });

        text = Escape(text);
        text = Strong().Replace(text, "<strong>$2</strong>");
        text = Emphasis().Replace(text, "<em>$2</em>");
        text = Strike().Replace(text, "<del>$1</del>");
        return Restore(text, pieces);
    }

    private static string Address(string value) => value.Contains(':') ? value : "mailto:" + value;

    private static string Restore(string text, List<string> pieces)
    {
        while (text.Contains('\u0002'))
        {
            var next = Marker().Replace(text, m => int.Parse(m.Groups[1].Value) is var n && n < pieces.Count ? pieces[n] : "");
            if (next == text) break;
            text = next;
        }
        return text;
    }

    // ---------- HTML → Markdown и текст ----------

    private sealed class Node(string name)
    {
        public string Name { get; } = name;
        public string Text { get; init; } = "";
        public Dictionary<string, string> Attributes { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<Node> Children { get; } = [];
        public Node? Parent { get; set; }
        public string Get(string key) => Attributes.GetValueOrDefault(key, "");
    }

    private static readonly HashSet<string> Void =
        ["br", "hr", "img", "meta", "link", "input", "col", "area", "base", "wbr", "source", "embed", "param"];

    private static Node Parse(string html)
    {
        var root = new Node("#root");
        var current = root;
        var depth = 0;
        void Add(Node node)
        {
            node.Parent = current;
            current.Children.Add(node);
        }
        // Незакрытые абзацы, пункты и ячейки закрываются началом следующего.
        void Close(string[] names, string[] limits)
        {
            var levels = 1;
            for (var node = current; node.Parent is not null; node = node.Parent, levels++)
            {
                if (limits.Contains(node.Name)) return;
                if (!names.Contains(node.Name)) continue;
                current = node.Parent;
                depth -= levels;
                return;
            }
        }
        foreach (Match match in Token().Matches(html))
        {
            if (match.Groups["skip"].Success) continue;
            if (match.Groups["text"].Success)
            {
                Add(new Node("#text") { Text = WebUtility.HtmlDecode(match.Value) });
                continue;
            }
            var name = match.Groups["name"].Value.ToLowerInvariant();
            if (match.Groups["close"].Length > 0)
            {
                Close([name], []);
                continue;
            }
            if (name is "li") Close(["li"], ["ul", "ol"]);
            else if (name is "tr") Close(["tr"], ["table"]);
            else if (name is "td" or "th") Close(["td", "th"], ["tr", "table"]);
            else if (name is "dt" or "dd") Close(["dt", "dd"], ["dl"]);
            if (name is "p" or "ul" or "ol" or "table" or "pre" or "blockquote" or "div" or "hr"
                || name.Length == 2 && name[0] == 'h' && char.IsDigit(name[1]))
                Close(["p"], ["li", "td", "th", "div", "blockquote"]);
            var element = new Node(name);
            foreach (Match attribute in Attribute().Matches(match.Groups["attributes"].Value))
                element.Attributes[attribute.Groups[1].Value] = WebUtility.HtmlDecode(
                    attribute.Groups[2].Success ? attribute.Groups[2].Value
                    : attribute.Groups[3].Success ? attribute.Groups[3].Value : attribute.Groups[4].Value);
            Add(element);
            if (Void.Contains(name) || match.Value.EndsWith("/>") || depth > 200) continue;
            current = element;
            depth++;
        }
        return root;
    }

    public static string FromHtml(string html)
    {
        var result = new StringBuilder();
        Write(Parse(html), result);
        return Tidy(result.ToString());
    }

    private static string Tidy(string text) => ExtraLines().Replace(text.Replace('\u0004', ' '), "\n\n").Trim('\n', ' ') + "\n";

    private static string Content(Node node)
    {
        var result = new StringBuilder();
        foreach (var child in node.Children) Write(child, result);
        return result.ToString();
    }

    private static string OneLine(string text) => Spaces().Replace(text.Replace("  \n", " ").Replace('\n', ' '), " ").Trim();

    private static void Block(StringBuilder result, string text)
    {
        if (text.Trim().Length == 0) return;
        result.Append("\n\n").Append(text.Trim('\n')).Append("\n\n");
    }

    private static string Wrap(string content, string mark)
    {
        var text = content.Trim();
        if (text.Length == 0) return content;
        var before = content.Length - content.TrimStart().Length > 0 ? " " : "";
        var after = content.Length - content.TrimEnd().Length > 0 ? " " : "";
        return before + mark + text + mark + after;
    }

    private static string RawText(Node node) =>
        node.Name == "#text" ? node.Text : node.Name == "br" ? "\n" : string.Concat(node.Children.Select(RawText));

    private static void Write(Node node, StringBuilder result)
    {
        switch (node.Name)
        {
            case "#text":
                var text = Spaces().Replace(node.Text.Replace('\n', ' ').Replace('\r', ' '), " ");
                if (result.Length == 0 || result[^1] is '\n' or ' ') text = text.TrimStart(' ');
                result.Append(EscapeText(text, result.Length == 0 || result[^1] == '\n'));
                break;
            case "script" or "style" or "head" or "title" or "noscript" or "template" or "#comment": break;
            case "br": result.Append("  \n"); break;
            case "hr": Block(result, "---"); break;
            case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                var heading = OneLine(Content(node));
                if (heading.Length > 0) Block(result, new string('#', node.Name[1] - '0') + " " + heading);
                break;
            case "p" or "div" or "section" or "article" or "header" or "footer" or "main" or "nav" or "figure" or "center"
                or "dl" or "dt" or "dd" or "figcaption":
                Block(result, Content(node));
                break;
            case "strong" or "b": result.Append(Wrap(Content(node), "**")); break;
            case "em" or "i": result.Append(Wrap(Content(node), "*")); break;
            case "del" or "s" or "strike": result.Append(Wrap(Content(node), "~~")); break;
            case "code" or "tt" or "kbd" or "samp":
                var code = RawText(node);
                var ticks = code.Contains('`') ? "``" : "`";
                if (code.Length > 0) result.Append(ticks).Append(code.Contains('`') ? " " + code + " " : code).Append(ticks);
                break;
            case "pre":
                var raw = RawText(node).Trim('\n');
                var language = node.Children.FirstOrDefault(c => c.Name == "code")?.Get("class") ?? "";
                language = language.StartsWith("language-") ? language[9..] : "";
                var fence = raw.Contains("```") ? "~~~" : "```";
                Block(result, fence + language + "\n" + raw + "\n" + fence);
                break;
            case "a":
                var label = Content(node);
                var href = node.Get("href");
                if (href.Length == 0 || !SafeUrl(href) || label.Trim().Length == 0) result.Append(label);
                else result.Append('[').Append(OneLine(label)).Append("](").Append(Url(href)).Append(')');
                break;
            case "img":
                var source = node.Get("src");
                var alternative = node.Get("alt");
                if (source.Length > 0 && !source.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && SafeUrl(source))
                    result.Append("![").Append(alternative).Append("](").Append(Url(source)).Append(')');
                else if (alternative.Length > 0) result.Append(alternative);
                break;
            case "blockquote":
                var quote = Tidy(Content(node)).TrimEnd('\n');
                if (quote.Length > 0) Block(result, string.Join('\n', quote.Split('\n').Select(l => l.Length == 0 ? ">" : "> " + l)));
                break;
            case "ul" or "ol": WriteList(node, result); break;
            case "table": WriteTable(node, result); break;
            default:
                foreach (var child in node.Children) Write(child, result);
                break;
        }
    }

    private static string Url(string url) => url.Replace(" ", "%20").Replace("(", "%28").Replace(")", "%29");

    private static void WriteList(Node list, StringBuilder result)
    {
        var number = int.TryParse(list.Get("start"), out var start) ? start : 1;
        var items = new StringBuilder();
        foreach (var child in list.Children.Where(c => c.Name is "li" or "ul" or "ol"))
        {
            var body = string.Join('\n', Tidy(Content(child)).TrimEnd('\n').Split('\n')
                .Select(l => l.EndsWith("  ") ? l : l.TrimEnd()));
            body = ExtraLines().Replace(body, "\n\n").Replace("\n\n", "\n");
            if (body.Length == 0) continue;
            if (child.Name != "li")
            {
                items.Append(string.Join('\n', body.Split('\n').Select(l => "    " + l))).Append('\n');
                continue;
            }
            var marker = list.Name == "ol" ? $"{number++}. " : "- ";
            if (body.StartsWith("\u2610 ")) body = "[ ] " + body[2..];
            else if (body.StartsWith("\u2611 ")) body = "[x] " + body[2..];
            var lines = body.Split('\n');
            // Пункт, состоящий только из вложенного списка (так экспортирует LibreOffice), не получает своего маркера.
            if (ListItem().IsMatch(lines[0]))
                items.Append(string.Join('\n', lines.Select(l => "    " + l))).Append('\n');
            else
                items.Append(marker).Append(lines[0]).Append('\n')
                    .Append(string.Concat(lines.Skip(1).Select(l => new string(' ', marker.Length) + l + "\n")));
        }
        Block(result, items.ToString());
    }

    private static void WriteTable(Node table, StringBuilder result)
    {
        var rows = new List<List<string>>();
        void Collect(Node node)
        {
            foreach (var child in node.Children)
                if (child.Name == "tr")
                    rows.Add(child.Children.Where(c => c.Name is "td" or "th")
                        .Select(c => OneLine(Content(c)).Replace("|", "\\|")).ToList());
                else if (child.Name != "table") Collect(child);
        }
        Collect(table);
        var width = rows.Count == 0 ? 0 : rows.Max(r => r.Count);
        if (width == 0) return;
        var text = new StringBuilder();
        for (var i = 0; i < rows.Count; i++)
        {
            text.Append("| ").Append(string.Join(" | ", rows[i].Concat(Enumerable.Repeat("", width - rows[i].Count)))).Append(" |\n");
            if (i == 0) text.Append('|').Append(string.Concat(Enumerable.Repeat(" --- |", width))).Append('\n');
        }
        Block(result, text.ToString());
    }

    private static string EscapeText(string text, bool lineStart)
    {
        text = Special().Replace(text, @"\$0");
        if (!lineStart) return text;
        text = LineStartMark().Replace(text, @"\$0");
        return LineStartNumber().Replace(text, @"$1\$2");
    }

    /// <summary>Обычный текст без разметки: структура (списки, таблицы, абзацы) сохраняется отступами и строками.</summary>
    public static string ToPlainText(string markdown, CancellationToken token = default)
    {
        var result = new StringBuilder();
        Plain(Parse(ToHtml(markdown, token: token)), result, "");
        return ExtraLines().Replace(result.ToString(), "\n\n").Trim('\n') + "\n";
    }

    private static void Plain(Node node, StringBuilder result, string indent)
    {
        void Line() { if (result.Length > 0 && result[^1] != '\n') result.Append('\n'); }
        void Children(string inner) { foreach (var child in node.Children) Plain(child, result, inner); }
        switch (node.Name)
        {
            case "#text":
                var text = node.Text;
                if (result.Length == 0 || result[^1] == '\n') text = text.TrimStart('\n');
                if (node.Parent?.Name is "#root" or "ul" or "ol" or "table" or "thead" or "tbody" or "tr" && text.Trim().Length == 0) return;
                result.Append(text);
                break;
            case "br": result.Append('\n'); break;
            case "hr": Line(); result.Append("----------\n\n"); break;
            case "pre": Line(); result.Append(RawText(node).TrimEnd('\n')).Append("\n\n"); break;
            case "a":
                Children(indent);
                var href = node.Get("href");
                if (href.Length > 0 && href != RawText(node) && href != "mailto:" + RawText(node) && href[0] != '#')
                    result.Append(" (").Append(href).Append(')');
                break;
            case "img": result.Append(node.Get("alt")); break;
            case "ul" or "ol":
                Line();
                var number = int.TryParse(node.Get("start"), out var start) ? start : 1;
                foreach (var item in node.Children.Where(c => c.Name == "li"))
                {
                    Line();
                    result.Append(indent).Append(node.Name == "ol" ? $"{number++}. " : "• ");
                    foreach (var child in item.Children) Plain(child, result, indent + "    ");
                    Line();
                }
                if (indent.Length == 0) result.Append('\n');
                break;
            case "tr":
                Line();
                result.Append(string.Join('\t', node.Children.Where(c => c.Name is "td" or "th")
                    .Select(c => RawText(c).Trim()))).Append('\n');
                break;
            case "p" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "table" or "blockquote":
                if (node.Parent?.Name != "li") Line();
                Children(indent);
                Line();
                if (node.Parent?.Name != "li") result.Append('\n');
                break;
            default: Children(indent); break;
        }
    }

    /// <summary>
    /// TXT → Markdown: знаки разметки экранируются, переносы строк сохраняются, списки и ссылки остаются.
    /// Заголовки и таблицы из обычного текста не угадываются.
    /// </summary>
    public static string FromText(string text)
    {
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var result = new StringBuilder();
        var code = false;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd();
            if (line.Length == 0) { result.Append('\n'); code = false; continue; }
            // Строки с отступом после пустой строки — это блок кода, он не экранируется.
            if ((line.StartsWith("    ") || line.StartsWith('\t')) && !PlainList().IsMatch(line)
                && (code || i == 0 || lines[i - 1].Trim().Length == 0))
            {
                code = true;
                result.Append(line).Append('\n');
                continue;
            }
            code = false;
            var list = PlainList().Match(line);
            if (list.Success)
                line = list.Groups[1].Value + (list.Groups[2].Value is "•" or "·" ? "-" : list.Groups[2].Value) + " "
                    + Special().Replace(list.Groups[3].Value, @"\$0");
            else line = EscapeText(line.Trim(), true);
            result.Append(line);
            var next = i + 1 < lines.Length ? lines[i + 1] : "";
            if (!list.Success && next.Trim().Length > 0 && !PlainList().IsMatch(next)) result.Append("  ");
            result.Append('\n');
        }
        return ExtraLines().Replace(result.ToString(), "\n\n").Trim('\n') + "\n";
    }

    [GeneratedRegex(@"^( {0,3})(`{3,}|~{3,})([^`]*)$")] private static partial Regex Fence();
    [GeneratedRegex(@"^ {0,3}\[([^\]\^]+)\]:\s+(<[^>]*>|\S+)(?:\s+[""'(](.*)[""')])?\s*$")] private static partial Regex Reference();
    [GeneratedRegex(@"^ {0,3}(#{1,6})(?:\s+(.*?))??(?:\s+#+)?\s*$")] private static partial Regex Heading();
    [GeneratedRegex(@"^ {0,3}([-*_])(?:\s*\1){2,}\s*$")] private static partial Regex Rule();
    [GeneratedRegex(@"^ {0,3}(=+|-+)\s*$")] private static partial Regex Setext();
    [GeneratedRegex(@"^( *)([-*+]|\d{1,9}[.)])(?: +(.*))?$")] private static partial Regex ListItem();
    [GeneratedRegex(@"^\[([ xX])\]\s+(.*)$")] private static partial Regex Task();
    [GeneratedRegex(@"(?<!\\)\|")] private static partial Regex CellSplit();
    [GeneratedRegex(@"^:?-+:?$")] private static partial Regex Divider();
    [GeneratedRegex(@"(?<![`\\])(`+)(?!`)(.+?)(?<!`)\1(?!`)", RegexOptions.Singleline, 2000)] private static partial Regex CodeSpan();
    [GeneratedRegex(@"\\([\\`*_{}\[\]()#+\-.!|~<>])")] private static partial Regex Escaped();
    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase)] private static partial Regex LineBreak();
    [GeneratedRegex(@"<((?:https?|ftp|mailto):[^\s<>]+|[^\s<>@:]+@[^\s<>@]+\.[^\s<>@]+)>")] private static partial Regex AutoLink();
    [GeneratedRegex(@"(!?)\[((?:[^\[\]]|\[[^\[\]]*\])*)\]\(\s*(<[^>]*>|(?:[^()\s]|\([^()\s]*\))*)(?:\s+[""'](.*?)[""'])?\s*\)", RegexOptions.None, 2000)] private static partial Regex InlineLink();
    [GeneratedRegex(@"(!?)\[([^\[\]]+)\](?:\[([^\[\]]*)\])?")] private static partial Regex ReferenceLink();
    [GeneratedRegex(@"(\*\*|(?<![\p{L}\p{N}])__)(?=\S)(.+?)(?<=\S)\1", RegexOptions.Singleline, 2000)] private static partial Regex Strong();
    [GeneratedRegex(@"(\*|(?<![\p{L}\p{N}])_(?!_))(?=[^\s*_])(.+?)(?<=[^\s*_])(?:(?<=\*.*)\*|_(?![\p{L}\p{N}]))", RegexOptions.Singleline, 2000)] private static partial Regex Emphasis();
    [GeneratedRegex(@"~~(?=\S)(.+?)(?<=\S)~~", RegexOptions.Singleline, 2000)] private static partial Regex Strike();
    [GeneratedRegex("\u0002(\\d+)\u0003")] private static partial Regex Marker();
    [GeneratedRegex(@"(?<skip><!--.*?(?:-->|$)|<![^>]*>|<\?[^>]*>|<(script|style)\b[^>]*>.*?(?:</\1\s*>|$))|<(?<close>/?)(?<name>[a-zA-Z][\w:-]*)(?<attributes>(?:""[^""]*""|'[^']*'|[^'"">])*)>|(?<text>[^<]+|<)", RegexOptions.Singleline | RegexOptions.IgnoreCase, 10000)] private static partial Regex Token();
    [GeneratedRegex(@"([\w:-]+)\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s""'>/]+))")] private static partial Regex Attribute();
    [GeneratedRegex("\n[ \t]*(?:\n[ \t]*){2,}|\n[ \t]+\n")] private static partial Regex ExtraLines();
    [GeneratedRegex("[ \t]{2,}|\t")] private static partial Regex Spaces();
    [GeneratedRegex(@"[\\`*\[\]]|(?<![\p{L}\p{N}])_|_(?![\p{L}\p{N}])|<(?=[a-zA-Z/!])|~~")] private static partial Regex Special();
    [GeneratedRegex(@"^(#{1,6}(?=\s)|>|[-+](?=\s)|={3,}|-{3,})")] private static partial Regex LineStartMark();
    [GeneratedRegex(@"^(\d{1,9})([.)])(?=\s)")] private static partial Regex LineStartNumber();
    [GeneratedRegex(@"^(\s*)([-*+•·]|\d{1,9}[.)])\s+(.*)$")] private static partial Regex PlainList();
}
