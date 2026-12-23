using Ganss.Xss;

namespace Ligare.Core.Services;

public sealed class HtmlSanitizerService
{
    private readonly object _syncRoot = new();
    private readonly HtmlSanitizer _sanitizer = CreateSanitizer();

    public string Sanitize(string bodyHtml)
    {
        lock (_syncRoot)
        {
            return _sanitizer.Sanitize(bodyHtml);
        }
    }

    public string? SanitizeTaskBody(string? body, string? bodyFormatCode)
    {
        if (body is null)
        {
            return null;
        }

        if (string.Equals(bodyFormatCode, "MARKDOWN", StringComparison.OrdinalIgnoreCase))
        {
            return body;
        }

        return Sanitize(body);
    }

    private static HtmlSanitizer CreateSanitizer()
    {
        var sanitizer = new HtmlSanitizer();

        sanitizer.AllowedTags.Clear();
        foreach (var tag in new[]
        {
            "p", "br", "strong", "b", "em", "i", "u", "s", "del", "sup", "sub", "hr",
            "blockquote", "pre", "code", "h1", "h2", "h3", "h4", "h5", "h6", "ul", "ol",
            "li", "a", "img", "table", "thead", "tbody", "tr", "th", "td", "colgroup",
            "col", "span", "div"
        })
        {
            sanitizer.AllowedTags.Add(tag);
        }

        sanitizer.AllowedAttributes.Clear();
        foreach (var attribute in new[]
        {
            "href", "target", "rel", "src", "alt", "title", "width", "height",
            "colspan", "rowspan", "style"
        })
        {
            sanitizer.AllowedAttributes.Add(attribute);
        }

        sanitizer.AllowedCssProperties.Clear();
        foreach (var property in new[]
        {
            "text-align", "font-weight", "font-style", "text-decoration", "width", "height",
            "max-width", "border-collapse", "border", "padding", "vertical-align"
        })
        {
            sanitizer.AllowedCssProperties.Add(property);
        }

        sanitizer.AllowedSchemes.Clear();
        foreach (var scheme in new[] { "http", "https", "mailto", "app" })
        {
            sanitizer.AllowedSchemes.Add(scheme);
        }

        sanitizer.FilterUrl += (_, args) =>
        {
            if (args.SanitizedUrl is not { } url)
            {
                return;
            }

            var isImage = string.Equals(args.Tag?.TagName, "IMG", StringComparison.OrdinalIgnoreCase);
            const string legacyPrefix = "app://image/";
            if (isImage && url.StartsWith(legacyPrefix, StringComparison.OrdinalIgnoreCase))
            {
                url = "/api/images/" + url[legacyPrefix.Length..];
            }

            args.SanitizedUrl = isImage ? (IsWebImage(url) ? url : null)
                : url.StartsWith("app:", StringComparison.OrdinalIgnoreCase) ? null : url;
        };

        return sanitizer;
    }

    private static bool IsWebImage(string url)
    {
        const string prefix = "/api/images/";
        return url.StartsWith(prefix, StringComparison.Ordinal)
            && url.Length > prefix.Length
            && url.AsSpan(prefix.Length).IndexOfAnyExceptInRange('0', '9') < 0;
    }
}
