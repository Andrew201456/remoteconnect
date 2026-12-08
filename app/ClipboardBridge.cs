using System.Runtime.InteropServices;
using System.Text;

// Text-only encrypted packets fit the viewer's existing 4096-byte relay limit.
// Fragments may interleave with image/control packets, never with another clipboard transfer.
internal sealed class ClipboardWire : IDisposable
{
    internal const byte Marker=0xF6;
    internal const int MaxBytes=128*1024;
    const int Chunk=3800;
    static readonly UTF8Encoding Utf8=new(false,true);
    MemoryStream? pending;
    internal static IEnumerable<byte[]> Split(string text)
    {
        if(Utf8.GetByteCount(text)>MaxBytes)yield break;
        var bytes=Utf8.GetBytes(text);
        if(bytes.Length==0)yield break;
        for(int i=0;i<bytes.Length;i+=Chunk){
            int n=Math.Min(Chunk,bytes.Length-i);
            var part=new byte[n+2];part[0]=Marker;
            part[1]=(byte)((i==0?1:0)|(i+n==bytes.Length?2:0));
            Buffer.BlockCopy(bytes,i,part,2,n);yield return part;
        }
    }
    internal string? Add(byte[] part)
    {
        if(part.Length<3||part.Length>Chunk+2||part[0]!=Marker||part[1]>3)throw new InvalidDataException("Invalid clipboard packet.");
        bool start=(part[1]&1)!=0,end=(part[1]&2)!=0;
        if(start){if(pending!=null)throw new InvalidDataException();pending=new MemoryStream();}
        if(pending==null||pending.Length+part.Length-2>MaxBytes)throw new InvalidDataException("Clipboard size limit.");
        pending.Write(part,2,part.Length-2);
        if(!end)return null;
        try{return Utf8.GetString(pending.ToArray());}finally{Dispose();}
    }
    public void Dispose(){pending?.Dispose();pending=null;}
}

// Runs on the STA UI thread. Observe only new clipboard changes during a session;
// do not read/send the clipboard that existed before connection. Remote writes
// update the sequence baseline so they are not echoed back to the sender.
internal sealed class ClipboardBridge : IDisposable
{
    readonly Session session;
    uint sequence=GetClipboardSequenceNumber();
    string? pendingRemote;
    Task? sending;
    bool closed;
    internal ClipboardBridge(Session session){this.session=session;}

    internal void ApplyRemote(string text)
    {
        if(closed||session.Token.IsCancellationRequested)return;
        pendingRemote=text;
        TryApplyRemote();
    }
    bool TryApplyRemote()
    {
        if(pendingRemote==null)return true;
        try{
            Clipboard.SetText(pendingRemote,TextDataFormat.UnicodeText);
            sequence=GetClipboardSequenceNumber();pendingRemote=null;return true;
        }catch(ExternalException){return false;}
        catch(ArgumentException){pendingRemote=null;return true;}
    }

    internal bool TryApplyRemoteImage(Bitmap image)
    {
        if(closed||session.Token.IsCancellationRequested)return false;
        try{
            var data=new DataObject();
            data.SetImage(image);
            Clipboard.SetDataObject(data,copy:true,retryTimes:1,retryDelay:0);
            sequence=GetClipboardSequenceNumber();
            pendingRemote=null;
            return true;
        }catch(ExternalException){return false;}
    }

    internal async Task FlushAsync()
    {
        if(closed||session.Token.IsCancellationRequested)return;
        if(!TryApplyRemote())return;
        if(sending is {IsCompleted:false} active){
            await active;
            if(closed||session.Token.IsCancellationRequested)return;
        }
        uint current=GetClipboardSequenceNumber();
        if(current==sequence)return;
        try{
            string? text=Clipboard.ContainsText(TextDataFormat.UnicodeText)?Clipboard.GetText(TextDataFormat.UnicodeText):null;
            if(current!=GetClipboardSequenceNumber())return;
            sequence=current;
            if(string.IsNullOrEmpty(text)||Encoding.UTF8.GetByteCount(text)>ClipboardWire.MaxBytes)return;
            sending=SendAsync(text);
            await sending;
        }catch(ExternalException){}catch(ArgumentException){}
    }
    async Task SendAsync(string text)
    {
        try{await session.SendClipboardAsync(text);}catch(OperationCanceledException){}
        catch(Exception){/* Clipboard failure must not end screen streaming. */}
    }
    public void Dispose(){closed=true;pendingRemote=null;}
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
}
