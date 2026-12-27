using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using HtmlAgilityPack;
using MALPlus.Models.Enums;
using MALPlus.Models.Models;
using MALPlus.Models.Models.Forums;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Forums.Items;
using System.Text.Json;

namespace MALPlus.XShared.Comm.MagicalRawQueries.Forums
{
    public static partial class ForumTopicQueries
    {
        public static string BuildTopicPresentationHtml(ForumTopicData data)
        {
            var builder = new StringBuilder();
            builder.Append("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><base href=\"https://myanimelist.net/\"><style>");
            builder.Append(BuildTopicPresentationCss());
            builder.Append("</style></head><body>");
            if (!string.IsNullOrWhiteSpace(data?.Title))
            {
                builder.Append("<header class=\"topic-header\"><h1 class=\"topic-title\">");
                builder.Append(WebUtility.HtmlEncode(data.Title));
                builder.Append("</h1></header>");
            }
            if (data?.Poll != null && data.CurrentPage == 1)
            {
                builder.Append(BuildPollHtml(data.Poll, data.Id, data.ShowPollResults));
            }
            if (data?.Messages != null)
            {
                foreach (var message in data.Messages)
                {
                    if (message == null)
                        continue;
                    builder.Append("<article class=\"message\" data-id=\"");
                    builder.Append(WebUtility.HtmlEncode(NormalizeMessageId(message.Id) ?? string.Empty));
builder.Append("\"><header class=\"message-header\">");
var avatarUrl = WebUtility.HtmlEncode(message.Poster?.MalUser?.ImgUrl ?? string.Empty);
if (!string.IsNullOrWhiteSpace(avatarUrl))
{
    builder.Append("<img class=\"avatar\" src=\"");
    builder.Append(avatarUrl);
    builder.Append("\" alt=\"\" />");
}
builder.Append("<span class=\"author-name\">");
builder.Append(WebUtility.HtmlEncode(message.Poster?.MalUser?.Name ?? "Unknown"));
builder.Append("</span>");
builder.Append("<a class=\"quote-action\" href=\"malplusquote:");
builder.Append(WebUtility.UrlEncode(message.Id ?? string.Empty));
builder.Append("?user=");
builder.Append(WebUtility.UrlEncode(message.Poster?.MalUser?.Name ?? "Unknown"));
builder.Append("\">Quote</a></header>");
                    var messageNumber = NormalizeMessageNumber(message.MessageNumber);
                    if (!string.IsNullOrWhiteSpace(messageNumber))
                    {
                        builder.Append("<p class=\"message-meta\">#");
                        builder.Append(WebUtility.HtmlEncode(messageNumber));
                    builder.Append(" &middot; ");
                        builder.Append(WebUtility.HtmlEncode(message.CreateDate ?? string.Empty));
                        builder.Append("</p>");
                    }
                    if (!string.IsNullOrWhiteSpace(message.EditDate))
                    {
                        builder.Append("<p class=\"message-meta\">");
                        builder.Append(WebUtility.HtmlEncode(message.EditDate));
                        builder.Append("</p>");
                    }
                    builder.Append("<section class=\"message-content\">");
                    builder.Append(SanitizePresentationHtml(message.HtmlContent));
                    builder.Append("</section></article>");
                }


            }
            builder.Append("</body></html>");
            return builder.ToString();
        }


