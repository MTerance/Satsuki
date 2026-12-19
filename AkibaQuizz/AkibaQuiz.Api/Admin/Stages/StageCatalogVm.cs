using AkibaQuiz.Contracts.Models.Stages;

namespace AkibaQuiz.Api.Admin.Stages;
public sealed record StageCatalogVm(StageSearchQuery Query,StagePage Results,bool CanManage,bool CanViewAudit);
