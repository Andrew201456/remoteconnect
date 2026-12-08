using System.Diagnostics;
using System.Net.WebSockets;

// One outstanding transport read overlaps the next packet with CPU decoding.
// Decryption, packet validation, desktop transitions and decoding stay strictly ordered.
internal sealed class ViewerReceiveAhead:IAsyncDisposable
{
    readonly Func<CancellationToken,Task<(WebSocketMessageType Type,byte[] Data)?>> receive;
    readonly CancellationTokenSource stop;
    Task<( (WebSocketMessageType Type,byte[] Data)? Message,long At)>? pending;
    bool ended;

    internal ViewerReceiveAhead(Func<CancellationToken,Task<(WebSocketMessageType Type,byte[] Data)?>> receive,CancellationToken token)
    {
        this.receive=receive;
        stop=CancellationTokenSource.CreateLinkedTokenSource(token);
    }

    async Task<((WebSocketMessageType Type,byte[] Data)? Message,long At)> ReceiveOneAsync()
    {
        var message=await receive(stop.Token).ConfigureAwait(false);
        return (message,Stopwatch.GetTimestamp());
    }

    internal async Task<((WebSocketMessageType Type,byte[] Data)? Message,long At)> ReadAsync()
    {
        if(ended)return (null,Stopwatch.GetTimestamp());
        var result=await (pending??=ReceiveOneAsync()).ConfigureAwait(false);
        pending=null;
        if(result.Message==null)ended=true;
        else pending=ReceiveOneAsync();
        return result;
    }

    public async ValueTask DisposeAsync()
    {
        stop.Cancel();
        try{if(pending!=null)await pending.ConfigureAwait(false);}
        catch(Exception){/* Observe the abandoned read; the session owns transport cleanup. */}
        finally{stop.Dispose();}
    }
}
