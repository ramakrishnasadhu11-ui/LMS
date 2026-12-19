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
}
