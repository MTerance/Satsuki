using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Validation;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models.Games;
using AkibaQuiz.Contracts.Requests;

namespace AkibaQuiz.Application.Services;

public sealed class MultimodeGameService(IMultimodeGameRepository repository) : IMultimodeGameService
{
    public Task<IReadOnlyList<GameDefinition>> GetAllAsync(bool includeArchived, CancellationToken ct)
        => repository.GetAllAsync(includeArchived, ct);

    public Task<GameDraft?> GetByIdAsync(long id, CancellationToken ct)
    {
        if (id <= 0) throw new ApiValidationException("Identifiant de jeu invalide.");
        return repository.GetByIdAsync(id, ct);
    }

    public Task<GameDraft> SaveAsync(long? id, SaveMultimodeGameRequest request, string author, CancellationToken ct)
    {
        MultimodeGameValidator.Validate(id, request, author);
        return repository.SaveAsync(id, request, author, ct);
    }
}
