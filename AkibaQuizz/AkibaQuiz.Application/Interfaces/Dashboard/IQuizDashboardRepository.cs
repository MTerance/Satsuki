
using System.Threading;
using System.Threading.Tasks;
using AkibaQuiz.Contracts.Models.Dashboard;

namespace AkibaQuiz.Application.Interfaces.Dashboard;

public interface IQuizDashboardRepository
{
    Task<QuizDashboardSnapshot> GetSnapshotAsync(
        CancellationToken cancellationToken = default);
}
