internal sealed class LatestViewerClipboard : IDisposable
{
    readonly Func<string, Task> apply;
    readonly CancellationTokenSource stop;
    readonly CancellationToken token;
    readonly SemaphoreSlim pending = new(0, 1);
    readonly Task worker;
    string? latest;

    internal LatestViewerClipboard(Func<string, Task> apply, CancellationToken token)
    {
        this.apply = apply;
        stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        this.token = stop.Token;
        worker = Task.Run(RunAsync);
    }

    internal void Post(string value)
    {
        if (Interlocked.Exchange(ref latest, value) == null) pending.Release();
    }

    async Task RunAsync()
    {
        try
        {
            while (true)
            {
                await pending.WaitAsync(token).ConfigureAwait(false);
                var value = Interlocked.Exchange(ref latest, null)!;
                try
                {
                    await apply(value).WaitAsync(token).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    if (token.IsCancellationRequested) return;
                    StreamTrace.Write($"Viewer clipboard update failed: {ex.GetType().Name}");
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    public void Dispose()
    {
        stop.Cancel();
        try { worker.GetAwaiter().GetResult(); }
        finally
        {
            pending.Dispose();
            stop.Dispose();
        }
    }
}
