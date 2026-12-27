using AkibaQuiz.Contracts.Models.Publications;

namespace AkibaQuiz.Application.Interfaces;

public interface IGamePublicationService
{
    Task<GamePublicationReport?> ValidateAsync(long gameId,CancellationToken ct);
    Task<PublishGameResult> PublishAsync(long gameId,PublishGameRequest request,CancellationToken ct);
    Task<PublishedGamePage> ListAsync(long? gameId,int page,int pageSize,bool latestOnly,CancellationToken ct);
    Task<PublishedSnapshotFile?> SnapshotAsync(long gameId,long version,CancellationToken ct);
    Task<PublishedAssetFile?> AssetAsync(long gameId,long version,string key,CancellationToken ct);
}
