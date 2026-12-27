using AkibaQuiz.Application.Auditing;
using AkibaQuiz.Contracts.Models.Boards;

namespace AkibaQuiz.Application.Interfaces;

public interface IBoardRuleService
{
    Task<BoardRuleEditor?> GetAsync(long idGame,CancellationToken ct);
    Task<BoardRuleEditor> SaveAsync(long idGame,SaveBoardRulesRequest request,CancellationToken ct);
}
public interface IBoardRuleRepository
{
    Task<BoardRuleEditor?> GetAsync(long idGame,CancellationToken ct);
    Task<BoardRuleEditor> SaveAsync(long idGame,SaveBoardRulesRequest request,AuditActor actor,CancellationToken ct);
}
