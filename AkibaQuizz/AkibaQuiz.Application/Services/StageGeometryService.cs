using System.IO.Compression;
using System.Text;
using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Validation;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models.Stages;

namespace AkibaQuiz.Application.Services;

public sealed class StageGeometryService(IStageGeometryRepository repository,IStageService stages) : IStageGeometryService
{
    private static void Id(long id)
    {
        if(id<=0)throw new ApiValidationException("Identifiant positif obligatoire.");
    }
    public Task<StageGeometryPage?> HistoryAsync(long captureId,int page,int pageSize,CancellationToken ct)
    {
        Id(captureId);StagePackageReader.ValidatePage(page,pageSize);
        return repository.HistoryAsync(captureId,page,pageSize,ct);
    }
    public async Task<StageGeometryDetail?> GetAsync(long id,CancellationToken ct)
    {
        Id(id);return (await repository.GetFileAsync(id,ct))?.Detail;
    }
    public async Task<byte[]?> ExportAsync(long id,CancellationToken ct)
    {
        Id(id);
        var geometry=await repository.GetFileAsync(id,ct);
        if(geometry is null)return null;
        var capture=await stages.GetFileAsync(geometry.Detail.Geometry.IdCapture,ct)
            ?? throw new ApiConflictException("Capture de référence introuvable.");
        // Revalidate the preserved hash and capture binding before export.
        StageGeometryReader.Read(geometry.ManifestJson,capture.Detail.Manifest,ct);
        using var buffer=new MemoryStream();
        using(var zip=new ZipArchive(buffer,ZipArchiveMode.Create,true))
        {
            await using(var j=zip.CreateEntry("stage.json",CompressionLevel.Fastest).Open())
                await j.WriteAsync(Encoding.UTF8.GetBytes(StagePackageReader.Serialize(capture.Detail.Manifest)),ct);
            await using(var p=zip.CreateEntry("stage.png",CompressionLevel.NoCompression).Open())
                await p.WriteAsync(capture.Png,ct);
            await using(var g=zip.CreateEntry("stage-surfaces.json",CompressionLevel.Fastest).Open())
                await g.WriteAsync(Encoding.UTF8.GetBytes(geometry.ManifestJson),ct);
        }
        return buffer.ToArray();
    }
}
