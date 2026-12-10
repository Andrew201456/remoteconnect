using System.Threading.Channels;
using System.Text;

// Local performance counters only: never record IDs, credentials, input or image data.
internal static class StreamTrace
{
    static readonly Channel<(DateTime At,string Message)> Entries=Channel.CreateBounded<(DateTime,string)>(
        new BoundedChannelOptions(256){SingleReader=true,FullMode=BoundedChannelFullMode.DropOldest});

    static StreamTrace()=>_ = Task.Run(WriteLoopAsync);

    internal static void Write(string message)=>Entries.Writer.TryWrite((DateTime.Now,message));

    static async Task WriteLoopAsync()
    {
        var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FlameSupport");
        var path=Path.Combine(folder,"stream.log");
        var batch=new StringBuilder(8192);
        while(await Entries.Reader.WaitToReadAsync().ConfigureAwait(false)){
            // Coalesce diagnostics into one disk operation, outside the stream.
            await Task.Delay(1000).ConfigureAwait(false);
            batch.Clear();
            for(int i=0;i<256&&Entries.Reader.TryRead(out var entry);i++)
                batch.Append(entry.At.ToString("yyyy-MM-dd HH:mm:ss.fff")).Append(' ').AppendLine(entry.Message);
            if(batch.Length==0)continue;
            try{
                Directory.CreateDirectory(folder);
                if(File.Exists(path)&&new FileInfo(path).Length>512*1024)File.Move(path,path+".old",true);
                await File.AppendAllTextAsync(path,batch.ToString()).ConfigureAwait(false);
            }catch{ } // A diagnostic write must never interrupt a session.
        }
    }
}