        /// <summary>
        ///     A single posted-message preview: the exact topic stylesheet and
        ///     message-card markup, so the preview is what the post will look
        ///     like in the topic view instead of a plainer approximation.
        /// </summary>
        public static string BuildPostPreviewHtml(string fragmentHtml, string authorName,
            string authorAvatarUrl, int messageNumber)
        {
            var builder = new StringBuilder();
            builder.Append("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><base href=\"https://myanimelist.net/\"><style>");
            builder.Append(BuildTopicPresentationCss());
            builder.Append("body{padding:0;}.message{margin:0;}</style></head><body>");
            builder.Append("<article class=\"message\">");
            // Simulated message header, mirroring the topic markup above
            // (minus the Quote action, which has nothing to act on here).
            builder.Append("<header class=\"message-header\">");
            var avatarUrl = WebUtility.HtmlEncode(authorAvatarUrl ?? string.Empty);
            if (!string.IsNullOrWhiteSpace(avatarUrl))
            {
                builder.Append("<img class=\"avatar\" src=\"");
                builder.Append(avatarUrl);
                builder.Append("\" alt=\"\" />");
            }
            builder.Append("<span class=\"author-name\">");
            builder.Append(WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(authorName) ? "You" : authorName));
            builder.Append("</span></header>");
            builder.Append("<p class=\"message-meta\">#");
            builder.Append(WebUtility.HtmlEncode(messageNumber.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            builder.Append(" &middot; ");
            builder.Append(WebUtility.HtmlEncode(DateTime.Now.ToString("MMM d, yyyy h:mm tt", System.Globalization.CultureInfo.GetCultureInfo("en-US"))));
            builder.Append("</p>");
            builder.Append("<section class=\"message-content\">");
            builder.Append(fragmentHtml ?? string.Empty);
            builder.Append("</section></article></body></html>");
            return builder.ToString();
        }

        private static string BuildTopicPresentationCss()
        {
            var isAmoled = Utils.Settings.DarkThemeAmoled;
            var accentColor = CssManagerBase.ThemeAccentHex;
            var bodyBg = CssManagerBase.ThemeBackgroundHex;
            var messageBg = CssManagerBase.ThemeSheetHex;
            var borderColor = CssManagerBase.ThemeBorderHex;
            var blockquoteBg = isAmoled ? "#161616" : messageBg;
            var chipBg = isAmoled ? "#161616" : messageBg;
            var textColor = CssManagerBase.ThemeTextHex;
            var bodyTextColor = CssManagerBase.ThemeBodyTextHex;
            var secondaryColor = CssManagerBase.ThemeSecondaryHex;

            var builder = new StringBuilder();
            builder.Append($"html,body{{margin:0;padding:0;background:{bodyBg};color:{bodyTextColor};}}body{{font-family:Inter,Arial,sans-serif;font-size:15px;line-height:1.5;word-wrap:break-word;padding:14px 12px 32px;}}.topic-header{{margin:0 0 12px;padding:4px 2px;}}.topic-title{{font-size:18px;font-weight:700;color:{textColor};line-height:1.35;margin:0;}}.message{{background:{messageBg};border:1px solid {borderColor};border-radius:10px;margin:0 0 14px;padding:12px;}}.message-header{{display:flex;align-items:center;gap:8px;margin-bottom:4px;}}.avatar{{flex:0 0 32px;width:32px;height:32px;border-radius:50%;border:1px solid {borderColor};object-fit:cover;background:{messageBg};}}.author-name{{color:{textColor};font-weight:600;}}.message-meta{{color:{secondaryColor};font-size:12px;font-weight:400;margin-top:2px;}}.message-content{{overflow-wrap:anywhere;}}.message-content p{{margin:0 0 8px;}}.message-content p:last-child{{margin-bottom:0;}}.message-content blockquote{{border-left:3px solid {accentColor};background:{blockquoteBg};color:{bodyTextColor};margin:10px 0;padding:8px 12px;border-radius:0 8px 8px 0;}}.message-content .reply-target{{display:block;color:{accentColor} !important;font-weight:600;font-size:13px;margin:0 0 4px;}}.message-content .reply-target *{{color:{accentColor} !important;font-weight:600;}}.message-content .replied-body{{display:block;color:{bodyTextColor};margin:4px 0 0;}}.message-content a{{color:{accentColor};}}.message-content img{{max-width:100%;height:auto;border-radius:6px;}}.message-content pre,.message-content code{{font-family:monospace;white-space:pre-wrap;}}");
            // Post bodies arrive from MAL without a stylesheet, so headings, lists
            // and tables fell back to browser defaults and the opening post rendered
            // in giant type. Pin them to the body size.
            builder.Append($".message-content h1,.message-content h2,.message-content h3,.message-content h4,.message-content h5,.message-content h6{{font-size:15px;font-weight:600;color:{textColor};margin:0 0 8px;}}.message-content ul,.message-content ol{{margin:0 0 8px;padding-left:20px;}}.message-content li{{margin:0 0 4px;}}.message-content table{{border-collapse:collapse;width:100%;margin:0 0 8px;}}.message-content td,.message-content th{{border:1px solid {borderColor};padding:6px 8px;text-align:left;vertical-align:top;}}.message-content hr{{border:0;border-top:1px solid {borderColor};margin:10px 0;}}.message-content small{{font-size:12px;}}.message-content .quote{{margin:10px 0;}}.message-content .quote_header{{font-weight:600;color:{textColor};margin-bottom:4px;}}.message-content .codetext{{background:{blockquoteBg};border:1px solid {borderColor};border-radius:8px;margin:10px 0;padding:10px 12px;overflow-x:auto;}}.message-content .codetext pre{{font-family:monospace;white-space:pre-wrap;margin:0;font-size:13px;}}.message-content .codetext .copycode{{display:none;}}");
            // Post bodies keep MAL's own inline colours (black on a dark sheet is
            // invisible), so the palette is forced back on every descendant.
            builder.Append($".message-content *{{color:{bodyTextColor} !important;}}.message-content a{{color:{accentColor} !important;}}.message-content h1,.message-content h2,.message-content h3,.message-content h4,.message-content h5,.message-content h6{{color:{textColor} !important;}}.message-content blockquote,.message-content blockquote *{{color:{bodyTextColor} !important;}}.message-actions{{margin:6px 0;}}.quote-action{{margin-left:auto;display:inline-block;padding:4px 10px;background:{chipBg};border:1px solid {borderColor};border-radius:8px;color:{accentColor};text-decoration:none;font-size:12px;}}.message-content .quotetext{{border-left:3px solid {accentColor};background:{blockquoteBg};margin:10px 0;padding:8px 12px;border-radius:0 8px 8px 0;}}.message-content .spoiler{{margin:10px 0;}}.message-content .spoiler input[type=button]{{background:{chipBg};border:1px solid {borderColor};border-radius:8px;color:{secondaryColor};padding:6px 12px;font-size:12px;font-family:inherit;cursor:pointer;}}.message-content .spoiler_content{{padding-top:8px;}}");
            builder.Append($".topic-poll{{background:{messageBg};border:1px solid {borderColor};border-radius:12px;padding:14px 16px;margin:0 0 16px;}}.topic-poll-header{{display:flex;align-items:center;gap:8px;margin-bottom:12px;}}.topic-poll-icon{{font-size:16px;}}.topic-poll-question{{font-size:16px;font-weight:700;color:{textColor} !important;margin:0;line-height:1.35;}}.topic-poll-options{{display:flex;flex-direction:column;gap:8px;}}.topic-poll-btn{{display:block;background:{chipBg};border:1px solid {accentColor};border-radius:8px;color:{accentColor} !important;padding:10px 14px;font-weight:600;font-size:14px;text-decoration:none;text-align:center;}}.topic-poll-btn:active{{background:{accentColor};color:{textColor} !important;}}.topic-poll-results{{display:flex;flex-direction:column;gap:10px;}}.topic-poll-row{{display:flex;flex-direction:column;gap:4px;}}.topic-poll-choice{{font-size:13px;font-weight:600;color:{bodyTextColor} !important;}}.topic-poll-bar-container{{height:10px;background:{blockquoteBg};border-radius:5px;overflow:hidden;width:100%;}}.topic-poll-bar-fill{{height:100%;background:{accentColor};border-radius:5px;min-width:0;}}.topic-poll-meta{{display:flex;justify-content:flex-end;gap:6px;font-size:12px;color:{secondaryColor} !important;}}.topic-poll-footer{{display:flex;justify-content:space-between;align-items:center;margin-top:10px;padding-top:10px;border-top:1px solid {borderColor};}}.topic-poll-total{{font-size:12px;color:{secondaryColor} !important;}}.topic-poll-toggle-btn{{display:inline-block;padding:5px 12px;background:{chipBg};border:1px solid {borderColor};border-radius:6px;color:{accentColor} !important;text-decoration:none;font-size:12px;font-weight:600;}}");

            return builder.ToString();
        }

        private static string BuildPollHtml(ForumTopicPollData poll, string topicId, bool showResults)
        {
            if (poll == null)
                return string.Empty;

            var sb = new StringBuilder();
            sb.Append("<section class=\"topic-poll\">");
            sb.Append("<div class=\"topic-poll-header\">");
            sb.Append("<span class=\"topic-poll-icon\">📊</span>");
            sb.Append("<h2 class=\"topic-poll-question\">").Append(WebUtility.HtmlEncode(poll.Question ?? "Poll")).Append("</h2>");
            sb.Append("</div>");

            var isClosed = poll.Closed;
            var totalVotes = poll.TotalVotes;

            if (showResults || isClosed)
            {
                sb.Append("<div class=\"topic-poll-results\">");
                foreach (var opt in poll.Options ?? Enumerable.Empty<ForumTopicPollOption>())
                {
                    var pct = totalVotes > 0 ? (double)opt.Votes * 100.0 / totalVotes : 0.0;
                    var pctInt = (int)Math.Round(pct);
                    sb.Append("<div class=\"topic-poll-row\">");
                    sb.Append("<div class=\"topic-poll-choice\">").Append(WebUtility.HtmlEncode(opt.Text ?? string.Empty)).Append("</div>");
                    sb.Append("<div class=\"topic-poll-bar-container\"><div class=\"topic-poll-bar-fill\" style=\"width:").Append(pctInt).Append("%;\"></div></div>");
                    sb.Append("<div class=\"topic-poll-meta\">");
                    sb.Append("<span class=\"topic-poll-pct\">").Append(pct.ToString("0.0")).Append("%</span>");
                    sb.Append("<span class=\"topic-poll-count\">(").Append(opt.Votes).Append(")</span>");
                    sb.Append("</div>");
                    sb.Append("</div>");
                }
                sb.Append("<div class=\"topic-poll-footer\">");
                sb.Append("<span class=\"topic-poll-total\">").Append(totalVotes).Append(totalVotes == 1 ? " vote" : " votes");
                if (isClosed) sb.Append(" &middot; Closed");
                sb.Append("</span>");
                if (!isClosed)
                {
                    sb.Append("<a class=\"topic-poll-toggle-btn\" href=\"malpluspoll:").Append(WebUtility.UrlEncode(topicId)).Append("\">Vote</a>");
                }
                sb.Append("</div>");
                sb.Append("</div>");
            }
            else
            {
                sb.Append("<div class=\"topic-poll-options\">");
                foreach (var opt in poll.Options ?? Enumerable.Empty<ForumTopicPollOption>())
                {
                    sb.Append("<a class=\"topic-poll-btn\" href=\"malplusvote:").Append(WebUtility.UrlEncode(topicId))
                      .Append("?option=").Append(opt.Id).Append("\">")
                      .Append(WebUtility.HtmlEncode(opt.Text ?? string.Empty))
                      .Append("</a>");
                }
                sb.Append("<div class=\"topic-poll-footer\">");
                sb.Append("<span class=\"topic-poll-total\">").Append(totalVotes).Append(totalVotes == 1 ? " vote" : " votes").Append("</span>");
                sb.Append("<a class=\"topic-poll-toggle-btn\" href=\"malplusresults:").Append(WebUtility.UrlEncode(topicId)).Append("\">View results</a>");
                sb.Append("</div>");
                sb.Append("</div>");
            }

            sb.Append("</section>");
            return sb.ToString();
        }

        public static string SanitizePresentationHtml(string html)
        {
            if (string.IsNullOrWhiteSpace(html))
                return string.Empty;

            try
            {
                if (html.IndexOf("[quote", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    try
                    {
                        html = Regex.Replace(html, @"\[quote(?:=([^\]]+))?\]([\s\S]*?)\[/quote\]", m =>
                        {
                            var user = m.Groups[1].Value?.Trim();
                            var body = m.Groups[2].Value;
                            if (!string.IsNullOrWhiteSpace(user))
                            {
                                var sep = user.IndexOf("message=", StringComparison.OrdinalIgnoreCase);
                                if (sep >= 0) user = user.Substring(0, sep).Trim();
                                return $"<blockquote><div class=\"reply-target\"><strong>{WebUtility.HtmlEncode(user)} said:</strong></div>{body}</blockquote>";
                            }
                            return $"<blockquote>{body}</blockquote>";
                        }, RegexOptions.IgnoreCase);
                    }
                    catch { }
                }

                var document = new HtmlDocument();
                document.LoadHtml(html);
                var root = document.DocumentNode.SelectSingleNode("//body") ?? document.DocumentNode;
                var builder = new StringBuilder();
                foreach (var child in root.ChildNodes)
                    AppendPresentationNode(child, builder);
                return builder.ToString().Trim();
            }
            catch (Exception)
            {
                return WebUtility.HtmlEncode(html);
            }
        }

        private static void AppendPresentationNode(HtmlNode node, StringBuilder builder)
        {
            if (node == null)
                return;
            if (node.NodeType == HtmlNodeType.Text)
            {
                AppendPresentationText(WebUtility.HtmlDecode(node.InnerText), builder);
                return;
            }
            if (node.NodeType != HtmlNodeType.Element)
                return;

            var name = node.Name.ToLowerInvariant();
            if (IsIgnoredPresentationNode(node, name))
                return;
            if (name == "br")
            {
                builder.Append("<br />");
                return;
            }
            if (name == "img")
            {
                AppendPresentationImage(node, builder);
                return;
            }
            if (name == "hr")
            {
                builder.Append("<hr />");
                return;
            }
            if (name == "a")
            {
                var href = GetSafePresentationUrl(GetAttributeValue(node, "href"));
                if (href == null)
                {
                    foreach (var child in node.ChildNodes)
                        AppendPresentationNode(child, builder);
                    return;
                }
                builder.Append("<a href=\"");
                builder.Append(WebUtility.HtmlEncode(href));
                builder.Append("\" target=\"_blank\" rel=\"nofollow noopener noreferrer\">");
                foreach (var child in node.ChildNodes)
                    AppendPresentationNode(child, builder);
                builder.Append("</a>");
                return;
            }

            var outputTag = name switch
            {
                "b" or "strong" or "i" or "em" or "u" or "s" or "strike" or "p" or "blockquote" or
                "code" or "pre" or "ul" or "ol" or "li" or "dl" or "dt" or "dd" or "q" or "cite" or
                "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "small" or "mark" or "span" => name,
                "font" => "span",
                _ => null
            };
            string outputClass = null;

            if (name == "div")
            {
                if (HasClass(node, "quotetext") || HasClass(node, "replied") || HasClass(node, "replied-container"))
                {
                    if (HasClass(node, "replied-container") && node.ParentNode != null && HasClass(node.ParentNode, "replied"))
                    {
                        outputTag = null;
                    }
                    else
                    {
                        outputTag = "blockquote";
                    }
                }
                else if (HasClass(node, "target") || HasClass(node, "js-replyto-target"))
                {
                    if (HasClass(node, "js-replyto-target") && node.ParentNode != null && HasClass(node.ParentNode, "target"))
                    {
                        outputTag = "strong";
                    }
                    else
                    {
                        outputTag = "div";
                        outputClass = "reply-target";
                    }
                }
                else if (HasClass(node, "replied-body"))
                {
                    outputTag = "div";
                    outputClass = "replied-body";
                }
                else if (HasClass(node, "codetext"))
                {
                    // Preserve the code box (also when nested inside a quote,
                    // where dropping the wrapper left bare <pre> text).
                    outputTag = "div";
                    outputClass = "codetext";
                }
            }

            if (outputTag != null)
            {
                builder.Append('<').Append(outputTag);
                if (!string.IsNullOrEmpty(outputClass))
                    builder.Append(" class=\"").Append(outputClass).Append('"');
                builder.Append('>');
            }
            foreach (var child in node.ChildNodes)
                AppendPresentationNode(child, builder);
            if (outputTag != null)
                builder.Append("</").Append(outputTag).Append('>');
        }

        private static void AppendPresentationText(string text, StringBuilder builder)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                if (!string.IsNullOrEmpty(text) && text.IndexOf('\n') < 0 && text.IndexOf('\r') < 0)
                    builder.Append(' ');
                return;
            }
            var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
            builder.Append(WebUtility.HtmlEncode(normalized).Replace("\n", "<br />"));
        }

