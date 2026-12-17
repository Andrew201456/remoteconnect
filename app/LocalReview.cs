// The only request is a fixed local reminder. It carries no program, command,
// or decision. A receipt only confirms delivery to the local UI.
internal static class LocalReviewNotice
{
    internal const int CooldownMs=60_000;
    internal const string Body="Αίτημα τοπικού ελέγχου UAC\nΑν εμφανιστεί προτροπή των Windows, έλεγξε την εφαρμογή και τον εκδότη. Εσύ αποφασίζεις εδώ.";
}

internal sealed partial class RemoteForm
{
    const string DisconnectHint="Κλείσε το παράθυρο για αποσύνδεση.";
    const string ReviewLabel="Αίτημα τοπικού ελέγχου UAC";

    bool IsReviewPeer(Session active)=>active.Host&&active.PeerId is { } id&&
        active.PeerKey is {Length:>0} key&&allowedPeers.TryGetValue(id,out var pinned)&&pinned==key;

    Task<bool> ShowLocalReviewAsync(Session active,Func<bool> current)=>InvokeAsync(()=>{
        if(session!=active||!accepted||!active.Authenticated||!active.LocalReview||!IsReviewPeer(active)||
            accessNotice is not AccessNoticeForm {IsDisposed:false,Visible:true} notice||
            notice.Controls["IncomingReview"] is not Label hint||!current())return false;
        notice.ShowReview(hint);
        AccessAudit.Record(active.PeerId,"UAC · Παραλαβή αιτήματος για τοπικό έλεγχο");
        try{appTray?.ShowBalloonTip(5000,ReviewLabel,LocalReviewNotice.Body,ToolTipIcon.Info);}
        catch(Exception ex){StreamTrace.Write("review notification unavailable: "+ex.GetType().Name);}
        return true;
    },active.Token);
}
