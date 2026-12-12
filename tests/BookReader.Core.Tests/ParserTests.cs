using System.IO.Compression;
using System.Text;
using BookReader.Core.Models;
using BookReader.Core.Parsing;
using Xunit;

namespace BookReader.Core.Tests;

public sealed class ParserTests
{
    static ParserTests() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    [Fact]
    public async Task EpubReadsMetadataSpineAndNavigation()
    {
        using var epub = CreateEpub();

        var book = await EpubParser.ParseAsync(epub);

        Assert.Equal(BookFormat.Epub, book.Format);
        Assert.Equal("Пробная книга", book.Title);
        Assert.Equal("Анна Автор", book.Author);
        Assert.Equal("Начало", book.Chapters[0].Title);
        Assert.Contains("<p>Текст главы</p>", book.Chapters[0].ContentHtml);
        Assert.Equal(0, Assert.Single(book.Toc).ChapterIndex);
    }

    [Fact]
    public async Task EpubChapterTitleComesFromTheChapterBody()
    {
        using var epub = CreateEpub("""
            <html xmlns="http://www.w3.org/1999/xhtml">
              <head><title>Book-wide title</title></head>
              <body><h1>Actual chapter title</h1><p>Chapter text</p></body>
            </html>
            """);

        var book = await EpubParser.ParseAsync(epub);

        Assert.Equal("Actual chapter title", book.Chapters[0].Title);
    }

    [Fact]
    public async Task EpubRemovesActiveMarkupAndExternalLinks()
    {
        using var epub = CreateEpub("""
            <html xmlns="http://www.w3.org/1999/xhtml"><body>
            <script>alert('unsafe')</script><p onclick="alert(1)">Безопасно</p>
            <img src="https://example.com/image.png"/>
            <a href="https://example.com">Внешняя ссылка</a>
            </body></html>
            """);

        var book = await EpubParser.ParseAsync(epub);
        var html = book.Chapters[0].ContentHtml;

        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("onclick", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https://", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Безопасно", html);
    }

    [Fact]
    public async Task EpubEmbedsLocalImagesAsDataUrls()
    {
        using var epub = CreateEpub("""
            <html xmlns="http://www.w3.org/1999/xhtml"><body>
            <img src="cover.png" alt="Обложка"/>
            </body></html>
            """);

        var book = await EpubParser.ParseAsync(epub);

        Assert.Contains("<img src=\"data:image/png;base64,", book.Chapters[0].ContentHtml);
        Assert.DoesNotContain("cover.png", book.Chapters[0].ContentHtml);
    }

    [Fact]
    public async Task EpubRejectsMissingContainer()
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            await WriteEntryAsync(archive, "not-container.xml", "<root/>");
        }
        stream.Position = 0;

