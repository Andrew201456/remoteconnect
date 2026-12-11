internal sealed class LatestViewerClipboard : IDisposable
{
    readonly Func<string, Task> apply;
    readonly CancellationTokenSource stop;
    readonly CancellationToken token;
    readonly SemaphoreSlim pending = new(0, 1);
    readonly Task worker;
    sealed record Update(string Value,TaskCompletionSource<bool> Completion);
    Update? latest;

    internal LatestViewerClipboard(Func<string, Task> apply, CancellationToken token)
    {
        this.apply = apply;
        stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        this.token = stop.Token;
        worker = Task.Run(RunAsync);
    }

    internal Task<bool> Post(string value)
    {
        var update=new Update(value,new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously));
        var replaced=Interlocked.Exchange(ref latest,update);
        if(replaced==null)pending.Release();
        else replaced.Completion.TrySetResult(false);
        return update.Completion.Task;
    }

    async Task RunAsync()
    {
        try
        {
            while (true)
            {
                await pending.WaitAsync(token).ConfigureAwait(false);
                var update=Interlocked.Exchange(ref latest,null)!;
                try
                {
                    await apply(update.Value).WaitAsync(token).ConfigureAwait(false);
                    update.Completion.TrySetResult(true);
                }
                catch (Exception ex)
                {
                    update.Completion.TrySetResult(false);
                    if (token.IsCancellationRequested) return;
                    StreamTrace.Write($"Clipboard update failed: {ex.GetType().Name}");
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
            Interlocked.Exchange(ref latest,null)?.Completion.TrySetResult(false);
            pending.Dispose();
            stop.Dispose();
        }
    }
}
