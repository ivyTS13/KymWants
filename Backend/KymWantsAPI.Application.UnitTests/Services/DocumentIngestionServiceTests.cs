using FluentAssertions;
using KymWantsAPI.Application.DTOs;
using KymWantsAPI.Application.Interfaces;
using KymWantsAPI.Application.Services;
using KymWantsAPI.Domain.Models;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace KymWantsAPI.Application.UnitTests.Services
{
    public class DocumentIngestionServiceTests
    {
        [Fact]
        public async Task IngestOrUpdatePdfAsync_EmbedsEachChunkAsRetrievalDocument_AndSavesChunks()
        {
            var chunker = Substitute.For<IPdfChunkingService>();
            var embeddings = Substitute.For<IEmbeddingService>();
            var repo = Substitute.For<IDocumentRepository>();

            chunker.ChunkPdf(Arg.Any<Stream>(), Arg.Any<int>(), Arg.Any<int>())
                .Returns(new List<(int PageNumber, string Content)>
                {
                    (1, "Page 1 content"),
                    (2, "Page 2 content")
                });

            var vec1 = new float[] { 0.1f, 0.2f };
            var vec2 = new float[] { 0.3f, 0.4f };

            embeddings.GetEmbeddingAsync("Page 1 content", EmbeddingTaskType.RetrievalDocument, Arg.Any<CancellationToken>())
                .Returns(vec1);
            embeddings.GetEmbeddingAsync("Page 2 content", EmbeddingTaskType.RetrievalDocument, Arg.Any<CancellationToken>())
                .Returns(vec2);

            var savedChunks = new List<DocumentChunk>();
            await repo.AddChunksAsync(
                Arg.Do<IEnumerable<DocumentChunk>>(c => savedChunks = c.ToList()),
                Arg.Any<CancellationToken>());

            var sut = new DocumentIngestionService(chunker, embeddings, repo, NullLogger<DocumentIngestionService>.Instance);
            using var stream = new MemoryStream([1, 2, 3]);

            var count = await sut.IngestOrUpdatePdfAsync(stream, "KymWants_User_Guide_v3.pdf");

            count.Should().Be(2);
            await repo.Received(1).DeleteChunksByDocumentNameAsync("KymWants_User_Guide_v3.pdf", Arg.Any<CancellationToken>());
            await embeddings.Received(1).GetEmbeddingAsync("Page 1 content", EmbeddingTaskType.RetrievalDocument, Arg.Any<CancellationToken>());
            await embeddings.Received(1).GetEmbeddingAsync("Page 2 content", EmbeddingTaskType.RetrievalDocument, Arg.Any<CancellationToken>());

            savedChunks.Should().HaveCount(2);
            savedChunks[0].PageNumber.Should().Be(1);
            savedChunks[0].Embedding.Should().Equal(vec1);
            savedChunks[1].PageNumber.Should().Be(2);
            savedChunks[1].Embedding.Should().Equal(vec2);
        }
    }
}
