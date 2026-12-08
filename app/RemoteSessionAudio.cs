using System.Buffers.Binary;
using NAudio.Wave;

internal static class RemoteAudioWire
{
    internal const byte Marker=0xE2;
    internal const int Rate=16000,Samples=320,FrameBytes=1+Samples*2;
    internal static bool IsFrame(ReadOnlySpan<byte> payload)=>payload.Length==FrameBytes&&payload[0]==Marker;
}

internal sealed class RemoteAudioResampler(WaveFormat format,Action<byte[]> publish)
{
    static readonly Guid FloatSubFormat=new("00000003-0000-0010-8000-00aa00389b71");
    readonly bool floats=format.Encoding==WaveFormatEncoding.IeeeFloat||
        format is WaveFormatExtensible extended&&extended.SubFormat==FloatSubFormat;
    byte[] frame=new byte[RemoteAudioWire.FrameBytes];
    int written,phase,count;
    float sum;

    internal void Push(ReadOnlySpan<byte> source)
    {
        int bytes=format.BitsPerSample/8;
        if(bytes is <2 or >4||format.Channels<1||format.SampleRate<RemoteAudioWire.Rate||
            format.BlockAlign<format.Channels*bytes)return;
        for(int p=0;p+format.BlockAlign<=source.Length;p+=format.BlockAlign){
            float sample=0;
            for(int c=0;c<format.Channels;c++){
                var channel=source.Slice(p+c*bytes,bytes);
                sample+=floats&&bytes==4?BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(channel)):
                    bytes switch {
                        2=>BinaryPrimitives.ReadInt16LittleEndian(channel)/32768f,
                        3=>(channel[0]|channel[1]<<8|(sbyte)channel[2]<<16)/8388608f,
                        _=>BinaryPrimitives.ReadInt32LittleEndian(channel)/2147483648f
                    };
            }
            sum+=sample/format.Channels;count++;
            phase+=RemoteAudioWire.Rate;
            if(phase<format.SampleRate)continue;
            phase-=format.SampleRate;
            float mean=sum/count;
            short pcm=float.IsFinite(mean)?(short)(Math.Clamp(mean,-1f,1f)*32767):((short)0);
            BinaryPrimitives.WriteInt16LittleEndian(frame.AsSpan(1+written*2),pcm);
            sum=0;count=0;
            if(++written==RemoteAudioWire.Samples){
                frame[0]=RemoteAudioWire.Marker;
                publish(frame);frame=new byte[RemoteAudioWire.FrameBytes];written=0;
            }
        }
    }
}

internal sealed class RemoteAudioCapture : IDisposable
{
    readonly object gate=new();
    readonly Queue<byte[]> frames=new();
    Task transition=Task.CompletedTask;
    WasapiLoopbackCapture? device;
    bool enabled,disposed,started;

    internal bool IsActive {get{lock(gate)return enabled&&started;}}
    internal byte[]? Take(){lock(gate)return enabled&&frames.TryDequeue(out var result)?result:null;}

    internal void SetEnabled(bool value)
    {
        lock(gate){
            if(disposed||enabled==value)return;
            enabled=value;frames.Clear();
            Schedule();
        }
    }

    void Schedule()=>transition=transition.ContinueWith(_=>Reconcile(),CancellationToken.None,TaskContinuationOptions.None,TaskScheduler.Default);

    void Reconcile()
    {
        bool on;
        lock(gate)on=enabled&&!disposed;
        if(on&&device==null){
            try{
                var next=new WasapiLoopbackCapture();
                device=next;
                var resampler=new RemoteAudioResampler(next.WaveFormat,frame=>{
                    lock(gate){
                        if(!enabled||disposed||!ReferenceEquals(device,next))return;
                        if(frames.Count>=3)frames.Dequeue();
                        frames.Enqueue(frame);
                    }
                });
                next.DataAvailable+=(_,e)=>resampler.Push(e.Buffer.AsSpan(0,e.BytesRecorded));
                next.RecordingStopped+=(_,e)=>{
                    lock(gate){if(ReferenceEquals(device,next)){started=false;frames.Clear();}}
                    if(e.Exception!=null)StreamTrace.Write("System audio capture stopped: "+e.Exception.GetType().Name);
                };
                next.StartRecording();
                lock(gate)started=true;
            }catch(Exception ex){
                CloseDevice();
                StreamTrace.Write("System audio capture unavailable: "+ex.GetType().Name);
            }
        }else if(!on)CloseDevice();
    }

    void CloseDevice()
    {
        WasapiLoopbackCapture? active;
        lock(gate){active=device;device=null;started=false;frames.Clear();}
        try{active?.Dispose();}catch(Exception ex){StreamTrace.Write("System audio capture close: "+ex.GetType().Name);}
    }

    public void Dispose()
    {
        lock(gate){
            if(disposed)return;
            disposed=true;enabled=false;frames.Clear();
            Schedule();
        }
    }
}

internal sealed class RemoteAudioPlayback : IDisposable
{
    readonly object gate=new();
    readonly BufferedWaveProvider buffer=new(new WaveFormat(RemoteAudioWire.Rate,16,1)){
        BufferDuration=TimeSpan.FromMilliseconds(120),DiscardOnBufferOverflow=true
    };
    WasapiOut? output;
    bool enabled,disposed,attempted;
    int volume=100;

    internal void SetVolume(int percent){lock(gate)volume=Math.Clamp(percent,0,100);}
    internal void SetEnabled(bool value)
    {
        WasapiOut? stopped=null;
        lock(gate){
            if(disposed||value==enabled)return;
            enabled=value;attempted=false;buffer.ClearBuffer();
            if(!value){stopped=output;output=null;}
        }
        if(stopped!=null)_=Task.Run(()=>DisposeOutput(stopped));
    }

    internal void Accept(byte[] payload)
    {
        if(!RemoteAudioWire.IsFrame(payload))return;
        lock(gate){
            if(disposed||!enabled)return;
            if(output==null&&!attempted){
                attempted=true;
                try{
                    output=new WasapiOut(NAudio.CoreAudioApi.AudioClientShareMode.Shared,true,60);
                    output.Init(buffer);output.Play();
                }catch(Exception ex){
                    CloseOutput();
                    StreamTrace.Write("System audio playback unavailable: "+ex.GetType().Name);
                }
            }
            if(output==null||volume==0)return;
            if(buffer.BufferedBytes>3*RemoteAudioWire.Samples*2)buffer.ClearBuffer();
            if(volume!=100)
                for(int i=1;i<payload.Length;i+=2){
                    var sample=payload.AsSpan(i,2);
                    BinaryPrimitives.WriteInt16LittleEndian(sample,(short)(BinaryPrimitives.ReadInt16LittleEndian(sample)*volume/100));
                }
            buffer.AddSamples(payload,1,payload.Length-1);
        }
    }

    void CloseOutput()
    {
        var active=output;output=null;
        if(active!=null)DisposeOutput(active);
    }

    static void DisposeOutput(WasapiOut active)
    {
        try{active.Dispose();}catch(Exception ex){StreamTrace.Write("System audio playback close: "+ex.GetType().Name);}
    }

    public void Dispose()
    {
        lock(gate){
            if(disposed)return;
            disposed=true;enabled=false;buffer.ClearBuffer();
            CloseOutput();
        }
    }
}
