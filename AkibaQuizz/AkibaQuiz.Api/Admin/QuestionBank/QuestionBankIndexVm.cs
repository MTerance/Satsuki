using System.Collections.Generic;
using AkibaQuiz.Contracts.Models;
using AkibaQuiz.Contracts.Requests;

namespace AkibaQuiz.Api.Admin.QuestionBank;

public sealed class QuestionBankIndexVm
{
    public required QuestionCatalogQuery Filters
    {
        get;
        init;
    }

    public required QuestionCatalogPage Catalog
    {
        get;
        init;
    }

    public IReadOnlyList<QuestionBankReferenceVm> Categories
    {
        get;
        init;
    } = [];

    public IReadOnlyList<TagModel> SelectedTags
    {
        get;
        init;
    } = [];

    public bool CanManageQuestions { get; init; }

    public bool CanManageReferences { get; init; }
}

public sealed record QuestionBankReferenceVm(
    long Id,
    string Name);