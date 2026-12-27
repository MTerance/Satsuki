using AkibaQuiz.Contracts.Models.Stages;

namespace AkibaQuiz.Application.Interfaces;

public interface IStageGeometryService
{
    Task<StageGeometryPage?> HistoryAsync(long captureId,int page,int pageSize,CancellationToken ct);
    Task<StageGeometryDetail?> GetAsync(long id,CancellationToken ct);
    Task<byte[]?> ExportAsync(long id,CancellationToken ct);
}
public interface IStageGeometryRepository
{
    Task<StageGeometryPage?> HistoryAsync(long captureId,int page,int pageSize,CancellationToken ct);
    Task<StageGeometryFile?> GetFileAsync(long id,CancellationToken ct);
}
