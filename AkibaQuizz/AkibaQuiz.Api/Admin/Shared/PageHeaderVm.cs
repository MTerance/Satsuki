namespace AkibaQuiz.Api.Admin.Shared
{
    public sealed class PageHeaderVm
    {
        public required string Title { get; init; }

        public string? Subtitle { get; init; }
    }
}