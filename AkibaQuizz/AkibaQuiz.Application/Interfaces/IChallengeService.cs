using AkibaQuiz.Contracts.Models.Challenges;
using AkibaQuiz.Contracts.Requests;

namespace AkibaQuiz.Application.Interfaces;

public interface IChallengeService
{
    Task<IReadOnlyList<ChallengeTypeModel>> GetTypesAsync(CancellationToken ct);
    Task<ChallengePage> SearchAsync(ChallengeSearchQuery query, CancellationToken ct);
    Task<ChallengeDraft?> GetByIdAsync(long id, CancellationToken ct);
    Task<ChallengeDraft> SaveAsync(long? id, SaveChallengeRequest request, CancellationToken ct);
}

public interface IChallengeRepository
{
    Task<IReadOnlyList<ChallengeTypeModel>> GetTypesAsync(CancellationToken ct);
    Task<ChallengePage> SearchAsync(ChallengeSearchQuery query, CancellationToken ct);
    Task<ChallengeDraft?> GetByIdAsync(long id, CancellationToken ct);
    Task<ChallengeDraft> SaveAsync(long? id, SaveChallengeRequest request, CancellationToken ct);
}
