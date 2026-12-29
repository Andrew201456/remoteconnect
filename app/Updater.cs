using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

internal enum UpdateStartup { Show, Tray, Paused }

internal static class Updater
{
    const string Repo="Andrew201456/remoteconnect";
    static readonly string[] PackageProducts=[Program.AppName,"FlameSupport","RemoteConnect"];
    const long MaxSize=180L*1024*1024;
    public static Version Current => Assembly.GetExecutingAssembly().GetName().Version!;
    public sealed record Release(Version Version,Uri Url,long Size,string Hash);
    static readonly HttpClient Http=new(){Timeout=TimeSpan.FromMinutes(5)};
    static Updater(){Http.DefaultRequestHeaders.UserAgent.ParseAdd(Program.AppName+"/1.0");}

    internal static Release? Parse(string json,Version installed)
    {
        using var doc=JsonDocument.Parse(json);
        var root=doc.RootElement;
        if(root.GetProperty("draft").GetBoolean()||root.GetProperty("prerelease").GetBoolean())
            throw new InvalidDataException("Μη έγκυρη έκδοση.");
        var tag=root.GetProperty("tag_name").GetString()!;
        if(!tag.StartsWith('v')||!Version.TryParse(tag[1..],out var v)||v.Build<0||v.Revision>=0||tag!="v"+v)
            throw new InvalidDataException("Μη έγκυρος αριθμός έκδοσης.");
        var version=new Version(v.Major,v.Minor,v.Build,0);
        if(version<=installed)return null;
        var assets=root.GetProperty("assets").EnumerateArray().ToArray();
        string asset=PackageProducts.Select(product=>product+".exe")
            .FirstOrDefault(name=>assets.Any(a=>a.GetProperty("name").GetString()==name))
            ??throw new InvalidDataException("Δεν βρέθηκε εκτελέσιμο για την ενημέρωση.");
        var file=assets.Single(a=>a.GetProperty("name").GetString()==asset);
        var url="https://github.com/"+Repo+"/releases/download/"+tag+"/"+asset;
        var digest=file.GetProperty("digest").GetString()??"";
        long size=file.GetProperty("size").GetInt64();
        if(file.GetProperty("browser_download_url").GetString()!=url||size<1||size>MaxSize||
           !digest.StartsWith("sha256:",StringComparison.Ordinal)||digest.Length!=71||!digest[7..].All(Uri.IsHexDigit))
            throw new InvalidDataException("Δεν επιβεβαιώθηκε η προέλευση του αρχείου.");
        return new(version,new Uri(url),size,digest[7..]);
    }

