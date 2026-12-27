using AkibaQuiz.Application.Auditing;
using AkibaQuiz.Contracts.Models.Boards;

namespace AkibaQuiz.Application.Interfaces;

public interface IBoardLayoutService
{
    Task<BoardLayoutPage> SearchAsync(int page,int pageSize,CancellationToken ct);
    Task<BoardLayoutEditor?> GetAsync(long id,CancellationToken ct);
    Task<BoardLayoutEditor> CreateAsync(CreateBoardLayoutRequest request,CancellationToken ct);
    Task<BoardLayoutEditor> SaveAsync(long id,SaveBoardLayoutRequest request,CancellationToken ct);
}
public interface IBoardLayoutRepository
{
    Task<BoardLayoutPage> SearchAsync(int page,int pageSize,CancellationToken ct);
    Task<BoardLayoutStorage?> GetAsync(long id,CancellationToken ct);
    Task<long> CreateAsync(CreateBoardLayoutRequest request,AuditActor actor,CancellationToken ct);
    Task<BoardLayoutStorage> SaveAsync(long id,long geometryId,SaveBoardLayoutRequest request,AuditActor actor,CancellationToken ct);
}
