using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

internal sealed class CapturePacer
{
    long deadline,interval;
    long slowUntil,severeUntil;

    internal static int MaxFps(int mode)=>mode==3?30:60;

    internal int TargetFps(int maximum,long now,long acknowledgmentDelay,int captureMs)
    {
        if(acknowledgmentDelay>=180||captureMs>22)slowUntil=now+1200;
        if(acknowledgmentDelay>=350||captureMs>42)severeUntil=now+1200;
        if(now<severeUntil)return Math.Min(maximum,20);
        return now<slowUntil?Math.Min(maximum,30):maximum;
    }

    internal long Remaining(long now)=>Math.Max(0,deadline-now);
    // Retry an empty DXGI poll without wasting a complete frame period.
    internal void RetryIdle(long now,long retryTicks)=>deadline=Math.Min(deadline,now+Math.Max(1,retryTicks));

    internal bool TryStart(long now,long period)
    {
        if(interval!=period){
            interval=period;
            deadline=0;
        }
        if(now<deadline)return false;
        // Keep the cadence through short scheduler delays, but never burst frames
        // after congestion or a slow capture.
        deadline=deadline==0||now-deadline>=period
            ?now+period
            :Math.Max(deadline+period,now+period*3/4);
        return true;
    }
}

// The capture pump runs in the background. A per-session timer avoids rounding
// a 60 FPS deadline up to the next coarse Windows scheduler tick.
internal sealed class CaptureWait : WaitHandle
{
    const uint HighResolution=0x2;
    const uint SynchronizeAndModify=0x00100002;
    static readonly TimeSpan PollInterval=TimeSpan.FromMilliseconds(2);
    static readonly TimeSpan MaxWait=TimeSpan.FromMilliseconds(8);
    readonly CancellationToken token;
    readonly WaitHandle[] handles;

    internal CaptureWait(CancellationToken token)
    {
        this.token=token;
        SafeWaitHandle=CreateWaitableTimerExW(0,null,HighResolution,SynchronizeAndModify);
        handles=[token.WaitHandle,this];
    }

    internal Task WaitAsync(long remaining=0)
    {
        token.ThrowIfCancellationRequested();
        TimeSpan delay=remaining>0?Stopwatch.GetElapsedTime(0,remaining):PollInterval;
        long due=-Math.Clamp(delay.Ticks,1,MaxWait.Ticks);
        if(SafeWaitHandle.IsInvalid||
            !SetWaitableTimer(SafeWaitHandle,ref due,0,0,0,false))
            return Task.Delay(PollInterval,token);
        WaitAny(handles);
        token.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern SafeWaitHandle CreateWaitableTimerExW(nint attributes,string? name,uint flags,uint access);

    [DllImport("kernel32.dll",ExactSpelling=true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetWaitableTimer(SafeWaitHandle timer,ref long due,int period,nint callback,nint state,
        [MarshalAs(UnmanagedType.Bool)] bool resume);
}
