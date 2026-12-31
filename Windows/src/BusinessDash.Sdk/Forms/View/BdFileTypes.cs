using System.Globalization;

namespace BusinessDash.Forms;

/// <summary>File types by extension: Windows picks files by extension, and BD's rules name MIME types.</summary>
internal static class BdFileTypes
{
    private static readonly (string Extension, string Mime)[] Known =
    [
        (".jpg", "image/jpeg"), (".jpeg", "image/jpeg"), (".png", "image/png"), (".gif", "image/gif"), (".webp", "image/webp"),
        (".heic", "image/heic"), (".heif", "image/heif"), (".avif", "image/avif"), (".bmp", "image/bmp"), (".svg", "image/svg+xml"),
        (".tif", "image/tiff"), (".tiff", "image/tiff"), (".ico", "image/x-icon"),
        (".mp4", "video/mp4"), (".m4v", "video/mp4"), (".mov", "video/quicktime"), (".webm", "video/webm"), (".avi", "video/x-msvideo"), (".mkv", "video/x-matroska"), (".wmv", "video/x-ms-wmv"),
        (".mp3", "audio/mpeg"), (".wav", "audio/wav"), (".m4a", "audio/mp4"), (".aac", "audio/aac"), (".ogg", "audio/ogg"), (".flac", "audio/flac"),
        (".pdf", "application/pdf"), (".txt", "text/plain"), (".md", "text/markdown"), (".csv", "text/csv"), (".rtf", "application/rtf"),
        (".html", "text/html"), (".htm", "text/html"), (".xml", "application/xml"), (".json", "application/json"),
        (".doc", "application/msword"), (".docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document"),
        (".xls", "application/vnd.ms-excel"), (".xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"),
        (".ppt", "application/vnd.ms-powerpoint"), (".pptx", "application/vnd.openxmlformats-officedocument.presentationml.presentation"),
        (".odt", "application/vnd.oasis.opendocument.text"), (".ods", "application/vnd.oasis.opendocument.spreadsheet"),
        (".zip", "application/zip"), (".7z", "application/x-7z-compressed"), (".gz", "application/gzip"),
    ];

    internal static string Mime(string name)
    {
        var extension = Path.GetExtension(name);
        return Known.FirstOrDefault(type => type.Extension.Equals(extension, StringComparison.OrdinalIgnoreCase)).Mime
            ?? "application/octet-stream";
    }

    /// <summary>
    /// The extensions the author's types allow, for the file dialog. Null when
    /// anything goes, or when a type here has no extension we know: better a
    /// dialog that shows too much than one that hides the right file.
    /// </summary>
    internal static IReadOnlyList<string>? Extensions(IReadOnlyList<string>? allowed)
    {
        if (allowed is not { Count: > 0 }) return null;
        var extensions = new List<string>();
        foreach (var entry in BdFormRules.ExpandAllowedTypes(allowed).Select(entry => entry.Trim().ToLowerInvariant()))
        {
            if (entry.Length == 0) continue;
            var found = entry[0] == '.' ? [entry]
                : Known.Where(type => entry.EndsWith("/*", StringComparison.Ordinal)
                    ? type.Mime.StartsWith(entry[..^1], StringComparison.Ordinal)
                    : type.Mime == entry).Select(type => type.Extension).ToList();
            if (found.Count == 0) return null;
            extensions.AddRange(found);
        }

        return extensions.Count == 0 ? null : extensions.Distinct().ToList();
    }

    /// <summary>The file dialog's filter: <c>Accepted files|*.pdf;*.png</c>.</summary>
    internal static string DialogFilter(IReadOnlyList<string>? allowed) => Extensions(allowed) is { } extensions
        ? $"Accepted files|{string.Join(';', extensions.Select(extension => "*" + extension))}|All files|*.*"
        : "All files|*.*";

    internal static string SizeText(double bytes) => bytes switch
    {
        < 1000 => string.Create(CultureInfo.CurrentCulture, $"{bytes:0} B"),
        < 1_000_000 => string.Create(CultureInfo.CurrentCulture, $"{bytes / 1000:0} KB"),
        < 1_000_000_000 => string.Create(CultureInfo.CurrentCulture, $"{bytes / 1_000_000:0.#} MB"),
        _ => string.Create(CultureInfo.CurrentCulture, $"{bytes / 1_000_000_000:0.#} GB"),
    };
}
