namespace LMS.Master.BusinessSerive.AI
{
    public sealed class AiIntegrationOptions
    {
        public bool Enabled { get; set; }
        public string Provider { get; set; } = "OpenAI";
        public string ApiKey { get; set; } = string.Empty;
        public string OpenAiBaseUrl { get; set; } = "https://api.openai.com/v1/";
        public string ChatModel { get; set; } = "gpt-4o-mini";
        public string EmbeddingModel { get; set; } = "text-embedding-3-small";
        public string DocumentsPath { get; set; } = "App_Data/AI/Documents";
        public int MaxUploadSizeMb { get; set; } = 25;
        public int ChunkSize { get; set; } = 1200;
        public int ChunkOverlap { get; set; } = 200;
        public int TopK { get; set; } = 5;
        public string SqlVectorTable { get; set; } = "AiDocumentChunks";
    }
}
