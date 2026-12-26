using AkibaQuiz.Application.Interfaces;
using AkibaQuiz.Application.Validation;
using AkibaQuiz.Contracts;
using AkibaQuiz.Contracts.Models.Challenges;
using AkibaQuiz.Contracts.Requests;

namespace AkibaQuiz.Application.Services;

public sealed class ChallengeService(IChallengeRepository repository) : IChallengeService
{
    public Task<IReadOnlyList<ChallengeTypeModel>> GetTypesAsync(CancellationToken ct)
        => repository.GetTypesAsync(ct);

    public Task<ChallengePage> SearchAsync(ChallengeSearchQuery query, CancellationToken ct)
    {
        ChallengeValidator.ValidateSearch(query);
        return repository.SearchAsync(query, ct);
    }

    public Task<ChallengeDraft?> GetByIdAsync(long id, CancellationToken ct)
    {
        if (id <= 0) throw new ApiValidationException("Identifiant d'épreuve invalide.");
        return repository.GetByIdAsync(id, ct);
    }

    public Task<ChallengeDraft> SaveAsync(long? id, SaveChallengeRequest request, CancellationToken ct)
    {
        ChallengeValidator.Validate(id, request);
        return repository.SaveAsync(id, request, ct);
    }
}
