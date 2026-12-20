using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;

namespace LMSWebUI.Services
{
    public sealed record AiMasterApiResponse<TResponse>(
        int StatusCode,
        string? ContentType,
        TResponse? Payload,
        string? RawContent);

    public interface IAiMasterApiClient
    {
        Task<AiMasterApiResponse<TResponse>> UploadDocumentAsync<TResponse>(
            IFormFile file,
            CancellationToken cancellationToken = default);

        Task<AiMasterApiResponse<TResponse>> ListDocumentsAsync<TResponse>(
            int page,
            int pageSize,
            string search,
            CancellationToken cancellationToken = default);

        Task<AiMasterApiResponse<TResponse>> AskAsync<TResponse>(
            object request,
            CancellationToken cancellationToken = default);

        Task<AiMasterApiResponse<TResponse>> SendMcpAsync<TResponse>(
            object request,
            CancellationToken cancellationToken = default);
    }
}