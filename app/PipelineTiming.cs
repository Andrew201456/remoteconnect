using System.Diagnostics;
using System.Globalization;

internal readonly record struct CaptureTiming(string Backend,double SetupMs,double CaptureMs,double PrepareMs,double EncodeMs);

internal struct TimingSamples
{
    internal int Count { get; private set; }
    internal double Mean => Count==0?0:sum/Count;
    internal double Max { get; private set; }
    double sum;

    internal void Add(double milliseconds)
    {
        Count++;
        sum+=milliseconds;
        Max=Math.Max(Max,milliseconds);
    }

    internal string Take()
    {
        string summary=Count==0?"-":FormattableString.Invariant($"{Mean:F2}/{Max:F2}");
        this=default;
        return summary;
    }
}

internal sealed class StreamCpuMeter:IDisposable
{
    readonly Process process=Process.GetCurrentProcess();
    TimeSpan previousCpu;
    long previousAt;
    int previousGen2=GC.CollectionCount(2);
    internal double LastTotalCpuPercent {get;private set;}=-1;
    internal long WorkingSetMiB {get;private set;}
    internal int LastGen2Collections {get;private set;}

    // 100% is one logical core's worth of CPU time.
    internal string Sample()
    {
        try{
            long now=Stopwatch.GetTimestamp();
            var cpu=process.TotalProcessorTime;
            double corePercent=previousAt==0||previousAt==now?-1:100*(cpu-previousCpu).TotalMilliseconds/
                Stopwatch.GetElapsedTime(previousAt,now).TotalMilliseconds;
            LastTotalCpuPercent=corePercent<0?-1:corePercent/Math.Max(1,Environment.ProcessorCount);
            process.Refresh();WorkingSetMiB=process.WorkingSet64/(1024*1024);
            int gen2=GC.CollectionCount(2);LastGen2Collections=gen2-previousGen2;previousGen2=gen2;
            string result=corePercent<0?"-":corePercent.ToString("F0",CultureInfo.InvariantCulture);
            previousAt=now;
            previousCpu=cpu;
            return result;
        }catch(InvalidOperationException){return "-";}
        catch(System.ComponentModel.Win32Exception){return "-";}
    }

    public void Dispose()=>process.Dispose();
}
