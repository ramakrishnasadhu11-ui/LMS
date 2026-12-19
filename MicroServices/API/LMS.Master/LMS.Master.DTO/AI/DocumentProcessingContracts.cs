namespace LMS.Master.DTO.AI
{
    public sealed record DocumentTextExtractionResult(string Text);

    public sealed record DocumentChunk(int Sequence, string Text);
}
