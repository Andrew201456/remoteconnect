// The only request is a fixed local reminder. It carries no program, command,
// or decision. A receipt means the reminder was displayed, never consent.
internal static class LocalReviewNotice
{
    internal const int CooldownMs=60_000;
    internal const string Body="Αίτημα τοπικού ελέγχου UAC\nΑν εμφανιστεί προτροπή των Windows, έλεγξε την εφαρμογή και τον εκδότη. Εσύ αποφασίζεις εδώ.";
}

internal sealed partial class RemoteForm
{
    const string DisconnectHint="Κλείσε το παράθυρο για αποσύνδεση.";
    const string ReviewLabel="Αίτημα τοπικής έγκρισης UAC";
    readonly ActionButton reviewButton=new(){
        Name="SessionLocalReview",Text="UAC",AccessibleName=ReviewLabel,
        AutoSize=false,Glyph=ButtonGlyph.ReviewShield
    };
    long nextLocalReview;

    bool IsReviewPeer(Session active)=>active.Host&&active.PeerId is { } id&&
        active.PeerKey is {Length:>0} key&&allowedPeers.TryGetValue(id,out var pinned)&&pinned==key;

    void RefreshReviewButton()
    {
        bool supported=CanControl&&session is {LocalReview:true,DesktopStatus:true};
        bool ready=supported&&latestDesktop?.Desktop is {Available:true,Epoch:>0} state&&
            state.Epoch==presentedDesktopEpoch;
        bool cooling=Environment.TickCount64<nextLocalReview;
        reviewButton.Enabled=ready&&!cooling;
        string detail=!supported?"Χρειάζεται ενημέρωση και στα δύο PC και έγκριση του ID σου στο άλλο PC.":
            !ready?"Περίμενε να εμφανιστεί η επιφάνεια εργασίας.":
            cooling?"Μπορείς να στείλεις μία ειδοποίηση ανά λεπτό.":
            "Ειδοποίησε το άλλο PC πριν ανοίξεις την εφαρμογή. Η απόφαση γίνεται τοπικά στα Windows.";
        if(reviewButton.AccessibleDescription==detail)return;
        reviewButton.AccessibleDescription=detail;
        monitorTips.SetToolTip(reviewButton,ReviewLabel+"\r\n"+detail);
    }

    async Task RequestLocalReviewAsync()
    {
        if(!CanControl||session is not {LocalReview:true,DesktopStatus:true} active||
            Environment.TickCount64<nextLocalReview||!TryDesktopInputEpoch(out int epoch)||epoch<=0)return;
        // Allow for a small difference in transit time between successive reminders.
        nextLocalReview=Environment.TickCount64+LocalReviewNotice.CooldownMs+1000;
        ShowSessionNotice("Αποστολή ειδοποίησης UAC…");
        await SafeSend(new Packet("localReviewRequest",DesktopEpoch:epoch));
        if(session==active&&CanControl)RestoreViewerFocus();
    }

    Task<bool> ShowLocalReviewAsync(Session active,Func<bool> current)=>InvokeAsync(()=>{
        if(session!=active||!accepted||!active.Authenticated||!active.LocalReview||!IsReviewPeer(active)||
            accessNotice is not AccessNoticeForm {IsDisposed:false,Visible:true} notice||
            notice.Controls["IncomingReview"] is not Label hint||!current())return false;
        notice.ShowReview(hint);
        AccessAudit.Record(active.PeerId,"UAC · Εμφάνιση αιτήματος για τοπικό έλεγχο");
        try{appTray?.ShowBalloonTip(5000,ReviewLabel,LocalReviewNotice.Body,ToolTipIcon.Info);}
        catch(Exception ex){StreamTrace.Write("review notification unavailable: "+ex.GetType().Name);}
        return true;
    },active.Token);
}
