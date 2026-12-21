using AkibaQuiz.Application.Auditing;
using AkibaQuiz.Contracts.Models.Boards;

namespace AkibaQuiz.Application.Interfaces;

public interface IBoardMechanicService
{
    Task<BoardMechanicCatalogData> ListAsync(string? kind,string? mode,bool includeArchived,CancellationToken ct);
    Task<BoardMechanicDefinition?> GetAsync(string code,CancellationToken ct);
    Task<BoardMechanicDefinition> SaveAsync(string code,SaveBoardMechanicRequest request,CancellationToken ct);
    Task<IReadOnlyList<BoardMechanicRevision>> HistoryAsync(string code,CancellationToken ct);
}
public interface IBoardMechanicRepository
{
    Task<IReadOnlyList<BoardMechanicDefinition>> ListAsync(CancellationToken ct);
    Task<BoardMechanicDefinition?> GetAsync(string code,CancellationToken ct);
    Task<BoardMechanicDefinition> SaveAsync(string code,SaveBoardMechanicRequest request,AuditActor actor,CancellationToken ct);
    Task<IReadOnlyList<BoardMechanicRevision>> HistoryAsync(string code,CancellationToken ct);
}
