using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Validation;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models.Boards;

namespace AkibaQuiz.Application.Services;

public sealed class BoardGameplayService(IBoardGameplayRepository repository,IAuditActorProvider actor) : IBoardGameplayService
{
    private static void Id(long id)
    {
        if(id<=0)throw new ApiValidationException("Identifiant positif obligatoire.");
    }
    public Task<BoardGameplayEditor?> GetAsync(long idGame,long? idBoard,CancellationToken ct)
    {
        Id(idGame);if(idBoard.HasValue)Id(idBoard.Value);
        return repository.GetAsync(idGame,idBoard,ct);
    }
    public Task<BoardGameplayEditor> SaveAsync(long idGame,SaveBoardGameplayRequest request,CancellationToken ct)
    {
        Id(idGame);
        BoardGameplayRules.ValidateRequest(request);
        return repository.SaveAsync(idGame,request,actor.GetCurrent(),ct);
    }
    public Task<BoardGameplayChoices> ChoicesAsync(long idGame,string? search,int page,CancellationToken ct)
    {
        Id(idGame);
        if(page<1||page>100000||search?.Length>200)throw new ApiValidationException("Recherche invalide.");
        return repository.ChoicesAsync(idGame,search?.Trim(),page,ct);
    }
    public Task<IReadOnlyList<BoardGameplayChoice>> CategoriesAsync(CancellationToken ct)=>repository.CategoriesAsync(ct);
}
