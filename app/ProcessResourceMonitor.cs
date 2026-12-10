using System.Runtime.InteropServices;

// Independent background sampler: slow or unavailable Windows counters must
// never block the UI, video encoder or decoder.
internal sealed record AppResourceSnapshot(double? CpuPercent,double? GpuPercent,long? RamMiB);
internal sealed class ProcessResourceMonitor:IDisposable
{
    readonly CancellationTokenSource stop=new();
    readonly Task worker;
    AppResourceSnapshot current=new(null,null,null);
    int disposed;
    internal AppResourceSnapshot Current=>Volatile.Read(ref current);
    internal ProcessResourceMonitor()
    {
        var token=stop.Token;
        worker=Task.Run(async ()=>{
            using var cpu=new StreamCpuMeter();
            using var gpu=new ProcessGpuMeter();
            try{
                while(!token.IsCancellationRequested){
                    cpu.Sample();
                    double? gpuPercent=gpu.Sample();
                    Volatile.Write(ref current,new(cpu.LastTotalCpuPercent>=0?cpu.LastTotalCpuPercent:null,
                        gpuPercent,cpu.WorkingSetMiB>0?cpu.WorkingSetMiB:null));
                    await Task.Delay(1000,token).ConfigureAwait(false);
                }
            }catch(OperationCanceledException)when(token.IsCancellationRequested){}
        });
    }
    public void Dispose()
    {
        if(Interlocked.Exchange(ref disposed,1)!=0)return;
        stop.Cancel();
        _=worker.ContinueWith(t=>{_ = t.Exception;stop.Dispose();},TaskScheduler.Default);
    }
}

// Windows GPU Engine utilization, scoped strictly to this process ID.
// Like Task Manager, display the busiest engine rather than adding unrelated
// engine percentages. Unsupported counters yield null, never a fake 0%.
internal sealed class ProcessGpuMeter:IDisposable
{
    const uint MoreData=0x800007D2,FormatDouble=0x00000200;
    readonly string prefix="pid_"+Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture)+"_";
    nint query,counter;
    bool primed;
    long nextRetry;
    [StructLayout(LayoutKind.Sequential)]
    struct CounterInfoHeader
    {
        public uint Length,Type,Version,Status;
        public int Scale,DefaultScale;
        public nuint UserData,QueryUserData;
        public nint FullPath;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct CounterValue
    {
        public uint Status;
        public double Value;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct CounterItem
    {
        public nint Name;
        public CounterValue Value;
    }

    bool Open()
    {
        if(PdhOpenQueryW(null,0,out query)!=0)return false;
        if(PdhAddEnglishCounterW(query,@"\GPU Engine(*)\Utilization Percentage",0,out var english)!=0)return false;
        // Resolve the localized wildcard path, then add it using PdhAddCounter.
        // This keeps Windows counters working with non-English display languages.
        uint length=0;
        if(PdhGetCounterInfoW(english,false,ref length,0)!=MoreData||length==0||length>65536)return false;
        nint buffer=Marshal.AllocHGlobal((int)length);
        try{
            if(PdhGetCounterInfoW(english,false,ref length,buffer)!=0)return false;
            string? path=Marshal.PtrToStringUni(Marshal.PtrToStructure<CounterInfoHeader>(buffer).FullPath);
            if(string.IsNullOrEmpty(path))return false;
            PdhRemoveCounter(english);
            return PdhAddCounterW(query,path,0,out counter)==0;
        }finally{Marshal.FreeHGlobal(buffer);}
    }

    internal double? Sample()
    {
        try{
            if(counter==0){
                if(Environment.TickCount64<nextRetry)return null;
                if(!Open()){Dispose();nextRetry=Environment.TickCount64+15000;return null;}
            }
            if(PdhCollectQueryData(query)!=0){Dispose();nextRetry=Environment.TickCount64+15000;return null;}
            if(!primed){primed=true;return null;}
            uint bytes=0,count=0;
            if(PdhGetFormattedCounterArrayW(counter,FormatDouble,ref bytes,ref count,0)!=MoreData||
                bytes==0||bytes>8*1024*1024)return null;
            nint buffer=Marshal.AllocHGlobal((int)bytes);
            try{
                if(PdhGetFormattedCounterArrayW(counter,FormatDouble,ref bytes,ref count,buffer)!=0)return null;
                int stride=Marshal.SizeOf<CounterItem>();
                if(count>bytes/(uint)stride)return null;
                double best=0;bool valid=false;
                for(int i=0;i<(int)count;i++){
                    var item=Marshal.PtrToStructure<CounterItem>(buffer+i*stride);
                    if(item.Value.Status>1||!double.IsFinite(item.Value.Value))continue;
                    valid=true;
                    string? name=Marshal.PtrToStringUni(item.Name);
                    if(name?.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)==true)
                        best=Math.Max(best,Math.Clamp(item.Value.Value,0,100));
                }
                return valid?best:null;
            }finally{Marshal.FreeHGlobal(buffer);}
        }catch(Exception ex) when(ex is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception){
            Dispose();nextRetry=Environment.TickCount64+15000;return null;
        }
    }

    public void Dispose()
    {
        if(query!=0)PdhCloseQuery(query);
        query=counter=0;primed=false;
    }

    [DllImport("pdh.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern uint PdhOpenQueryW(string? source,nuint data,out nint query);
    [DllImport("pdh.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern uint PdhAddEnglishCounterW(nint query,string path,nuint data,out nint counter);
    [DllImport("pdh.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern uint PdhAddCounterW(nint query,string path,nuint data,out nint counter);
    [DllImport("pdh.dll",ExactSpelling=true)]
    static extern uint PdhRemoveCounter(nint counter);
    [DllImport("pdh.dll",ExactSpelling=true)]
    static extern uint PdhCloseQuery(nint query);
    [DllImport("pdh.dll",ExactSpelling=true)]
    static extern uint PdhCollectQueryData(nint query);
    [DllImport("pdh.dll",ExactSpelling=true)]
    static extern uint PdhGetCounterInfoW(nint counter,[MarshalAs(UnmanagedType.Bool)]bool explain,ref uint bytes,nint buffer);
    [DllImport("pdh.dll",ExactSpelling=true)]
    static extern uint PdhGetFormattedCounterArrayW(nint counter,uint format,ref uint bytes,ref uint count,nint buffer);
}
