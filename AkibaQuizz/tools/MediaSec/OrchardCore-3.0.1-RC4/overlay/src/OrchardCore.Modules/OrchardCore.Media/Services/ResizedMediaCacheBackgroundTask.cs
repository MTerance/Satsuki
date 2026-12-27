using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OrchardCore.BackgroundTasks;
using OrchardCore.Media.LocalResize;
using OrchardCore.Modules;

namespace OrchardCore.Media.Services;

[BackgroundTask(Schedule = "0 0 * * *", Description = "Resized media cache cleanup.")]
public sealed class ResizedMediaCacheBackgroundTask : IBackgroundTask
{
    private readonly MediaOptions _options;

    public ResizedMediaCacheBackgroundTask(IOptions<MediaOptions> options)
    {
        _options = options.Value;
    }

    public Task DoWorkAsync(IServiceProvider serviceProvider, CancellationToken cancellationToken)
        => serviceProvider.GetRequiredService<PrivateResizeCache>().CleanAsync(_options.MaxCacheDays, cancellationToken);
}
