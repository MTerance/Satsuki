using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Validation;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models.Boards;

namespace AkibaQuiz.Application.Services;

public sealed class BoardMechanicService(IBoardMechanicRepository repository,IAuditActorProvider actor):IBoardMechanicService
{
    public async Task<BoardMechanicCatalogData> ListAsync(string? kind,string? mode,bool includeArchived,CancellationToken ct)
    {
        if(kind is not null&&!BoardMechanicRules.Kinds.Contains(kind))throw new ApiValidationException("Famille invalide.");
        if(mode is not null&&!BoardGameplayRules.IsBoardMode(mode))throw new ApiValidationException("Mode incompatible.");
        var items=await repository.ListAsync(ct);
        return new(BoardMechanicRules.Types,items.Where(d=>(includeArchived||!d.IsArchived)&&(kind is null||d.Kind==kind)
            &&(mode is null||d.Configuration.ModeTags.Contains(mode))).ToList());
    }
    public Task<BoardMechanicDefinition?> GetAsync(string code,CancellationToken ct)
    {BoardMechanicRules.ValidateCode(code);return repository.GetAsync(code,ct);}
    public Task<BoardMechanicDefinition> SaveAsync(string code,SaveBoardMechanicRequest r,CancellationToken ct)
    {
        BoardMechanicRules.Validate(code,r);
        return repository.SaveAsync(code,r with{Name=r.Name.Trim(),Description=r.Description.Trim()},actor.GetCurrent(),ct);
    }
    public Task<IReadOnlyList<BoardMechanicRevision>> HistoryAsync(string code,CancellationToken ct)
    {BoardMechanicRules.ValidateCode(code);return repository.HistoryAsync(code,ct);}
}
