using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LMS.Master.BusinessSerive.AI.Interfaces;
using LMS.Master.DTO.AI;
using LMS.Master.DTO.Entity;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace LMS.Master.BusinessSerive.AI.Services
{
    public sealed class DocumentIntakeService : IDocumentIntakeService
    {
        private static readonly HashSet<string> SupportedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".pdf",
            ".doc",
            ".docx",
            ".xls",
            ".xlsx",
            ".csv"
        };

        private readonly AiIntegrationOptions _options;
        private readonly IWebHostEnvironment _environment;
        private readonly IDocumentTextExtractor _textExtractor;
        private readonly IDocumentChunker _chunker;
        private readonly IEmbeddingService _embeddingService;
        private readonly IDocumentIngestionStore _ingestionStore;
        private readonly ITenantContext _tenantContext;

        public DocumentIntakeService(
            IOptions<AiIntegrationOptions> options,
            IWebHostEnvironment environment,
            IDocumentTextExtractor textExtractor,
            IDocumentChunker chunker,
            IEmbeddingService embeddingService,
            IDocumentIngestionStore ingestionStore,
            ITenantContext tenantContext)
        {
            _options = options.Value;
            _environment = environment;
            _textExtractor = textExtractor;
            _chunker = chunker;
            _embeddingService = embeddingService;
            _ingestionStore = ingestionStore;
            _tenantContext = tenantContext;
        }

        public async Task<DocumentIntakeResult> StoreAsync(
            IFormFile file,
            CancellationToken cancellationToken)
        {
            if (!_options.Enabled)
            {
                throw new InvalidOperationException("AI document intake is disabled.");
            }

            if (file is null || file.Length == 0)
            {
                throw new InvalidDataException("A non-empty document is required.");
            }

            var maxBytes = checked((long)Math.Max(1, _options.MaxUploadSizeMb) * 1024 * 1024);
            if (file.Length > maxBytes)
            {
                throw new InvalidDataException($"The document exceeds the {_options.MaxUploadSizeMb} MB limit.");
            }

            var originalFileName = Path.GetFileName(file.FileName);
            var extension = Path.GetExtension(originalFileName);
            if (string.IsNullOrWhiteSpace(extension) || !SupportedExtensions.Contains(extension))
            {
                throw new InvalidDataException("Only PDF, Word, Excel, and CSV documents are supported.");
            }

            await ValidateSignatureAsync(file, extension, cancellationToken);

            var documentsRoot = Path.GetFullPath(Path.Combine(
                _environment.ContentRootPath,
                _options.DocumentsPath.Replace('/', Path.DirectorySeparatorChar)));
            Directory.CreateDirectory(documentsRoot);

            var documentId = Guid.NewGuid().ToString("N");
            var storedFileName = $"{documentId}{extension.ToLowerInvariant()}";
            var storedPath = Path.Combine(documentsRoot, storedFileName);

            await using (var input = file.OpenReadStream())
            await using (var output = new FileStream(
                storedPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 64 * 1024,
                options: FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await input.CopyToAsync(output, cancellationToken);
                await output.FlushAsync(cancellationToken);
            }

            var extraction = await _textExtractor.ExtractAsync(
                storedPath,
                extension,
                cancellationToken);
            var chunks = _chunker.Chunk(extraction.Text);
            if (chunks.Count == 0)
            {
                File.Delete(storedPath);
                throw new InvalidDataException("No readable text was found in the document.");
            }

            IReadOnlyList<float[]> embeddings;
            try
            {
                embeddings = await _embeddingService.CreateEmbeddingsAsync(
                    chunks.Select(chunk => chunk.Text).ToList(),
                    cancellationToken);

                if (embeddings.Count != chunks.Count)
                {
                    throw new InvalidOperationException("The embedding count did not match the chunk count.");
                }
            }
            catch
            {
                File.Delete(storedPath);
                throw;
            }

            var createdUtc = DateTime.UtcNow;
            var tenantId = _tenantContext.TenantId;
            var document = new AiDocument
            {
                Id = documentId,
                TenantId = tenantId,
                OriginalFileName = originalFileName,
                StoredFileName = storedFileName,
                ContentType = file.ContentType ?? "application/octet-stream",
                Extension = extension.ToLowerInvariant(),
                FileSizeBytes = file.Length,
                ExtractedCharacterCount = extraction.Text.Length,
                ChunkCount = chunks.Count,
                Status = "Embedded",
                CreatedUtc = createdUtc,
                Chunks = chunks.Select(chunk =>
                {
                    var documentChunk = new AiDocumentChunk
                    {
                        AiDocumentId = documentId,
                        TenantId = tenantId,
                        Sequence = chunk.Sequence,
                        Text = chunk.Text,
                        EmbeddingStatus = "Completed",
                        EmbeddingJson = JsonSerializer.Serialize(embeddings[chunk.Sequence]),
                        EmbeddingDimensions = embeddings[chunk.Sequence].Length,
                        CreatedUtc = createdUtc
                    };

                    return documentChunk;
                }).ToList()
            };

            try
            {
                await _ingestionStore.SaveAsync(document, cancellationToken);
            }
            catch
            {
                File.Delete(storedPath);
                throw;
            }

            return new DocumentIntakeResult(
                documentId,
                originalFileName,
                storedFileName,
                file.ContentType ?? "application/octet-stream",
                file.Length,
                extension.ToLowerInvariant(),
                extraction.Text.Length,
                chunks.Count);
        }

        private static async Task ValidateSignatureAsync(
            IFormFile file,
            string extension,
            CancellationToken cancellationToken)
        {
            if (extension.Equals(".csv", StringComparison.OrdinalIgnoreCase))
            {
                await ValidateCsvUtf8Async(file, cancellationToken);
                return;
            }

            await using var stream = file.OpenReadStream();
            var header = new byte[8];
            var bytesRead = await stream.ReadAsync(header.AsMemory(0, header.Length), cancellationToken);

            var isPdf = extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase)
                && bytesRead >= 5
                && header[0] == 0x25
                && header[1] == 0x50
                && header[2] == 0x44
                && header[3] == 0x46
                && header[4] == 0x2D;

            var isZipOfficeDocument = (extension.Equals(".docx", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".xlsx", StringComparison.OrdinalIgnoreCase))
                && bytesRead >= 4
                && header[0] == 0x50
                && header[1] == 0x4B
                && header[2] == 0x03
                && header[3] == 0x04;

            var isLegacyOfficeDocument = (extension.Equals(".doc", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".xls", StringComparison.OrdinalIgnoreCase))
                && bytesRead >= 8
                && header[0] == 0xD0
                && header[1] == 0xCF
                && header[2] == 0x11
                && header[3] == 0xE0
                && header[4] == 0xA1
                && header[5] == 0xB1
                && header[6] == 0x1A
                && header[7] == 0xE1;

            if (!isPdf && !isZipOfficeDocument && !isLegacyOfficeDocument)
            {
                throw new InvalidDataException("The file content does not match its extension.");
            }
        }

        private static async Task ValidateCsvUtf8Async(IFormFile file, CancellationToken cancellationToken)
        {
            await using var stream = file.OpenReadStream();
            var probeLength = (int)Math.Min(file.Length, 4096);
            if (probeLength <= 0)
            {
                throw new InvalidDataException("A non-empty document is required.");
            }

            var buffer = new byte[probeLength];
            var bytesRead = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken);
            if (bytesRead <= 0)
            {
                throw new InvalidDataException("A non-empty document is required.");
            }

            if (buffer.AsSpan(0, bytesRead).IndexOf((byte)0x00) >= 0)
            {
                throw new InvalidDataException("The CSV file content appears to be invalid.");
            }

            var utf8Strict = new System.Text.UTF8Encoding(false, true);
            try
            {
                var decoder = utf8Strict.GetDecoder();
                var chars = new char[utf8Strict.GetMaxCharCount(bytesRead)];
                decoder.Convert(
                    buffer,
                    0,
                    bytesRead,
                    chars,
                    0,
                    chars.Length,
                    flush: false,
                    out _,
                    out _,
                    out _);
            }
            catch (System.Text.DecoderFallbackException)
            {
                throw new InvalidDataException("CSV files must be UTF-8 encoded.");
            }
        }

    }
}
