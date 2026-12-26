using AkibaQuiz.Contracts.Models.Stages;

namespace AkibaQuiz.Application.Interfaces;

public interface IStageService
{
    Task<StagePage> SearchAsync(StageSearchQuery query, CancellationToken ct);
    Task<StageHistoryPage?> HistoryAsync(long stageId, int page, int pageSize, CancellationToken ct);
    Task<StageCaptureDetail?> GetCaptureAsync(long captureId, CancellationToken ct);
    Task<StageCaptureFile?> GetFileAsync(long captureId, CancellationToken ct);
    Task<StageImportResult> ImportAsync(Stream archive, CancellationToken ct);
    Task<byte[]?> ExportAsync(long captureId, CancellationToken ct);
}

public interface IStageRepository
{
    Task<StagePage> SearchAsync(StageSearchQuery query, CancellationToken ct);
    Task<StageHistoryPage?> HistoryAsync(long stageId, int page, int pageSize, CancellationToken ct);
    Task<StageCaptureDetail?> GetCaptureAsync(long captureId, CancellationToken ct);
    Task<StageCaptureFile?> GetFileAsync(long captureId, CancellationToken ct);
    Task<StageImportResult> ImportAsync(StagePackage package, CancellationToken ct);
}
