using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using MALPlus.BBCode.SyntaxTree;

namespace MALPlus.BBCode
{
    public static class BBCode
    {
        static readonly BBCodeParser defaultParser = GetParser();

        /// <summary>
        /// Transforms the given BBCode into safe HTML with the default configuration from http://codekicker.de
        /// This method is thread safe.
        /// In order to use this library, we require a link to http://codekicker.de/ from you. Licensed unter the Creative Commons Attribution 3.0 Licence: http://creativecommons.org/licenses/by/3.0/.
        /// </summary>
        /// <param name="bbCode">A non-null string of valid BBCode.</param>
        /// <returns></returns>
        public static string ToHtml(string bbCode)
        {
            if (bbCode == null) throw new ArgumentNullException("bbCode");

            // [code] bodies are literal text on MAL: lift them out before
            // parsing so BBCode inside is not converted, then drop the
            // rendered codetext block back in (same markup MAL generates).
            var codeBlocks = new List<string>();
            bbCode = Regex.Replace(bbCode, @"\[code\](.*?)\[/code\]",
                match =>
                {
                    codeBlocks.Add(WebUtility.HtmlEncode(match.Groups[1].Value.Trim('\r', '\n')));
                    return CodePlaceholder(codeBlocks.Count - 1);
                },
                RegexOptions.Singleline | RegexOptions.IgnoreCase);

            // Attribute values stop at the first space in this parser, but
            // MAL spoiler titles can contain spaces ([spoiler=Signing Up]):
            // underscore them before parsing, the transformer restores them.
            bbCode = Regex.Replace(bbCode, @"\[spoiler=([^\]]+)\]",
                m => "[spoiler=" + m.Groups[1].Value.Replace(' ', '_') + "]",
                RegexOptions.IgnoreCase);

            var html = defaultParser.ToHtml(bbCode).Replace("\r\r", "<br><br>");

            for (var i = 0; i < codeBlocks.Count; i++)
            {
                html = html.Replace(CodePlaceholder(i),
                    $"<div class=\"codetext\"><button class=\"copycode\" title=\"Copy text\"></button><pre>{codeBlocks[i]}</pre></div>");
            }

            return html;
        }

        // Pure-ASCII placeholder: survives the parser's HtmlEncode of text
        // nodes verbatim (control-char markers did not, which broke [code]
        // nested inside [quote]/[spoiler]).
        private static string CodePlaceholder(int index) => $"MALPLUSCODEBLOCK{index}END";

