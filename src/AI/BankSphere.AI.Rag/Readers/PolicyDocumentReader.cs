using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace BankSphere.AI.Rag.Readers;

public sealed record PolicySection(string Location, string Text);

public static class PolicyDocumentReader
{
    public const int MaxFileBytes = 2 * 1024 * 1024;
    public const int MaxTextCharacters = 200000;

    internal static string ValidateFile(string fileName, byte[] bytes)
    {
        if (bytes.Length is <= 0 or > MaxFileBytes)
            throw new KnowledgeException(413, "knowledge.invalid_file_size");
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        return extension switch
        {
            ".pdf" when bytes.AsSpan().StartsWith("%PDF-"u8) => extension,
            ".docx" when bytes.AsSpan().StartsWith("PK\x03\x04"u8) => extension,
            ".txt" or ".md" => extension,
            ".pdf" or ".docx" => throw new KnowledgeException(400, "knowledge.invalid_file_signature"),
            _ => throw new KnowledgeException(415, "knowledge.unsupported_file")
        };
    }

    public static IReadOnlyList<PolicySection> Read(string fileName, byte[] bytes, CancellationToken token)
    {
        var extension = ValidateFile(fileName, bytes);
        try
        {
            var result = extension switch
            {
                ".pdf" => ReadPdf(bytes, token),
                ".docx" => ReadDocx(bytes, token),
                ".txt" or ".md" => ReadText(bytes),

                _ => throw new KnowledgeException(415, "knowledge.unsupported_file")
            };
            if (result.Sum(section => (long)section.Text.Length) > MaxTextCharacters ||
                result.All(section => string.IsNullOrWhiteSpace(section.Text)))
                throw new KnowledgeException(422, "knowledge.invalid_extracted_text");
            return result;
        }
        catch (Exception error) when (error is not (OperationCanceledException or KnowledgeException or OutOfMemoryException))
        {
            throw new KnowledgeException(422, "knowledge.extraction_failed");
        }
    }

    private static PolicySection[] ReadText(byte[] bytes)
    {
        var text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes).TrimStart('\uFEFF');
        if (text.Any(ch => char.IsControl(ch) && ch is not ('\r' or '\n' or '\t')))
            throw new KnowledgeException(400, "knowledge.invalid_text");
        return [new PolicySection("document", text)];
    }

    private static PolicySection[] ReadPdf(byte[] bytes, CancellationToken token)
    {
        using var pdf = PdfDocument.Open(bytes);
        if (pdf.NumberOfPages > 100)
            throw new KnowledgeException(422, "knowledge.too_many_pages");
        var sections = new List<PolicySection>();
        var length = 0L;
        foreach (var page in pdf.GetPages())
        {
            token.ThrowIfCancellationRequested();
            var text = ContentOrderTextExtractor.GetText(page);
            length += text.Length;
            if (length > MaxTextCharacters)
                throw new KnowledgeException(422, "knowledge.invalid_extracted_text");
            sections.Add(new PolicySection($"page {page.Number}", text));
        }
        return sections.ToArray();
    }

    private static PolicySection[] ReadDocx(byte[] bytes, CancellationToken token)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        if (archive.Entries.Count > 256 || archive.Entries.Sum(entry => entry.Length) > 8L * 1024 * 1024
            || archive.GetEntry("word/vbaProject.bin") is not null
            || archive.GetEntry("word/document.xml") is not { Length: <= 1024 * 1024 } document)
            throw new KnowledgeException(422, "knowledge.invalid_docx");
        using var content = document.Open();
        using var reader = XmlReader.Create(content, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1024 * 1024
        });
        var xml = XDocument.Load(reader);
        XNamespace ns = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        if (xml.Root?.Name != ns + "document" || xml.Root.Element(ns + "body") is not { } body)
            throw new KnowledgeException(422, "knowledge.invalid_docx");
        var text = new StringBuilder();
        foreach (var paragraph in body.Descendants(ns + "p"))
        {
            token.ThrowIfCancellationRequested();
            text.AppendJoin("", paragraph.Descendants(ns + "t").Select(node => node.Value)).Append("\n\n");
            if (text.Length > MaxTextCharacters)
                throw new KnowledgeException(422, "knowledge.invalid_extracted_text");
        }
        return [new PolicySection("document", text.ToString())];
    }
}
