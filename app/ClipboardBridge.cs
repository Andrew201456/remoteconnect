using System.Runtime.InteropServices;
using System.Collections.Specialized;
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
    internal const string FileSettingLabel="Αρχεία με αντιγραφή και επικόλληση";
    internal const string FileSharingHint="Ενεργοποίησε τα αρχεία και στα δύο PC και κάνε νέα σύνδεση.";
    internal const string FileSharingWaiting="Ενεργοποίησε τα αρχεία και στο άλλο PC.";
    internal const string PreferredDropEffect="Preferred DropEffect";
    readonly Session session;
    readonly Action<string> fileNotice;
    uint sequence=GetClipboardSequenceNumber();
    uint remoteSequence;
    Task? sending;
    Task<bool>? sendingFiles;
    uint fileSequence, remoteFileSequence;
    bool closed;
    internal ClipboardBridge(Session session,Action<string> fileNotice)
    {this.session=session;this.fileNotice=fileNotice;}

    internal bool TryApplyRemoteText(string text,uint before)
    {
        if(closed||session.Token.IsCancellationRequested||GetClipboardSequenceNumber()!=before)return false;
        try{
            // CF_UNICODETEXT, not simulated typing or a locale-dependent ANSI format.
            var data=new DataObject();
            data.SetText(text,TextDataFormat.UnicodeText);
            Clipboard.SetDataObject(data,copy:true,retryTimes:1,retryDelay:0);
            sequence=remoteSequence=GetClipboardSequenceNumber();
            return true;
        }catch(ExternalException){return false;}
        catch(ArgumentException){return false;}
    }

    internal bool TryApplyRemoteImage(Bitmap image)
    {
        if(closed||session.Token.IsCancellationRequested)return false;
        try{
            var data=new DataObject();
            data.SetImage(image);
            Clipboard.SetDataObject(data,copy:true,retryTimes:1,retryDelay:0);
            sequence=remoteSequence=GetClipboardSequenceNumber();
            return true;
        }catch(ExternalException){return false;}
    }

    internal bool TryApplyRemoteFiles(IReadOnlyList<string> paths,uint before)
    {
        if(closed||session.Token.IsCancellationRequested||GetClipboardSequenceNumber()!=before)return false;
        try{
            var list=new StringCollection();
            list.AddRange(paths.ToArray());
            var data=new DataObject();
            data.SetFileDropList(list);
            using var effect=new MemoryStream([1,0,0,0]); // DROPEFFECT_COPY
            data.SetData(PreferredDropEffect,false,effect);
            Clipboard.SetDataObject(data,copy:true,retryTimes:1,retryDelay:0);
            sequence=remoteSequence=remoteFileSequence=GetClipboardSequenceNumber();
            return true;
        }catch(ExternalException){return false;}
    }

    // Keep keyboard forwarding responsive while network transfer is still running.
    internal bool FilePasteBlocked()
    {
        if(!session.ClipboardFiles)return false;
        _=FlushAsync();
        uint current=GetClipboardSequenceNumber();
        if(current!=0&&current==remoteFileSequence)return false;
        if(current==fileSequence&&sendingFiles is { } transfer){
            if(transfer.IsCompletedSuccessfully&&transfer.Result)return false;
            fileNotice(transfer.IsCompleted
                ?"Τα αρχεία δεν μεταφέρθηκαν. Κάνε ξανά αντιγραφή."
                :"Η μεταφορά αρχείων συνεχίζεται. Δοκίμασε ξανά μόλις ολοκληρωθεί.");
        }else{
            fileNotice("Αντέγραψε ξανά τα αρχεία όσο η σύνδεση είναι ενεργή.");
        }
        return true;
    }

    internal async Task FlushAsync(bool explicitTextPaste=false)
    {
        if(closed||session.Token.IsCancellationRequested)return;
        if(sending is {IsCompleted:false} active){
            await active;
            if(closed||session.Token.IsCancellationRequested)return;
        }
        uint current=GetClipboardSequenceNumber();
        // A deliberate paste may send local text copied before connecting,
        // or retry a local copy. Do not echo text received from the other PC.
        if(current==sequence&&(!explicitTextPaste||current==remoteSequence))return;
        try{
            if(Clipboard.ContainsFileDropList()){
                if(current==sequence)return;
                if(!session.ClipboardFiles){
                    sequence=current;
                    StreamTrace.Write($"clipboard file copy blocked: permission not negotiated live_opt_in={session.ClipboardFileOptIn}");
                    fileNotice(session.ClipboardFileOptIn?FileSharingWaiting:FileSharingHint);
                    return;
                }
                if(sendingFiles is {IsCompleted:false})return;
                string[] paths=Clipboard.GetFileDropList().Cast<string>().ToArray();
                if(current!=GetClipboardSequenceNumber())return;
                sequence=fileSequence=current;
                sendingFiles=SendFilesAsync(paths,current);
                return;
            }
            string? text=Clipboard.ContainsText(TextDataFormat.UnicodeText)?Clipboard.GetText(TextDataFormat.UnicodeText):null;
            if(current!=GetClipboardSequenceNumber())return;
            sequence=current;
            if(string.IsNullOrEmpty(text)||Encoding.UTF8.GetByteCount(text)>ClipboardWire.MaxBytes)return;
            sending=SendAsync(text);
            await sending;
        }catch(ExternalException){}catch(ArgumentException){}
    }

    async Task<bool> SendFilesAsync(string[] paths,uint current)
    {
        string message;
        bool ready=false;
        try{
            if(DesktopAvailabilityCheck.Read()!=DesktopAvailability.Interactive){
                StreamTrace.Write("clipboard file copy blocked: desktop unavailable");
                return false;
            }
            StreamTrace.Write($"clipboard file copy detected count={paths.Length} host={session.Host}");
            fileNotice("Μεταφορά αρχείων…");
            var files=await Task.Run(()=>ClipboardFileBundle.Pack(paths,session.Token),session.Token);
            if(closed||GetClipboardSequenceNumber()!=current||
                DesktopAvailabilityCheck.Read()!=DesktopAvailability.Interactive){
                StreamTrace.Write("clipboard file copy cancelled: source clipboard or desktop changed");
                return false;
            }
            ready=await session.SendClipboardFilesAsync(files,session.Token);
            message=ready?"Τα αρχεία είναι έτοιμα για επικόλληση στο άλλο PC."
                :"Τα αρχεία δεν μεταφέρθηκαν. Κάνε ξανά αντιγραφή.";
        }catch(OperationCanceledException)when(session.Token.IsCancellationRequested){return false;}
        catch(InvalidDataException){StreamTrace.Write("clipboard file copy blocked: unsupported file type, count or size");message="Επίλεξε έως 16 αρχεία από τοπικό δίσκο, έως 12 MB συνολικά.";}
        catch(Exception ex){
            StreamTrace.Write($"Clipboard file send failed: {ex.GetType().Name}");
            message="Τα αρχεία δεν μεταφέρθηκαν. Κάνε ξανά αντιγραφή.";
        }
        if(!closed&&current==GetClipboardSequenceNumber())fileNotice(message);
        return ready;
    }
    async Task SendAsync(string text)
    {
        try{await session.SendClipboardAsync(text);}catch(OperationCanceledException){}
        catch(Exception){/* Clipboard failure must not end screen streaming. */}
    }
    public void Dispose(){closed=true;}
    [DllImport("user32.dll")] internal static extern uint GetClipboardSequenceNumber();
}
