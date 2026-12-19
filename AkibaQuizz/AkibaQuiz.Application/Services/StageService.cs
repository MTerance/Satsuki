using System.IO.Compression;
using System.Text;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Validation;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models.Stages;

namespace AkibaQuiz.Application.Services;

public sealed class StageService(IStageRepository repository) : IStageService
{
    private static void Id(long id)
    {
        if (id <= 0) throw new ApiValidationException("Identifiant positif obligatoire.");
    }
    public Task<StagePage> SearchAsync(StageSearchQuery query, CancellationToken ct)
    {
        StagePackageReader.ValidatePage(query.Page, query.PageSize);
        if (query.Text?.Length > 200) throw new ApiValidationException("Recherche trop longue.");
        return repository.SearchAsync(query, ct);
    }
    public Task<StageHistoryPage?> HistoryAsync(long stageId, int page, int pageSize, CancellationToken ct)
    {
        Id(stageId);
        StagePackageReader.ValidatePage(page, pageSize);
        return repository.HistoryAsync(stageId, page, pageSize, ct);
    }
    public Task<StageCaptureDetail?> GetCaptureAsync(long captureId, CancellationToken ct)
    {
        Id(captureId); return repository.GetCaptureAsync(captureId, ct);
    }
    public Task<StageCaptureFile?> GetFileAsync(long captureId, CancellationToken ct)
    {
        Id(captureId); return repository.GetFileAsync(captureId, ct);
    }
    public async Task<StageImportResult> ImportAsync(Stream archive, CancellationToken ct)
        => await repository.ImportAsync(await StagePackageReader.ReadAsync(archive, ct), ct);

    public async Task<byte[]?> ExportAsync(long captureId, CancellationToken ct)
    {
        var file = await GetFileAsync(captureId, ct);
        if (file is null) return null;
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen:true))
        {
            await using (var json = zip.CreateEntry("stage.json", CompressionLevel.Fastest).Open())
                await json.WriteAsync(Encoding.UTF8.GetBytes(StagePackageReader.Serialize(file.Detail.Manifest)), ct);
            await using (var png = zip.CreateEntry("stage.png", CompressionLevel.NoCompression).Open())
                await png.WriteAsync(file.Png, ct);
        }
        return buffer.ToArray();
    }
}