        private static void AppendPresentationImage(HtmlNode node, StringBuilder builder)
        {
            var source = GetSafePresentationUrl(GetAttributeValue(node, "data-src") ?? GetAttributeValue(node, "src"));
            if (source == null)
                return;
            builder.Append("<img src=\"");
            builder.Append(WebUtility.HtmlEncode(source));
            builder.Append("\" loading=\"eager\" alt=\"");
            builder.Append(WebUtility.HtmlEncode(GetAttributeValue(node, "alt") ?? string.Empty));
            builder.Append("\" />");
        }

        private static bool IsIgnoredPresentationNode(HtmlNode node, string name)
        {
            if (name == "script" || name == "style" || name == "noscript" || name == "iframe" ||
                name == "object" || name == "embed" || name == "form" || name == "input" ||
                name == "button" || name == "select" || name == "textarea")
                return true;
            if (HasClass(node, "js-replyto-view"))
                return true;
            var classes = (GetAttributeValue(node, "class") ?? string.Empty)
                .Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            return classes.Any(value => value.Equals("postActions", StringComparison.OrdinalIgnoreCase) ||
                                        value.Equals("sig", StringComparison.OrdinalIgnoreCase) ||
                                        value.Equals("sig-container", StringComparison.OrdinalIgnoreCase) ||
                                        value.Equals("signature", StringComparison.OrdinalIgnoreCase) ||
                                        value.StartsWith("sig-", StringComparison.OrdinalIgnoreCase));
        }

