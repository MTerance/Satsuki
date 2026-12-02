using AkibaQuiz.Application.Interfaces.Dashboard;
using AkibaQuiz.Contracts.Models.Dashboard;
using System;
using System.Collections.Generic;
using System.Text;

namespace AkibaQuiz.Application.Services.Dashboard
{
    public sealed class QuizDashboardService : IQuizDashboardService
    {

        private readonly IQuizDashboardRepository _repository;

        public QuizDashboardService(IQuizDashboardRepository repository)
        {
            _repository = repository;
        }

        public Task<QuizDashboardSnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default)
        {
            return _repository.GetSnapshotAsync(cancellationToken);
        }
    }
}
