using System.Threading.Channels;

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
        await foreach(var entry in Entries.Reader.ReadAllAsync().ConfigureAwait(false)){
            try{
                Directory.CreateDirectory(folder);
                if(File.Exists(path)&&new FileInfo(path).Length>512*1024)File.Move(path,path+".old",true);
                File.AppendAllText(path,entry.At.ToString("yyyy-MM-dd HH:mm:ss.fff")+" "+entry.Message+Environment.NewLine);
            }catch{ } // A diagnostic write must never interrupt a session.
        }
    }
}
