using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using LMSWebUI.Services.AI;
using ModelContextProtocol.Server;

namespace LMSWebUI.Services.MCP
{
    [McpServerToolType]
    public sealed class LaundryRagMcpTools
    {
        private readonly IRagService _ragService;

        public LaundryRagMcpTools(IRagService ragService)
        {
            _ragService = ragService;
        }

        [McpServerTool(Name = "search_laundry_knowledge")]
        [Description("Searches the authenticated laundry management knowledge base and returns a grounded answer with document sources.")]
        public Task<RagAnswerResult> SearchLaundryKnowledgeAsync(
            [Description("The question to answer using the uploaded laundry management documents.")] string question,
            CancellationToken cancellationToken)
        {
            return _ragService.AnswerAsync(
                new RagQuestionRequest(question),
                cancellationToken);
        }
    }
}
