using System;
using System.Collections.Generic;
using LMS.Master.BusinessSerive.AI.Interfaces;
using LMS.Master.DTO.AI;
using Microsoft.Extensions.Options;

namespace LMS.Master.BusinessSerive.AI.Services
{
    public sealed class DocumentChunker : IDocumentChunker
    {
        private readonly AiIntegrationOptions _options;

        public DocumentChunker(IOptions<AiIntegrationOptions> options)
        {
            _options = options.Value;
        }

        public IReadOnlyList<DocumentChunk> Chunk(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return Array.Empty<DocumentChunk>();
            }

            var chunkSize = Math.Max(100, _options.ChunkSize);
            var overlap = Math.Clamp(_options.ChunkOverlap, 0, chunkSize - 1);
            var chunks = new List<DocumentChunk>();
            var start = 0;

            while (start < text.Length)
            {
                var end = Math.Min(start + chunkSize, text.Length);
                if (end < text.Length)
                {
                    var lastWhitespace = text.LastIndexOfAny(
                        new[] { ' ', '\r', '\n', '\t' },
                        end - 1,
                        Math.Min(chunkSize, end - start));
                    if (lastWhitespace > start + (chunkSize / 2))
                    {
                        end = lastWhitespace;
                    }
                }

                var chunkText = text[start..end].Trim();
                if (chunkText.Length > 0)
                {
                    chunks.Add(new DocumentChunk(chunks.Count, chunkText));
                }

                if (end >= text.Length)
                {
                    break;
                }

                start = Math.Max(end - overlap, start + 1);
            }

            return chunks;
        }
    }
}
