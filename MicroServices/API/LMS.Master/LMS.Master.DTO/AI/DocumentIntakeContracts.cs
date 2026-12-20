namespace LMS.Master.DTO.AI
{
    public sealed record DocumentIntakeResult(
        string DocumentId,
        string OriginalFileName,
        string StoredFileName,
        string ContentType,
        long Length,
        string Extension,
        int ExtractedCharacterCount,
        int ChunkCount);

    public sealed record AiDocumentListItemDto(
        string DocumentId,
        string FileName,
        System.DateTime UploadedUtc,
        int ChunkCount);

    public sealed record AiDocumentListResponseDto(
        int TotalCount,
        int Page,
        int PageSize,
        System.Collections.Generic.IReadOnlyList<AiDocumentListItemDto> Documents);
}
