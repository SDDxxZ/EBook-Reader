using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using BookReader.Core.Models;

namespace BookReader.Core.Parsing;

public static class EpubParser
{
    private static readonly XNamespace ContainerNs = "urn:oasis:names:tc:opendocument:xmlns:container";
    private static readonly XNamespace OpfNs = "http://www.idpf.org/2007/opf";
    private static readonly XNamespace DcNs = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace XLink = "http://www.w3.org/1999/xlink";
    private const int MaxImageBytes = 10 * 1024 * 1024;
    private const int MaxImageTotalBytes = 32 * 1024 * 1024;
    private const int MaxImageCount = 128;
    private const int MaxChapterCount = 2000;
    private const int MaxChapterTotalBytes = 128 * 1024 * 1024;

    public static async Task<Book> ParseAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        try
        {
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            var container = await ReadXmlAsync(RequireEntry(archive, "META-INF/container.xml"), cancellationToken);
            var packagePath = (string?)container.Root?
                .Element(ContainerNs + "rootfiles")?
                .Elements(ContainerNs + "rootfile")
                .FirstOrDefault(element => (string?)element.Attribute("media-type") == "application/oebps-package+xml")?
                .Attribute("full-path");
            if (string.IsNullOrWhiteSpace(packagePath))
                throw new BookParseException("EPUB не содержит путь к файлу книги.");

            var packageEntry = RequireEntry(archive, NormalizeArchivePath(packagePath));
            var package = await ReadXmlAsync(packageEntry, cancellationToken);
            var manifest = package.Root?.Element(OpfNs + "manifest");
            var spine = package.Root?.Element(OpfNs + "spine");
            if (manifest is null || spine is null)
                throw new BookParseException("В EPUB отсутствует каталог ресурсов или порядок глав.");

            var packageDirectory = GetDirectory(packageEntry.FullName);
            var items = manifest.Elements(OpfNs + "item")
                .Where(item => !string.IsNullOrWhiteSpace((string?)item.Attribute("id")) && !string.IsNullOrWhiteSpace((string?)item.Attribute("href")))
                .ToDictionary(item => (string)item.Attribute("id")!, item => item, StringComparer.Ordinal);
            var images = await ReadImagesAsync(archive, packageDirectory, items.Values, cancellationToken);
            var chapters = new List<Chapter>();
            var itemToChapter = new Dictionary<string, int>(StringComparer.Ordinal);
            var chapterPathToIndex = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var reference in spine.Elements(OpfNs + "itemref"))
            {
                var idref = (string?)reference.Attribute("idref");
                if (idref is null || !items.TryGetValue(idref, out var item))
                    continue;
                var path = ResolveArchivePath(packageDirectory, (string)item.Attribute("href")!);
                if (archive.GetEntry(path) is not null)
                    chapterPathToIndex.TryAdd(path, chapterPathToIndex.Count);
            }
            var chapterBytes = 0L;
            foreach (var reference in spine.Elements(OpfNs + "itemref"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var idref = (string?)reference.Attribute("idref");
                if (idref is null || !items.TryGetValue(idref, out var item))
                    continue;
                if (chapters.Count >= MaxChapterCount)
                    throw new BookParseException("EPUB содержит слишком много глав (максимум 2000).");
                var chapterPath = ResolveArchivePath(packageDirectory, (string)item.Attribute("href")!);
                var chapterEntry = archive.GetEntry(chapterPath);
                if (chapterEntry is null)
                    continue;
                chapterBytes += chapterEntry.Length;
                if (chapterBytes > MaxChapterTotalBytes)
                    throw new BookParseException("Объём текста EPUB превышает 128 МБ.");
                if (chapterEntry.Length > 20 * 1024 * 1024)
                    throw new BookParseException($"Глава «{chapterEntry.Name}» превышает допустимый размер 20 МБ.");
                var document = await ReadXmlAsync(chapterEntry, cancellationToken);
                var body = document.Root?.Descendants().FirstOrDefault(element => element.Name.LocalName.Equals("body", StringComparison.OrdinalIgnoreCase));
                RewriteAnchorReferences(body ?? document.Root, chapterPath, chapters.Count, chapterPathToIndex);
                var content = SafeHtml.ConvertNodes((body ?? document.Root)?.Nodes() ?? Enumerable.Empty<XNode>(),
                    image => ResolveEpubImage(GetDirectory(chapterPath), image, images));
                var chapterIndex = chapters.Count;
                itemToChapter[idref] = chapterIndex;
                var title = body?.Descendants().FirstOrDefault(element =>
                    element.Name.LocalName is "h1" or "h2" or "h3" or "h4" or "h5" or "h6")?.Value;
                title ??= body?.Descendants().FirstOrDefault(element => element.Name.LocalName == "title")?.Value;
                chapters.Add(new Chapter($"chapter-{chapterIndex + 1}", CleanTitle(title, $"Глава {chapterIndex + 1}"), content));
            }

            if (chapters.Count == 0)
                throw new BookParseException("В EPUB не найдено ни одной читаемой главы.");

            var metadataElement = package.Root?.Element(OpfNs + "metadata");
            var titleValue = metadataElement?.Elements(DcNs + "title").FirstOrDefault()?.Value;
            var authorValue = metadataElement?.Elements(DcNs + "creator").FirstOrDefault()?.Value;
            var metadata = new Metadata(
                titleValue,
                authorValue,
                metadataElement?.Elements(DcNs + "language").FirstOrDefault()?.Value,
                metadataElement?.Elements(DcNs + "publisher").FirstOrDefault()?.Value,
                metadataElement?.Elements(DcNs + "description").FirstOrDefault()?.Value,
                metadataElement?.Elements(DcNs + "identifier").FirstOrDefault()?.Value);

            var toc = await ReadTocAsync(archive, packageDirectory, items, itemToChapter, cancellationToken);
            var coverPath = GetCoverPath(archive, manifest, metadataElement, items, packageDirectory);
            var coverDataUrl = coverPath is not null && images.TryGetValue(coverPath, out var coverImage) ? coverImage : null;
            return new Book(Guid.NewGuid().ToString("N"), string.Empty, BookFormat.Epub,
                CleanTitle(titleValue, Path.GetFileNameWithoutExtension(packagePath)),
                CleanTitle(authorValue, "Неизвестный автор"), coverDataUrl, metadata, chapters, toc);
        }
        catch (BookParseException)
        {
            throw;
        }
        catch (Exception exception) when (exception is InvalidDataException or XmlException or IOException or ArgumentException or FormatException)
        {
            throw new BookParseException("Не удалось прочитать EPUB. Проверьте, что файл не повреждён.", exception);
        }
    }

    private static async Task<IReadOnlyList<TocItem>> ReadTocAsync(
        ZipArchive archive, string packageDirectory, Dictionary<string, XElement> items,
        Dictionary<string, int> itemToChapter, CancellationToken cancellationToken)
    {
        var navItem = items.Values.FirstOrDefault(item =>
            ((string?)item.Attribute("properties"))?.Split(' ').Contains("nav", StringComparer.Ordinal) == true);
        if (navItem is not null)
        {
            var navPath = ResolveArchivePath(packageDirectory, (string)navItem.Attribute("href")!);
            var navEntry = archive.GetEntry(navPath);
            if (navEntry is not null)
            {
                var nav = await ReadXmlAsync(navEntry, cancellationToken);
                var tocNav = nav.Root?.Descendants().FirstOrDefault(element =>
                    element.Name.LocalName == "nav" &&
                    element.Attributes().Any(attribute => attribute.Name.LocalName == "type" &&
                        (attribute.Value == "toc" || attribute.Value.EndsWith(":toc", StringComparison.Ordinal))));
                var navList = tocNav?.Elements().FirstOrDefault(element => element.Name.LocalName == "ol");
                if (navList is not null)
                {
                    var result = ReadNavList(navList, navPath, packageDirectory, items, itemToChapter);
                    if (result.Count > 0)
                        return result;
                }
            }
        }

        var ncxItem = items.Values.FirstOrDefault(item => (string?)item.Attribute("media-type") == "application/x-dtbncx+xml");
        if (ncxItem is null)
            return Array.Empty<TocItem>();
        var ncxPath = ResolveArchivePath(packageDirectory, (string)ncxItem.Attribute("href")!);
        var ncxEntry = archive.GetEntry(ncxPath);
        if (ncxEntry is null)
            return Array.Empty<TocItem>();
        var ncx = await ReadXmlAsync(ncxEntry, cancellationToken);
        var navMap = ncx.Root?.Descendants().FirstOrDefault(element => element.Name.LocalName == "navMap");
        return navMap is null ? Array.Empty<TocItem>() : ReadNcxItems(navMap, ncxPath, packageDirectory, items, itemToChapter);
    }

    private static IReadOnlyList<TocItem> ReadNavList(
        XElement list, string sourcePath, string packageDirectory,
        Dictionary<string, XElement> items, Dictionary<string, int> itemToChapter)
    {
        var result = new List<TocItem>();
        foreach (var li in list.Elements().Where(element => element.Name.LocalName == "li"))
        {
            var link = li.Descendants().FirstOrDefault(element => element.Name.LocalName == "a");
            var href = (string?)link?.Attribute("href");
            var target = GetChapterTarget(href, sourcePath, packageDirectory, items, itemToChapter);
            if (link is null || target is null)
                continue;
            var nested = li.Elements().FirstOrDefault(element => element.Name.LocalName == "ol");
            var children = nested is null ? Array.Empty<TocItem>() : ReadNavList(nested, sourcePath, packageDirectory, items, itemToChapter);
            result.Add(new TocItem($"toc-{result.Count}", CleanTitle(link.Value, $"Глава {result.Count + 1}"), target.Value, children));
        }
        return result;
    }

    private static IReadOnlyList<TocItem> ReadNcxItems(
        XElement navMap, string sourcePath, string packageDirectory,
        Dictionary<string, XElement> items, Dictionary<string, int> itemToChapter)
    {
        var result = new List<TocItem>();
        foreach (var navPoint in navMap.Elements().Where(element => element.Name.LocalName == "navPoint"))
        {
            var label = navPoint.Descendants().FirstOrDefault(element => element.Name.LocalName == "text")?.Value;
            var href = (string?)navPoint.Descendants().FirstOrDefault(element => element.Name.LocalName == "content")?.Attribute("src");
            var target = GetChapterTarget(href, sourcePath, packageDirectory, items, itemToChapter);
            if (target is null)
                continue;
            result.Add(new TocItem($"toc-{result.Count}", CleanTitle(label, $"Глава {result.Count + 1}"), target.Value,
                ReadNcxItems(navPoint, sourcePath, packageDirectory, items, itemToChapter)));
        }
        return result;
    }

    private static int? GetChapterTarget(string? href, string sourcePath, string packageDirectory,
        Dictionary<string, XElement> items, Dictionary<string, int> itemToChapter)
    {
        if (string.IsNullOrWhiteSpace(href))
            return null;
        var entryPath = ResolveArchivePath(GetDirectory(sourcePath), href);
        var item = items.Values.FirstOrDefault(candidate =>
            ResolveArchivePath(packageDirectory, (string)candidate.Attribute("href")!) == entryPath);
        return item is not null && itemToChapter.TryGetValue((string)item.Attribute("id")!, out var chapter) ? chapter : null;
    }

    private static string? GetCoverPath(ZipArchive archive, XElement manifest, XElement? metadata,
        Dictionary<string, XElement> items, string packageDirectory)
    {
        var coverId = (string?)metadata?.Elements().FirstOrDefault(element =>
            element.Name.LocalName == "meta" && (string?)element.Attribute("name") == "cover")?.Attribute("content");
        var cover = coverId is not null && items.TryGetValue(coverId, out var byMetadata)
            ? byMetadata
            : manifest.Elements().FirstOrDefault(item => ((string?)item.Attribute("properties"))?.Split(' ').Contains("cover-image", StringComparer.Ordinal) == true);
        if (cover is null)
            return null;
        var path = ResolveArchivePath(packageDirectory, (string)cover.Attribute("href")!);
        return archive.GetEntry(path) is not null ? path : null;
    }

    private static async Task<Dictionary<string, string>> ReadImagesAsync(
        ZipArchive archive, string packageDirectory, IEnumerable<XElement> items, CancellationToken cancellationToken)
    {
        var images = new Dictionary<string, string>(StringComparer.Ordinal);
        var totalBytes = 0L;
        foreach (var item in items.Where(item => ((string?)item.Attribute("media-type"))?.StartsWith("image/", StringComparison.Ordinal) == true))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (images.Count == MaxImageCount)
                break;
            var path = ResolveArchivePath(packageDirectory, (string)item.Attribute("href")!);
            var entry = archive.GetEntry(path);
            if (entry is null || entry.Length is <= 0 or > MaxImageBytes ||
                totalBytes + entry.Length > MaxImageTotalBytes)
                continue;
            var dataUrl = await ReadImageDataUrlAsync(entry, cancellationToken);
            if (dataUrl is not null)
            {
                images[path] = dataUrl;
                totalBytes += entry.Length;
            }
        }
        return images;
    }

    private static string? ResolveEpubImage(string chapterDirectory, XElement image, Dictionary<string, string> images)
    {
        var href = (string?)image.Attribute("src") ?? (string?)image.Attribute("href");
        if (href is null)
            return null;
        try
        {
            return images.TryGetValue(ResolveArchivePath(chapterDirectory, href), out var dataUrl) ? dataUrl : null;
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private static void RewriteAnchorReferences(XElement? root, string chapterPath, int chapterIndex,
        IReadOnlyDictionary<string, int> chapterPathToIndex)
    {
        if (root is null)
            return;

        var prefix = $"epub-{chapterIndex}-";
        foreach (var element in root.DescendantsAndSelf())
        {
            var id = (string?)element.Attribute("id");
            var xmlId = (string?)element.Attribute(XNamespace.Xml + "id");
            if (IsSafeAnchor(id))
                element.SetAttributeValue("id", prefix + id);
            if (IsSafeAnchor(xmlId))
                element.SetAttributeValue(XNamespace.Xml + "id", prefix + xmlId);

            if (!element.Name.LocalName.Equals("a", StringComparison.OrdinalIgnoreCase))
                continue;
            var hrefAttribute = element.Attribute("href") ?? element.Attribute(XLink + "href");
            var href = hrefAttribute?.Value;
            if (string.IsNullOrWhiteSpace(href))
                continue;
            var separator = href.IndexOf('#');
            if (separator < 0 || separator == href.Length - 1)
                continue;

            var targetIndex = chapterIndex;
            var pathPart = href[..separator];
            if (pathPart.Length > 0)
            {
                try
                {
                    var targetPath = ResolveArchivePath(GetDirectory(chapterPath), pathPart);
                    if (!chapterPathToIndex.TryGetValue(targetPath, out targetIndex))
                        continue;
                }
                catch (InvalidDataException)
                {
                    continue;
                }
            }

            var fragment = Uri.UnescapeDataString(href[(separator + 1)..]);
            if (IsSafeAnchor(fragment))
                hrefAttribute!.Value = $"#epub-{targetIndex}-{fragment}";
        }
    }

    private static bool IsSafeAnchor(string? value) =>
        !string.IsNullOrWhiteSpace(value) && System.Text.RegularExpressions.Regex.IsMatch(
            value, "^[A-Za-z0-9_.:-]{1,128}$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static async Task<string?> ReadImageDataUrlAsync(ZipArchiveEntry? entry, CancellationToken cancellationToken)
    {
        if (entry is null || entry.Length is <= 0 or > MaxImageBytes)
            return null;
        var mimeType = Path.GetExtension(entry.Name).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".gif" => "image/gif",
            ".webp" => "image/webp",
            ".bmp" => "image/bmp",
            _ => null
        };
        if (mimeType is null)
            return null;
        await using var source = entry.Open();
        await using var target = new MemoryStream((int)entry.Length);
        var buffer = new byte[81920];
        int bytesRead;
        while ((bytesRead = await source.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (target.Length + bytesRead > MaxImageBytes)
                return null;
            await target.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
        }
        return $"data:{mimeType};base64,{Convert.ToBase64String(target.ToArray())}";
    }

    private static async Task<XDocument> ReadXmlAsync(ZipArchiveEntry entry, CancellationToken cancellationToken)
    {
        await using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            Async = true,
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 20 * 1024 * 1024,
            IgnoreComments = true
        });
        return await XDocument.LoadAsync(reader, LoadOptions.None, cancellationToken);
    }

    private static ZipArchiveEntry RequireEntry(ZipArchive archive, string path) =>
        archive.GetEntry(path) ?? throw new BookParseException($"В EPUB отсутствует обязательный файл: {path}");

    private static string ResolveArchivePath(string baseDirectory, string href)
    {
        var decoded = Uri.UnescapeDataString(href.Replace('\\', '/').Split('?', '#')[0]);
        if (decoded.StartsWith('/') || decoded.Contains(':'))
            throw new InvalidDataException("Ссылка на ресурс EPUB выходит за пределы книги.");
        var segments = new List<string>(baseDirectory.Split('/', StringSplitOptions.RemoveEmptyEntries));
        foreach (var segment in decoded.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == ".")
                continue;
            if (segment == "..")
            {
                if (segments.Count == 0)
                    throw new InvalidDataException("Ссылка на ресурс EPUB выходит за пределы книги.");
                segments.RemoveAt(segments.Count - 1);
            }
            else
            {
                segments.Add(segment);
            }
        }
        return string.Join('/', segments);
    }

    private static string NormalizeArchivePath(string path) => ResolveArchivePath(string.Empty, path);
    private static string GetDirectory(string path) => Path.GetDirectoryName(path)?.Replace('\\', '/') ?? string.Empty;
    private static string CleanTitle(string? title, string fallback) => string.IsNullOrWhiteSpace(title) ? fallback : title.Trim();
}
