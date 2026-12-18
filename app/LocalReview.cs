// A fixed informational request. It cannot grant privileges, approve a Windows
// security prompt, or move remote input to the secure desktop.
internal static class LocalReviewNotice
{
    internal const int CooldownMs=60_000;
    internal const string Body="Ο απομακρυσμένος χρήστης ζητά έλεγχο UAC.\n\nΘέλεις να ελέγξεις το αίτημα τοπικά;\nΗ επιλογή «Ναι» ΔΕΝ εγκρίνει το UAC των Windows. Εάν εμφανιστεί προτροπή των Windows, πρέπει να την εγκρίνεις εσύ στον υπολογιστή σου.";
}

internal sealed partial class RemoteForm
{
    const string DisconnectHint="Κλείσε το παράθυρο για αποσύνδεση.";
    const string ReviewLabel="Αίτημα τοπικού ελέγχου UAC";

    // Injectable presentation only: the response never grants elevated access.
    internal Func<IWin32Window,DialogResult> LocalReviewDialog {get;set;}=static owner=>
        MessageBox.Show(owner,LocalReviewNotice.Body,ReviewLabel,
            MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2);

    bool IsReviewPeer(Session active)=>active.Host&&active.PeerId is { } id&&
        active.PeerKey is {Length:>0} key&&allowedPeers.TryGetValue(id,out var pinned)&&pinned==key;

    Task<bool> ShowLocalReviewAsync(Session active,Func<bool> current)=>InvokeAsync(()=>{
        if(session!=active||!accepted||!active.Authenticated||!active.LocalReview||!IsReviewPeer(active)||
            accessNotice is not AccessNoticeForm {IsDisposed:false} notice||!current())return false;
        // The confirmation is only shown on the local, interactive desktop.
        // Never reinterpret it as permission for remote secure-desktop input.
        AccessAudit.Record(active.PeerId,"UAC · Παραλαβή αιτήματος για τοπικό έλεγχο");
        if(notice.WindowState==FormWindowState.Minimized)notice.WindowState=FormWindowState.Normal;
        if(!notice.Visible)notice.Show();
        notice.Activate();
        var decision=LocalReviewDialog(notice);
        // This response acknowledges display only, not a UAC decision.
        AccessAudit.Record(active.PeerId,decision==DialogResult.Yes?
            "UAC · Ο τοπικός χρήστης επέλεξε να ελέγξει την προτροπή":
            "UAC · Ο τοπικός χρήστης αρνήθηκε τον έλεγχο");
        return session==active&&accepted&&!active.Token.IsCancellationRequested;
    },active.Token);
}
