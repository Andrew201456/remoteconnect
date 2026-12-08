using System.IO.Compression;
using System.Security.Cryptography;

internal static class AvcAddon
{
    const string ArchiveRoot="ffmpeg-n8.0.1-34-gbfa334de42-win64-gpl-shared-8.0";
    const string ArchiveUrl="https://github.com/FFmpeg-Builds/FFmpeg-Builds/releases/download/autobuild-2025-12-31-14-28/"+ArchiveRoot+".zip";
    const string ArchiveHash="D91EFBE6F8DA5B78EF34B6C1A0BE08E99CE6DD0D12BBF0F7E541DE676B057B85";
    const long ArchiveBytes=90_766_089;
    static readonly HttpClient Http=new(){Timeout=TimeSpan.FromMinutes(3)};
    internal static readonly string InstallDirectory=Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FlameSupport","avc444-8.0.1");
    static readonly string[] Required=["avcodec-62.dll","avutil-60.dll","swscale-9.dll"];
    internal static bool IsInstalled=>HasLibraries(InstallDirectory);

    internal static bool HasLibraries(string folder)=>Required.All(name=>File.Exists(Path.Combine(folder,name)));

    internal static async Task InstallAsync(Action<int> progress,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(IsInstalled)return;
        string parent=Path.GetDirectoryName(InstallDirectory)!;
        Directory.CreateDirectory(parent);
        string stage=Path.Combine(parent,"avc-install-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        string zip=Path.Combine(stage,"codec.zip"),libraries=Path.Combine(stage,"bin");
        try{
            progress(0);
            using var response=await Http.GetAsync(ArchiveUrl,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if(response.RequestMessage?.RequestUri?.Scheme!="https"||
                (response.Content.Headers.ContentLength is long length&&length!=ArchiveBytes))
                throw new InvalidDataException("Μη έγκυρο αρχείο κωδικοποιητή.");
            await using var input=await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var digest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using(var output=new FileStream(zip,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true)){
                var buffer=new byte[65536];
                long total=0;
                int percent=-1,read;
                while((read=await input.ReadAsync(buffer,token).ConfigureAwait(false))>0){
                    total+=read;
                    if(total>ArchiveBytes)throw new InvalidDataException("Μη έγκυρο μέγεθος αρχείου.");
                    digest.AppendData(buffer,0,read);
                    await output.WriteAsync(buffer.AsMemory(0,read),token).ConfigureAwait(false);
                    int next=(int)(total*100/ArchiveBytes);
                    if(next!=percent){percent=next;progress(percent);}
                }
                if(total!=ArchiveBytes||Convert.ToHexString(digest.GetHashAndReset())!=ArchiveHash)
                    throw new InvalidDataException("Ο έλεγχος SHA-256 του κωδικοποιητή απέτυχε.");
            }
            progress(100);
            Directory.CreateDirectory(libraries);
            using(var archive=ZipFile.OpenRead(zip)){
                string prefix=ArchiveRoot+"/bin/";
                foreach(var entry in archive.Entries){
                    if(!entry.FullName.StartsWith(prefix,StringComparison.Ordinal)||
                        entry.FullName!=prefix+entry.Name||!entry.Name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase))continue;
                    await using var source=entry.Open();
                    await using var target=new FileStream(Path.Combine(libraries,entry.Name),FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true);
                    await source.CopyToAsync(target,token).ConfigureAwait(false);
                }
            }
            if(!HasLibraries(libraries))throw new InvalidDataException("Λείπουν αρχεία του κωδικοποιητή.");
            token.ThrowIfCancellationRequested();
            // The verified directory only becomes visible once all DLLs are ready.
            if(Directory.Exists(InstallDirectory)){
                if(IsInstalled)return;
                string backup=Path.Combine(parent,"avc-incomplete-"+Guid.NewGuid().ToString("N"));
                Directory.Move(InstallDirectory,backup);
                try{Directory.Move(libraries,InstallDirectory);}
                catch{Directory.Move(backup,InstallDirectory);throw;}
                TryRemove(backup);
            }else Directory.Move(libraries,InstallDirectory);
        }finally{TryRemove(stage);}
    }

    static void TryRemove(string folder)
    {
        try{Directory.Delete(folder,true);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
}
