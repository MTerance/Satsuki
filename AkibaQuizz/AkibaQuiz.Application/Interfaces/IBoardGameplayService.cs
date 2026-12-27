using AkibaQuiz.Application.Auditing;
using AkibaQuiz.Contracts.Models.Boards;

namespace AkibaQuiz.Application.Interfaces;

public interface IBoardGameplayService
{
    Task<BoardGameplayEditor?> GetAsync(long idGame,long? idBoard,CancellationToken ct);
    Task<BoardGameplayEditor> SaveAsync(long idGame,SaveBoardGameplayRequest request,CancellationToken ct);
    Task<BoardGameplayChoices> ChoicesAsync(long idGame,string? search,int page,CancellationToken ct);
    Task<IReadOnlyList<BoardGameplayChoice>> CategoriesAsync(CancellationToken ct);
}
public interface IBoardGameplayRepository
{
    Task<BoardGameplayEditor?> GetAsync(long idGame,long? idBoard,CancellationToken ct);
    Task<BoardGameplayEditor> SaveAsync(long idGame,SaveBoardGameplayRequest request,AuditActor actor,CancellationToken ct);
    Task<BoardGameplayChoices> ChoicesAsync(long idGame,string? search,int page,CancellationToken ct);
    Task<IReadOnlyList<BoardGameplayChoice>> CategoriesAsync(CancellationToken ct);
}
