namespace LMS.Master.DTO.AI
{
    public sealed record RetrievedDocumentChunk(
        string DocumentId,
        string FileName,
        int Sequence,
        string Text,
        double Similarity);
}
