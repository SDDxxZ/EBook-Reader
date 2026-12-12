using System.Text;
using System.Xml;
using System.Xml.Linq;
using BookReader.Core.Models;

namespace BookReader.Core.Parsing;

public static class Fb2Parser
{
    private const int MaxImageBytes = 10 * 1024 * 1024;
    private const int MaxDocumentBytes = 128 * 1024 * 1024;

    static Fb2Parser() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static async Task<Book> ParseAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        try
        {
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int bytesRead;
            while ((bytesRead = await stream.ReadAsync(chunk, cancellationToken)) > 0)
            {
                if (buffer.Length + bytesRead > MaxDocumentBytes)
                    throw new BookParseException("Файл FB2 слишком велик для обработки (максимум 128 МБ).");
                await buffer.WriteAsync(chunk.AsMemory(0, bytesRead), cancellationToken);
            }
            buffer.Position = 0;
            using var reader = XmlReader.Create(buffer, new XmlReaderSettings
            {
                Async = true,
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 30 * 1024 * 1024,
                IgnoreComments = true
            });
            var document = await XDocument.LoadAsync(reader, LoadOptions.None, cancellationToken);
            var description = document.Root?.Elements().FirstOrDefault(element => element.Name.LocalName == "description");
            var titleInfo = description?.Elements().FirstOrDefault(element => element.Name.LocalName == "title-info");
            var title = titleInfo?.Elements().FirstOrDefault(element => element.Name.LocalName == "book-title")?.Value?.Trim();
            var author = GetAuthor(titleInfo?.Elements().FirstOrDefault(element => element.Name.LocalName == "author"));
            var metadata = new Metadata(
                title,
                author,
                titleInfo?.Elements().FirstOrDefault(element => element.Name.LocalName == "lang")?.Value,
                description?.Elements().FirstOrDefault(element => element.Name.LocalName == "publish-info")?.Elements().FirstOrDefault(element => element.Name.LocalName == "publisher")?.Value,
                titleInfo?.Elements().FirstOrDefault(element => element.Name.LocalName == "annotation")?.Value?.Trim(),
                description?.Descendants().FirstOrDefault(element => element.Name.LocalName == "book-id")?.Value);

            var binaryImages = document.Root?.Elements().Where(element => element.Name.LocalName == "binary")
                .ToDictionary(element => (string?)element.Attribute("id") ?? string.Empty, element => element, StringComparer.Ordinal)
                ?? new Dictionary<string, XElement>();
            var coverHref = titleInfo?.Descendants().FirstOrDefault(element => element.Name.LocalName == "coverpage")?
                .Descendants().FirstOrDefault(element => element.Name.LocalName == "image")?.Attribute(XName.Get("href", "http://www.w3.org/1999/xlink"))?.Value;
            var coverDataUrl = coverHref is not null && binaryImages.TryGetValue(coverHref.TrimStart('#'), out var coverBinary)
                ? DecodeImage(coverBinary)
                : null;

            var chapters = new List<Chapter>();
            var toc = new List<TocItem>();
            var bodies = document.Root?.Elements().Where(element => element.Name.LocalName == "body").ToList() ?? [];
            foreach (var body in bodies)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var isNotes = (string?)body.Attribute("name") == "notes";
                AddSections(body, isNotes ? "Примечания" : null, chapters, toc, binaryImages);
            }
            if (chapters.Count == 0)
            {
                var body = bodies.FirstOrDefault();
                if (body is not null)
                    chapters.Add(new Chapter("chapter-1", title ?? "Текст", SafeHtml.ConvertNodes(body.Nodes(), image => ResolveImage(image, binaryImages))));
            }
            if (chapters.Count == 0)
                throw new BookParseException("В FB2 не найден текст книги.");

            return new Book(Guid.NewGuid().ToString("N"), string.Empty, BookFormat.Fb2,
                string.IsNullOrWhiteSpace(title) ? "Без названия" : title,
                string.IsNullOrWhiteSpace(author) ? "Неизвестный автор" : author,
                coverDataUrl, metadata, chapters, toc);
        }
        catch (BookParseException)
        {
            throw;
        }
        catch (Exception exception) when (exception is XmlException or IOException or ArgumentException or FormatException)
        {
            throw new BookParseException("Не удалось прочитать FB2. Проверьте, что файл не повреждён и его кодировка поддерживается.", exception);
        }
    }

    private static void AddSections(XElement parent, string? sectionPrefix, List<Chapter> chapters,
        List<TocItem> toc, Dictionary<string, XElement> binaryImages)
    {
        foreach (var section in parent.Elements().Where(element => element.Name.LocalName == "section"))
        {
            var title = section.Elements().FirstOrDefault(element => element.Name.LocalName == "title")?.Value?.Trim();
            var chapterTitle = string.IsNullOrWhiteSpace(title) ? $"{sectionPrefix ?? "Глава"} {chapters.Count + 1}" :
                sectionPrefix is null ? title : $"{sectionPrefix}: {title}";
            var index = chapters.Count;
            var content = SafeHtml.ConvertNodes(section.Nodes().Where(node =>
                node is not XElement child || child.Name.LocalName != "section"),
                image => ResolveImage(image, binaryImages));
            chapters.Add(new Chapter($"chapter-{index + 1}", chapterTitle, content));
            var children = new List<TocItem>();
            AddSections(section, chapterTitle, chapters, children, binaryImages);
            toc.Add(new TocItem($"toc-{index}", chapterTitle, index, children));
        }
    }

    private static string? ResolveImage(XElement image, Dictionary<string, XElement> images)
    {
        var href = (string?)image.Attribute(XName.Get("href", "http://www.w3.org/1999/xlink"));
        return href is not null && images.TryGetValue(href.TrimStart('#'), out var binary) ? DecodeImage(binary) : null;
    }

    private static string? DecodeImage(XElement binary)
    {
        var contentType = ((string?)binary.Attribute("content-type"))?.ToLowerInvariant();
        if (contentType is not ("image/png" or "image/jpeg" or "image/gif" or "image/webp" or "image/bmp"))
            return null;
        try
        {
            var bytes = Convert.FromBase64String(binary.Value);
            return bytes.Length is > 0 and <= MaxImageBytes ? $"data:{contentType};base64,{Convert.ToBase64String(bytes)}" : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static string? GetAuthor(XElement? author)
    {
        if (author is null)
            return null;
        var parts = author.Elements()
            .Where(element => element.Name.LocalName is "first-name" or "middle-name" or "last-name")
            .Select(element => element.Value.Trim())
            .Where(value => value.Length > 0);
        var name = string.Join(' ', parts);
        return name.Length > 0 ? name : author.Elements().FirstOrDefault(element => element.Name.LocalName == "nickname")?.Value;
    }
}
