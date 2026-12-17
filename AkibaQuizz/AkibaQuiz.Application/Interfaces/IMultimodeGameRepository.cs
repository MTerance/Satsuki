using AkibaQuiz.Contracts.Models.Games;
using AkibaQuiz.Contracts.Requests;

namespace AkibaQuiz.Application.Interfaces;

public interface IMultimodeGameRepository
{
    Task<IReadOnlyList<GameDefinition>> GetAllAsync(bool includeArchived, CancellationToken ct);
    Task<GameDraft?> GetByIdAsync(long id, CancellationToken ct);
    Task<GameDraft> SaveAsync(long? id, SaveMultimodeGameRequest request, string author, CancellationToken ct);
}
