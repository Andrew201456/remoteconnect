// Local performance counters only: never record IDs, credentials, input or image data.
internal static class StreamTrace
{
    static readonly object Gate=new();
    static readonly string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FlameSupport");
    internal static void Write(string message)
    {
        try {
            lock(Gate) {
                Directory.CreateDirectory(Folder);
                string path=Path.Combine(Folder,"stream.log");
                if(File.Exists(path)&&new FileInfo(path).Length>512*1024)File.Move(path,path+".old",true);
                File.AppendAllText(path,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")+" "+message+Environment.NewLine);
            }
        } catch { } // Diagnostics must not interrupt a session.
    }
}
