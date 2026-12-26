using AkibaQuiz.Contracts.Models.Stages;

namespace AkibaQuiz.Api.Admin.Boards;

public sealed class BoardLayoutCreationVm
{
    public StagePage? Stages {get;init;}
    public StageHistoryPage? Captures {get;init;}
    public StageGeometryPage? Geometries {get;init;}
    public StageCaptureSummary? Capture {get;init;}
    public string? Text {get;init;}
    public long? StageId=>Capture?.IdStage??Captures?.IdStage;
    public long? CaptureId=>Capture?.Id;
    public int Page=>Geometries?.Page??Captures?.Page??Stages?.Page??1;
    public int PageSize=>Geometries?.PageSize??Captures?.PageSize??Stages?.PageSize??25;
    public long TotalPages=>Geometries?.TotalPages??Captures?.TotalPages??Stages?.TotalPages??0;
}
