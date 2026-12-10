namespace KymWantsAPI.Application.Interfaces
{
    public enum EmbeddingTaskType
    {
        RetrievalDocument,
        RetrievalQuery
    }

    public interface IEmbeddingService
    {
        Task<float[]> GetEmbeddingAsync(
            string text,
            EmbeddingTaskType taskType = EmbeddingTaskType.RetrievalQuery,
            CancellationToken cancellationToken = default);
    }
}