        private static string GetSafePresentationUrl(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;
            var url = WebUtility.HtmlDecode(value).Trim();
            if (url.StartsWith("//", StringComparison.Ordinal))
                return "https:" + url;
            if (Uri.TryCreate(url, UriKind.Absolute, out var absolute))
            {
                if (absolute.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
                    absolute.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
                    absolute.Scheme.Equals(Uri.UriSchemeMailto, StringComparison.OrdinalIgnoreCase))
                    return absolute.AbsoluteUri;
                return null;
            }
            if (url.StartsWith("/", StringComparison.Ordinal) || url.StartsWith("#", StringComparison.Ordinal) ||
                url.StartsWith("?", StringComparison.Ordinal))
                return url;
            if (url.IndexOf(':') < 0)
                return url;
            return null;
        }

        private static string GetAttributeValue(HtmlNode node, string name)
        {
            return node?.Attributes != null && node.Attributes.Contains(name) ? node.Attributes[name].Value : null;
        }

        private static bool HasClass(HtmlNode node, string className)
        {
            var classes = (GetAttributeValue(node, "class") ?? string.Empty)
                .Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (className.IndexOf(' ') >= 0)
                return string.Join(" ", classes).IndexOf(className, StringComparison.OrdinalIgnoreCase) >= 0;
            return classes.Any(value => value.Equals(className, StringComparison.OrdinalIgnoreCase));
        }

        private static string NormalizeMessageId(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;
            var match = Regex.Match(WebUtility.HtmlDecode(value), @"(?:forumMsg|msg)?([0-9]+)", RegexOptions.IgnoreCase);
            return match.Success ? match.Groups[1].Value : null;
        }

        private static string NormalizeMessageNumber(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;
            var match = Regex.Match(WebUtility.HtmlDecode(value), @"\d+");
            return match.Success ? match.Value : null;
        }
    }
}