    internal static void Verify(string path,Release release)
    {
        using var file=File.OpenRead(path);
        if(file.Length!=release.Size||!Convert.ToHexString(SHA256.HashData(file)).Equals(release.Hash,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Ο έλεγχος SHA-256 απέτυχε.");
    }

    // 0..80 represents bytes verified; 90 means the digest and package
    // identity have passed. Only the restarted application proves completion.
    internal static async Task VerifyForInstallAsync(string path,Release release,Func<int,Task> progress,CancellationToken token)
    {
        await using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,true);
        if(file.Length!=release.Size)throw new InvalidDataException("Μη έγκυρο μέγεθος αρχείου.");
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await progress(0);
        byte[] buffer=new byte[128*1024];long total=0;int last=0;
        while(true){
            int read=await file.ReadAsync(buffer,token);
            if(read==0)break;
            hash.AppendData(buffer,0,read);total+=read;
            int value=(int)Math.Min(80,total*80/release.Size);
            if(value!=last){last=value;await progress(value);}
        }
        if(total!=release.Size||!Convert.ToHexString(hash.GetHashAndReset()).Equals(release.Hash,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Ο έλεγχος SHA-256 απέτυχε.");
    }

    internal static string InstallText(int percent)=>$"Εγκατάσταση · {percent}%";

    static bool IsAppExecutable(FileVersionInfo info)=>
        info.ProductName is { } product&&PackageProducts.Contains(product)&&
        (info.OriginalFilename==product+".exe"||info.OriginalFilename==product+".dll");

    static Process Launch(string path,params string[] args)
    {
        var info=new ProcessStartInfo(path){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(path)!};
        foreach(var arg in args)info.ArgumentList.Add(arg);
        return Process.Start(info)??throw new IOException("Αποτυχία εκκίνησης.");
    }

    internal static string DownloadText(Version version,long percent=0)=>
        $"Λήψη νέας έκδοσης v{version.ToString(3)} · {percent}%";

    internal static Release? ParseService(string json,Version appVersion)
    {
        using var doc=JsonDocument.Parse(json);
        var root=doc.RootElement;
        if(root.GetProperty("draft").GetBoolean()||root.GetProperty("prerelease").GetBoolean())
            throw new InvalidDataException("Μη έγκυρη έκδοση υπηρεσίας.");
        string tag="v"+appVersion.ToString(3);
        if(root.GetProperty("tag_name").GetString()!=tag)return null;
        const string asset="FlameDesk-Service-Setup.exe";
        var files=root.GetProperty("assets").EnumerateArray().Where(a=>a.GetProperty("name").GetString()==asset).ToArray();
        if(files.Length==0)return null;
        if(files.Length!=1)throw new InvalidDataException("Διπλό αρχείο υπηρεσίας.");
        var file=files[0];
        string url="https://github.com/"+Repo+"/releases/download/"+tag+"/"+asset;
        string digest=file.GetProperty("digest").GetString()??"";
        long size=file.GetProperty("size").GetInt64();
        if(file.GetProperty("browser_download_url").GetString()!=url||size<1||size>MaxSize||
            !digest.StartsWith("sha256:",StringComparison.Ordinal)||digest.Length!=71||!digest[7..].All(Uri.IsHexDigit))
            throw new InvalidDataException("Δεν επιβεβαιώθηκε το αρχείο της υπηρεσίας.");
        return new(appVersion,new Uri(url),size,digest[7..]);
    }

    static readonly SemaphoreSlim ManifestGate=new(1,1);
    static string? cachedManifest;
    static DateTimeOffset manifestExpires,manifestRetryAt;
    static Task<string>? manifestFlight;
    static async Task<string> FetchManifestAsync(CancellationToken token,bool refresh=false)
    {
        Task<string> flight;
        await ManifestGate.WaitAsync(token);
        try{
            var now=DateTimeOffset.UtcNow;
            if(!refresh&&cachedManifest!=null&&now<manifestExpires)return cachedManifest;
            if(manifestFlight==null||manifestFlight.IsCompleted)
                manifestFlight=ReadManifestAsync();
            flight=manifestFlight;
        }finally{ManifestGate.Release();}
        try{return await flight.WaitAsync(token);}
        catch(Exception ex) when(cachedManifest!=null&&!token.IsCancellationRequested){
            StreamTrace.Write("manifest refresh used the last good copy: "+ex.GetType().Name);
            return cachedManifest;
        }
    }

    static async Task<string> ReadManifestAsync()
    {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var request=new HttpRequestMessage(HttpMethod.Get,
            "https://remoteconnect.asmylonas8.workers.dev/updates/latest");
        using var response=await Http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,timeout.Token);
        if((int)response.StatusCode==429||response.StatusCode==System.Net.HttpStatusCode.Forbidden||response.StatusCode==System.Net.HttpStatusCode.ServiceUnavailable){
            manifestRetryAt=response.Headers.RetryAfter?.Date??(DateTimeOffset.UtcNow+(response.Headers.RetryAfter?.Delta??TimeSpan.FromMinutes(2)));
            if(response.Headers.TryGetValues("X-RateLimit-Reset",out var resets)&&long.TryParse(resets.FirstOrDefault(),out long reset)&&reset>0&&reset<253402300799L)
                manifestRetryAt=DateTimeOffset.FromUnixTimeSeconds(reset).AddSeconds(5)>manifestRetryAt?DateTimeOffset.FromUnixTimeSeconds(reset).AddSeconds(5):manifestRetryAt;
            throw new IOException("Ο διακομιστής ενημερώσεων δεν είναι προσωρινά διαθέσιμος. Δοκίμασε αργότερα.");
        }
        response.EnsureSuccessStatusCode();
        string body=await response.Content.ReadAsStringAsync(timeout.Token);
        cachedManifest=body;
        manifestExpires=DateTimeOffset.UtcNow.AddMinutes(15);
        manifestRetryAt=default;
        return body;
    }

    public static async Task<Release?> CheckAsync(CancellationToken token,bool refresh=false)=>
        (await CheckPairAsync(token,refresh)).App;

    internal static async Task<(Release? App,Release? Service)> CheckPairAsync(CancellationToken token,bool refresh=false){
        string manifest=await FetchManifestAsync(token,refresh);
        var app=Parse(manifest,Current);
        return (app,ParseService(manifest,app?.Version??Current));
    }

    internal static async Task<(Release? App,Release? Service)> CheckLocalAsync(CancellationToken token){
        string manifest=await FetchManifestAsync(token);
        var app=Parse(manifest,Current);
        return (app,ParseService(manifest,app?.Version??Current));
    }

    // Inno Setup pads version-resource strings with spaces. Normalize only
    // that padding, while requiring the exact product identity and binary version.
    internal static bool IsServiceInstallerMetadata(string? productName,Version fileVersion,Version expectedVersion)=>
        string.Equals(productName?.TrimEnd(' '),"FlameDesk Session Service",StringComparison.Ordinal)&&fileVersion==expectedVersion;

    // Only the explicit local update workflow calls this. Remote/tray updates
    // retain their existing non-elevated executable replacement path.
    internal static async Task<bool> InstallServiceAsync(Release release,Action<string> report,CancellationToken token){
        if(release.Version!=Current)throw new InvalidDataException("Η υπηρεσία πρέπει να αντιστοιχεί στην εγκατεστημένη έκδοση.");
        string dir=Path.Combine(Path.GetTempPath(),"FlameDesk-service-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string file=Path.Combine(dir,"FlameDesk-Service-Setup.exe");
        try{
            report("Λήψη υπηρεσίας Windows · 0%");
            using var response=await Http.GetAsync(release.Url,HttpCompletionOption.ResponseHeadersRead,token);
            response.EnsureSuccessStatusCode();
            if(response.RequestMessage?.RequestUri?.Scheme!="https")throw new InvalidDataException();
            await using(var input=await response.Content.ReadAsStreamAsync(token))
            await using(var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true)){
                byte[] buffer=new byte[65536];long total=0;int last=0,read;
                while((read=await input.ReadAsync(buffer,token))>0){
                    total+=read;
                    if(total>release.Size)throw new InvalidDataException();
                    await output.WriteAsync(buffer.AsMemory(0,read),token);
                    int percent=(int)(total*100/release.Size);
                    if(percent!=last){last=percent;report($"Λήψη υπηρεσίας Windows · {percent}%");}
                }
            }
            report("Επαλήθευση υπηρεσίας Windows…");
            // Hold the verified file read-only through launch, and do not use
            // an arbitrary path or arguments supplied by the remote peer.
            using var verified=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(verified.Length!=release.Size||!Convert.ToHexString(await SHA256.HashDataAsync(verified,token))
                .Equals(release.Hash,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Ο έλεγχος SHA-256 της υπηρεσίας απέτυχε.");
            var info=FileVersionInfo.GetVersionInfo(file);
            var fileVersion=new Version(info.FileMajorPart,info.FileMinorPart,info.FileBuildPart,info.FilePrivatePart);
            if(!IsServiceInstallerMetadata(info.ProductName,fileVersion,release.Version)){
                StreamTrace.Write($"service installer metadata mismatch: product='{info.ProductName}' file_version={fileVersion} expected={release.Version}");
                throw new InvalidDataException("Λανθασμένη έκδοση installer υπηρεσίας.");
            }
            token.ThrowIfCancellationRequested();
            report("Εγκατάσταση υπηρεσίας Windows · Έγκριση διαχειριστή…");
            try{
                using var process=Process.Start(new ProcessStartInfo(file){
                    UseShellExecute=true,Verb="runas",WorkingDirectory=dir,
                    Arguments="/VERYSILENT /SUPPRESSMSGBOXES /NORESTART"
                })??throw new IOException("Δεν ξεκίνησε η εγκατάσταση υπηρεσίας.");
                // Do not kill an elevated installer while it is modifying SCM.
                await process.WaitForExitAsync();
                if(process.ExitCode!=0)throw new IOException("Η εγκατάσταση υπηρεσίας απέτυχε ("+process.ExitCode+").");
            }catch(System.ComponentModel.Win32Exception ex)when(ex.NativeErrorCode==1223){return false;}
            return WindowsSessionServiceStatus.InstalledVersion() is { } installed&&installed>=release.Version;
        }finally{
            try{Directory.Delete(dir,true);}catch{}
        }
    }

    public static async Task<bool> InstallAsync(Release release,Action<string> report,CancellationToken token,
        UpdateStartup startup=UpdateStartup.Show,Func<Task<bool>>? beforeApply=null,Func<int,Task>? downloadProgress=null,
        Func<int,Task>? installProgress=null)
    {
        token.ThrowIfCancellationRequested();
        string target=Environment.ProcessPath!;
        string stage=target+".rc-"+Guid.NewGuid().ToString("N")+".exe";
        bool started=false,created=false;
        try{
            report(DownloadText(release.Version));
            using var response=await Http.GetAsync(release.Url,HttpCompletionOption.ResponseHeadersRead,token);
            response.EnsureSuccessStatusCode();
            if(response.RequestMessage?.RequestUri?.Scheme!="https")throw new InvalidDataException();
            await using var input=await response.Content.ReadAsStreamAsync(token);
            await using(var output=new FileStream(stage,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true)){
                created=true;
                var buffer=new byte[65536];long total=0;
                int last=0;
                int read;
                while((read=await input.ReadAsync(buffer,token))>0){
                    total+=read;
                    if(total>release.Size)throw new InvalidDataException();
                    await output.WriteAsync(buffer.AsMemory(0,read),token);
                    int percent=(int)(total*100/release.Size);
                    if(percent==last)continue;
                    last=percent;
                    report(DownloadText(release.Version,percent));
                    if(downloadProgress!=null)await downloadProgress(percent);
                }
            }
            async Task ReportInstall(int percent){
                report(InstallText(percent));
                if(installProgress!=null)await installProgress(percent);
            }
            await VerifyForInstallAsync(stage,release,ReportInstall,token);
            var info=FileVersionInfo.GetVersionInfo(stage);
            if(!IsAppExecutable(info)||new Version(info.FileMajorPart,info.FileMinorPart,info.FileBuildPart,info.FilePrivatePart)!=release.Version)
                throw new InvalidDataException("Το αρχείο δεν αντιστοιχεί στην έκδοση.");
            await ReportInstall(90);
            token.ThrowIfCancellationRequested();
            if(beforeApply!=null&&!await beforeApply())return false;
            token.ThrowIfCancellationRequested();
            LaunchForUpdate(stage,"--apply-update",release.Hash,startup);
            started=true;
            return true;
        }finally{if(created&&!started)TryDelete(stage);}
    }

    static void TryDelete(string path){try{File.Delete(path);}catch{}}
    static void WaitForExit(int pid){
        try{using var parent=Process.GetProcessById(pid);if(!parent.WaitForExit(30000))throw new IOException($"Κλείσε το {Program.AppName} και δοκίμασε ξανά.");}
        catch(ArgumentException){} // The parent already exited.
    }
    static void RetryFileOperation(Action operation)
    {
        long deadline=Environment.TickCount64+30000;
        while(true){
            try{operation();return;}
            catch(IOException)when(Environment.TickCount64<deadline){Thread.Sleep(250);}
            catch(UnauthorizedAccessException)when(Environment.TickCount64<deadline){Thread.Sleep(250);}
        }
    }

    internal static void Replace(string source,string target,string hash,Action restart)
    {
        // Avoid ReplaceFileW (ERROR_UNABLE_TO_REMOVE_REPLACED) and a fixed,
        // possibly locked backup. Never delete the installed program first.
        string suffix=Guid.NewGuid().ToString("N");
        string temp=target+".new-"+suffix,backup=target+".rollback-"+suffix;
        bool originalMoved=false,newInstalled=false;
        try{
            File.Copy(source,temp,false);
            using(var input=File.OpenRead(temp))
                if(!Convert.ToHexString(SHA256.HashData(input)).Equals(hash,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
            RetryFileOperation(()=>File.Move(target,backup));
            originalMoved=true;
            RetryFileOperation(()=>File.Move(temp,target));
            newInstalled=true;
            RefreshIcon(target);
            restart();
        }catch{
            if(originalMoved){
                // If installation or launch failed, restore the original.
                // Keep the unique rollback file on disk if recovery itself fails.
                if(newInstalled)RetryFileOperation(()=>File.Move(target,temp));
                RetryFileOperation(()=>File.Move(backup,target));
            }
            throw;
        }finally{TryDelete(temp);}
        try{File.Move(backup,target+".previous",true);}
        catch(Exception ex){StreamTrace.Write("update backup preserved: "+ex.GetType().Name);}
    }
    // Notify Explorer that the executable icon has changed; shortcuts retain their target.
    static void RefreshIcon(string path){try{SHChangeNotify(0x00002000,0x0005,path,IntPtr.Zero);}catch{}}
    [System.Runtime.InteropServices.DllImport("shell32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    static extern void SHChangeNotify(uint eventId,uint flags,string? item,IntPtr other);
    static void LaunchForUpdate(string path,string command,string argument,UpdateStartup startup)
    {
        string pid=Environment.ProcessId.ToString();
        using var launch=startup==UpdateStartup.Show?Launch(path,command,pid,argument):
            Launch(path,command,pid,argument,startup==UpdateStartup.Tray?"tray":"paused");
    }

    static UpdateStartup ParseStartup(string[] args)=>args.Length==3?UpdateStartup.Show:args[3] switch {
        "tray"=>UpdateStartup.Tray,
        "paused"=>UpdateStartup.Paused,
        _=>throw new InvalidDataException("Μη έγκυρη εκκίνηση ενημέρωσης.")
    };

    public static bool Handle(string[] args,out UpdateStartup? updated)
    {
        updated=null;
        string self=Environment.ProcessPath!;
        if(args.Length is 3 or 4&&args[0]=="--apply-update"){
            var startup=ParseStartup(args);
            int split=self.LastIndexOf(".rc-",StringComparison.Ordinal);
            string? target=null;
            bool parentExited=false;
            try{
                if(split<0||!self.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||
                    !Guid.TryParseExact(self[(split+4)..^4],"N",out var id))throw new InvalidDataException();
                target=self[..split];
                if(!target.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||!IsAppExecutable(FileVersionInfo.GetVersionInfo(target)))
                    throw new InvalidDataException();
                WaitForExit(int.Parse(args[1]));
                parentExited=true;
                // Serialize replacement with interactive startup. Do not hold
                // the mutex when launching the new app.
                using var mutex=new Mutex(false,@"Local\FlameSupport.Interactive.v1");
                bool owned=false;
                try{
                    try{owned=mutex.WaitOne(TimeSpan.FromSeconds(30));}catch(AbandonedMutexException){owned=true;}
                    if(!owned)throw new IOException($"Το {Program.AppName} παραμένει ανοιχτό.");
                    Replace(self,target,args[2],()=>{
                        mutex.ReleaseMutex();owned=false;
                        LaunchForUpdate(target,"--updated",id.ToString("N"),startup);
                    });
                }finally{if(owned)mutex.ReleaseMutex();}
            }catch(Exception ex){
                StreamTrace.Write($"update apply failed 0x{ex.HResult:X8}: {ex.Message}");
                if(startup==UpdateStartup.Tray){
                    // Replacement rolled back. Bring the listener back without retrying installation.
                    if(parentExited&&target!=null&&File.Exists(target)){
                        try{LaunchForUpdate(target,"--updated",self[(split+4)..^4],startup);}
                        catch(Exception restartError){StreamTrace.Write($"update recovery failed: {restartError.GetType().Name}");}
                    }
                }else{
                    MessageBox.Show($"Η ενημέρωση δεν ολοκληρώθηκε. Κλείσε το {Program.AppName} και δοκίμασε ξανά.\n\n"+ex.Message,
                        Program.AppName,MessageBoxButtons.OK,MessageBoxIcon.Warning);
                }
            }
            return true;
        }
        if(args.Length is 3 or 4&&args[0]=="--updated"&&int.TryParse(args[1],out int pid)&&Guid.TryParseExact(args[2],"N",out var key)){
            updated=ParseStartup(args);
            _=Task.Run(()=>{try{WaitForExit(pid);TryDelete(self+".rc-"+key.ToString("N")+".exe");}catch{}});
        }
        return false;
    }
}
