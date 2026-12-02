
using AkibaQuiz.Contracts.Models.Dashboard;

namespace AkibaQuiz.Application.Interfaces.Dashboard
{
    public interface IQuizDashboardService
    {
        Task<QuizDashboardSnapshot> GetSnapshotAsync(
            CancellationToken cancellationToken = default);
    }
}