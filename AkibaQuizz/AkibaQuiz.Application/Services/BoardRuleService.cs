using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Validation;
using AkibaQuiz.Contracts.Models.Boards;

namespace AkibaQuiz.Application.Services;

public sealed class BoardRuleService(IBoardRuleRepository repository,IAuditActorProvider actor):IBoardRuleService
{
    public Task<BoardRuleEditor?> GetAsync(long idGame,CancellationToken ct)
    {BoardRuleValidator.ValidateId(idGame);return repository.GetAsync(idGame,ct);}
    public Task<BoardRuleEditor> SaveAsync(long idGame,SaveBoardRulesRequest request,CancellationToken ct)
    {BoardRuleValidator.ValidateId(idGame);BoardRuleValidator.ValidateRequest(request);return repository.SaveAsync(idGame,request,actor.GetCurrent(),ct);}
}