        static readonly Regex SafeColorRegex = new Regex(
            @"^(?:#[0-9a-fA-F]{3,8}|[a-zA-Z]{3,20}|rgba?\([0-9.,%\s]+\))$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        static readonly Regex SafeSizeRegex = new Regex(
            @"^[0-9]{1,3}(?:\.[0-9]{1,2})?(?:px|%|em|rem|pt)?$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        static string SanitizeHref(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;
            var trimmed = value.Trim();
            if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
            {
                if (uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) ||
                    uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) ||
                    uri.Scheme.Equals("mailto", StringComparison.OrdinalIgnoreCase))
                    return uri.AbsoluteUri;
                return string.Empty;
            }
            if (trimmed.StartsWith("/", StringComparison.Ordinal) && !trimmed.StartsWith("//", StringComparison.Ordinal))
                return trimmed;
            return string.Empty;
        }

        static string SanitizeImgUrl(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;
            var trimmed = value.Trim();
            if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) &&
                (uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) ||
                 uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)))
                return uri.AbsoluteUri;
            return string.Empty;
        }

        static string SanitizeColor(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return "inherit";
            var trimmed = value.Trim();
            return SafeColorRegex.IsMatch(trimmed) ? trimmed : "inherit";
        }

        static string SanitizeSize(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return "inherit";
            var trimmed = value.Trim();
            return SafeSizeRegex.IsMatch(trimmed) ? trimmed : "inherit";
        }

        static BBCodeParser GetParser()
        {
            return new BBCodeParser(ErrorMode.ErrorFree, null, new[]
                {
                    new BBTag("b", "<b>", "</b>"),
                    new BBTag("i", "<span style=\"font-style:italic;\">", "</span>"),
                    new BBTag("u", "<span style=\"text-decoration:underline;\">", "</span>"),
                    new BBTag("s", "<span style=\"text-decoration:line-through;\">", "</span>"),
                    new BBTag("color", "<span style=\"color:${color} !important;\">", "</span>",
                        new BBAttribute("color", "", ctx => SanitizeColor(ctx.AttributeValue))),
                    new BBTag("size", "<span style=\"font-size:${size};\">", "</span>",
                        new BBAttribute("size", "", ctx => SanitizeSize(ctx.AttributeValue))),
                    new BBTag("img", "<img src=\"${content}\" />", "", false, true,
                        content => SanitizeImgUrl(content)),
                    // MAL quote markup: wrapper + optional "{author} said:" header
                    // (from [quote=Author message=123]) + quotetext body.
                    new BBTag("quote", "<div class=\"quote\">${quoteHeader}<div class=\"quotetext\">", "</div></div>",
                        new BBAttribute("quoteHeader", "", ctx => string.IsNullOrWhiteSpace(ctx.AttributeValue)
                            ? string.Empty
                            : $"<div class=\"quote_header\">{WebUtility.HtmlEncode(ctx.AttributeValue.Trim())} said:</div>",
                            HtmlEncodingMode.UnsafeDontEncode),
                        new BBAttribute("message", "message")),
                    new BBTag("list", "<ul>", "</ul>"),
                    new BBTag("*", "<li>", "</li>", true, false),
                    new BBTag("center", "<div align=\"center\">", "</div>"),
                    new BBTag("right", "<div align=\"right\">", "</div>"),
                    new BBTag("url", "<a href=\"${href}\">", "</a>",
                        new BBAttribute("href", "", ctx => SanitizeHref(ctx.AttributeValue)),
                        new BBAttribute("href", "href", ctx => SanitizeHref(ctx.AttributeValue))),
                    // MAL spoiler markup: show/hide buttons wired by inline
                    // onclick to the content span; title from [spoiler=Title],
                    // defaulting to "spoiler".
                    new BBTag("spoiler",
                        "<div class=\"spoiler\"><input type=\"button\" class=\"button show_button\" onClick=\"this.nextSibling.style.display='inline-block';this.style.display='none';\" data-showname=\"Show ${spoilerTitle}\" data-hidename=\"Hide ${spoilerTitle}\" value=\"Show ${spoilerTitle}\"><span class=\"spoiler_content\" style=\"display:none\"><input type=\"button\" class=\"button hide_button\" onClick=\"this.parentNode.style.display='none';this.parentNode.parentNode.childNodes[0].style.display='inline-block';\" value=\"Hide ${spoilerTitle}\"><br>",
                        "</span></div>",
                        new BBAttribute("spoilerTitle", "", ctx => string.IsNullOrWhiteSpace(ctx.AttributeValue)
                            ? "spoiler"
                            : ctx.AttributeValue.Trim().Replace('_', ' '))),
                });
        }

        public static readonly string InvalidBBCodeTextChars = @"[]\";

        /// <summary>
        /// Encodes an arbitrary string to be valid BBCode. Example: "[b]" => "\[b\]". The resulting string is safe against
        /// BBCode-Injection attacks.
        /// In order to use this library, we require a link to http://codekicker.de/ from you. Licensed unter the Creative Commons Attribution 3.0 Licence: http://creativecommons.org/licenses/by/3.0/.
        /// </summary>
        public static string EscapeText(string text)
        {
            if (text == null) throw new ArgumentNullException("text");

            int escapeCount = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '[' || text[i] == ']' || text[i] == '\\')
                    escapeCount++;
            }

            if (escapeCount == 0) return text;

            var output = new char[text.Length + escapeCount];
            int outputWritePos = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '[' || text[i] == ']' || text[i] == '\\')
                    output[outputWritePos++] = '\\';
                output[outputWritePos++] = text[i];
            }

            return new string(output);
        }

        /// <summary>
        /// Decodes a string of BBCode that only contains text (no tags). Example: "\[b\]" => "[b]". This is the reverse
        /// oepration of EscapeText.
        /// In order to use this library, we require a link to http://codekicker.de/ from you. Licensed unter the Creative Commons Attribution 3.0 Licence: http://creativecommons.org/licenses/by/3.0/.
        /// </summary>
        public static string UnescapeText(string text)
        {
            if (text == null) throw new ArgumentNullException("text");

            return text.Replace("\\[", "[").Replace("\\]", "]").Replace("\\\\", "\\");
        }

        public static SyntaxTreeNode ReplaceTextSpans(SyntaxTreeNode node, Func<string, IList<TextSpanReplaceInfo>> getTextSpansToReplace, Func<TagNode, bool> tagFilter)
        {
            if (node == null) throw new ArgumentNullException("node");
            if (getTextSpansToReplace == null) throw new ArgumentNullException("getTextSpansToReplace");

            if (node is TextNode)
            {
                var text = ((TextNode)node).Text;

                var replacements = getTextSpansToReplace(text);
                if (replacements == null || replacements.Count == 0)
                    return node;

                var replacementNodes = new List<SyntaxTreeNode>(replacements.Count * 2 + 1);
                var lastPos = 0;

                foreach (var r in replacements)
                {
                    if (r.Index < lastPos) throw new ArgumentException("the replacement text spans must be ordered by index and non-overlapping");
                    if (r.Index > text.Length - r.Length) throw new ArgumentException("every replacement text span must reference a range within the text node");

                    if (r.Index != lastPos)
                        replacementNodes.Add(new TextNode(text.Substring(lastPos, r.Index - lastPos)));

                    if (r.Replacement != null)
                        replacementNodes.Add(r.Replacement);

                    lastPos = r.Index + r.Length;
                }

                if (lastPos != text.Length)
                    replacementNodes.Add(new TextNode(text.Substring(lastPos)));

                return new SequenceNode(replacementNodes);
            }
            else
            {
                var fixedSubNodes = node.SubNodes.Select(n =>
                {
                    if (n is TagNode && (tagFilter != null && !tagFilter((TagNode)n))) return n; //skip filtered tags

                    var repl = ReplaceTextSpans(n, getTextSpansToReplace, tagFilter);
                    Debug.Assert(repl != null);
                    return repl;
                }).ToList();

                if (fixedSubNodes.SequenceEqual(node.SubNodes, ReferenceEqualityComparer<SyntaxTreeNode>.Instance)) return node;

                return node.SetSubNodes(fixedSubNodes);
            }
        }

        public static void VisitTextNodes(SyntaxTreeNode node, Action<string> visitText, Func<TagNode, bool> tagFilter)
        {
            if (node == null) throw new ArgumentNullException("node");
            if (visitText == null) throw new ArgumentNullException("visitText");

            if (node is TextNode)
            {
                visitText(((TextNode)node).Text);
            }
            else
            {
                if (node is TagNode && (tagFilter != null && !tagFilter((TagNode)node))) return; //skip filtered tags

                foreach (var subNode in node.SubNodes)
                    VisitTextNodes(subNode, visitText, tagFilter);
            }
        }

        class ReferenceEqualityComparer<T> : IEqualityComparer<T>
            where T : class
        {
            public static readonly ReferenceEqualityComparer<T> Instance = new ReferenceEqualityComparer<T>();

            public bool Equals(T x, T y)
            {
                return object.ReferenceEquals(x, y);
            }

            public int GetHashCode(T obj)
            {
                return obj == null ? 0 : obj.GetHashCode();
            }
        }
    }

    public class TextSpanReplaceInfo
    {
        public TextSpanReplaceInfo(int index, int length, SyntaxTreeNode replacement)
        {
            if (index < 0) throw new ArgumentOutOfRangeException("index");
            if (length < 0) throw new ArgumentOutOfRangeException("index");

            Index = index;
            Length = length;
            Replacement = replacement;
        }

        public int Index { get; private set; }
        public int Length { get; private set; }
        public SyntaxTreeNode Replacement { get; private set; }
    }
}