        await Assert.ThrowsAsync<BookParseException>(() => EpubParser.ParseAsync(stream));
    }

    [Fact]
    public async Task Fb2ReadsWindows1251DeclarationAndMetadata()
    {
        const string xml = """
            <?xml version="1.0" encoding="windows-1251"?>
            <FictionBook xmlns="http://www.gribuser.ru/xml/fictionbook/2.0">
              <description><title-info><author><first-name>Иван</first-name><last-name>Петров</last-name></author>
                <book-title>Тестовая книга</book-title><lang>ru</lang></title-info></description>
              <body><section><title><p>Глава первая</p></title><p>Текст по-русски</p></section></body>
            </FictionBook>
            """;
        var encoding = Encoding.GetEncoding(1251);
        await using var stream = new MemoryStream(encoding.GetBytes(xml));

        var book = await Fb2Parser.ParseAsync(stream);

        Assert.Equal("Тестовая книга", book.Title);
        Assert.Equal("Иван Петров", book.Author);
        Assert.Equal("Глава первая", book.Chapters[0].Title);
        Assert.Contains("Текст по-русски", book.Chapters[0].ContentHtml);
    }

    [Fact]
    public async Task Fb2PreservesLocalImagesAndStripsUnsafeElements()
    {
        const string xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <FictionBook xmlns="http://www.gribuser.ru/xml/fictionbook/2.0"
              xmlns:l="http://www.w3.org/1999/xlink">
              <description><title-info><book-title>Иллюстрация</book-title>
                <coverpage><image l:href="#cover"/></coverpage></title-info></description>
              <binary id="cover" content-type="image/png">iVBORw0KGgo=</binary>
              <body><section><p>Обычный текст</p><image l:href="#cover"/>
                <script>не исполнять</script></section></body>
            </FictionBook>
            """;
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));

        var book = await Fb2Parser.ParseAsync(stream);

        Assert.StartsWith("data:image/png;base64,", book.CoverDataUrl);
        Assert.Contains("<img src=\"data:image/png;base64,", book.Chapters[0].ContentHtml);
        Assert.DoesNotContain("<script", book.Chapters[0].ContentHtml, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Fb2IncludesNestedSectionsAndFootnoteTargets()
    {
        const string xml = """
            <FictionBook xmlns="http://www.gribuser.ru/xml/fictionbook/2.0"
              xmlns:l="http://www.w3.org/1999/xlink">
              <description><title-info><book-title>Сноски</book-title></title-info></description>
              <body><section><title><p>Раздел</p></title><p>Текст <a l:href="#note1">сноска</a></p>
                <section><title><p>Вложенный</p></title><pre><code>строка кода</code></pre></section>
              </section></body>
              <body name="notes"><section><p id="note1">Текст примечания</p></section></body>
            </FictionBook>
            """;
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));

        var book = await Fb2Parser.ParseAsync(stream);

        Assert.Equal(3, book.Chapters.Count);
        Assert.Contains("href=\"#note1\"", book.Chapters[0].ContentHtml);
        Assert.Contains("Вложенный", book.Chapters[1].Title);
        Assert.Contains("<pre><code>", book.Chapters[1].ContentHtml);
        Assert.Contains("note1", book.Chapters[2].ContentHtml);
    }

    [Fact]
    public async Task Fb2RejectsAnOversizedNonSeekableStream()
    {
        await using var stream = new OversizedStream(128 * 1024 * 1024 + 1);

        var error = await Assert.ThrowsAsync<BookParseException>(() => Fb2Parser.ParseAsync(stream));

        Assert.Contains("128 МБ", error.Message);
    }

    private static MemoryStream CreateEpub(string chapter = "<html xmlns=\"http://www.w3.org/1999/xhtml\"><body><h1>Начало</h1><p>Текст главы</p></body></html>")
    {
        var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(archive, "META-INF/container.xml", """
                <container xmlns="urn:oasis:names:tc:opendocument:xmlns:container" version="1.0">
                  <rootfiles><rootfile full-path="OPS/book.opf" media-type="application/oebps-package+xml"/></rootfiles>
                </container>
                """);
            WriteEntry(archive, "OPS/book.opf", """
                <package xmlns="http://www.idpf.org/2007/opf" version="3.0">
                  <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
                    <dc:title>Пробная книга</dc:title><dc:creator>Анна Автор</dc:creator><dc:language>ru</dc:language>
                  </metadata>
                  <manifest>
                    <item id="chapter" href="chapter.xhtml" media-type="application/xhtml+xml"/>
                    <item id="nav" href="nav.xhtml" media-type="application/xhtml+xml" properties="nav"/>
                    <item id="cover" href="cover.png" media-type="image/png"/>
                  </manifest>
                  <spine><itemref idref="chapter"/></spine>
                </package>
                """);
            WriteEntry(archive, "OPS/chapter.xhtml", chapter);
            var image = archive.CreateEntry("OPS/cover.png");
            using (var imageStream = image.Open())
                imageStream.Write(Convert.FromBase64String("iVBORw0KGgo="));
            WriteEntry(archive, "OPS/nav.xhtml", """
                <html xmlns="http://www.w3.org/1999/xhtml" xmlns:epub="http://www.idpf.org/2007/ops">
                  <body><nav epub:type="toc"><ol><li><a href="chapter.xhtml">Начало</a></li></ol></nav></body>
                </html>
                """);
        }
        stream.Position = 0;
        return stream;
    }

    private static void WriteEntry(ZipArchive archive, string path, string content)
    {
        var entry = archive.CreateEntry(path);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }

    private static async Task WriteEntryAsync(ZipArchive archive, string path, string content)
    {
        var entry = archive.CreateEntry(path);
        await using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        await writer.WriteAsync(content);
    }

    private sealed class OversizedStream(long remaining) : Stream
    {
        private long _remaining = remaining;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            var count = (int)Math.Min(buffer.Length, _remaining);
            buffer[..count].Clear();
            _remaining -= count;
            return count;
        }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(Read(buffer.Span));
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
