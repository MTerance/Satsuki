using AkibaQuiz.Contracts.Models.Challenges;
namespace AkibaQuiz.Application.Interfaces;

public interface IQuickChallengeService
{
    Task<IReadOnlyList<QuickChallengeResult>> CreateForGameAsync(long idGame,QuickChallengeRequest request,CancellationToken ct);
}
