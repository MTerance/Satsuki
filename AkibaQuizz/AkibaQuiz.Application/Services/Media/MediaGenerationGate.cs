namespace AkibaQuiz.Application.Services.Media;

using AkibaQuiz.Contracts.Models.Media;

public static class MediaGenerationGate
{
    private const int GateCount = 128;

    private static readonly SemaphoreSlim[] Gates =
        Enumerable.Range(0, GateCount)
            .Select(_ => new SemaphoreSlim(1, 1))
            .ToArray();


    public static async Task<IDisposable> AcquireAsync(
        MediaCacheKey key,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(key);

        var hash = unchecked(
            (uint)key.GetHashCode());

        var index = (int)(
            hash % GateCount);

        var gate = Gates[index];

        await gate.WaitAsync(ct);

        return new GateLease(gate);
    }


    private sealed class GateLease : IDisposable
    {
        private SemaphoreSlim? _gate;

        public GateLease(SemaphoreSlim gate)
        {
            _gate = gate;
        }

        public void Dispose()
        {
            Interlocked.Exchange(
                ref _gate,
                null)
                ?.Release();
        }
    }
}