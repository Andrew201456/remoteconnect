using System.Runtime.InteropServices;

internal sealed partial class RemoteForm
{
    CancellationTokenSource? clipboardImagePaste;
    bool clipboardPasteKeyDown;

    // Called only for an explicit Ctrl+V in the viewer, on the STA thread.
    bool TryHandleSpecialClipboardPaste()
    {
        if (clipboardImagePaste != null)
            return true;
        if (session is not { Host: false } active || !CanControl)
            return false;
        try {
            if (Clipboard.ContainsFileDropList())
                return clipboardBridge?.FilePasteBlocked() == true;
            if (!Clipboard.ContainsImage())
                return false;
        } catch (ExternalException) {
            return false;
        }
        if (!active.ClipboardImages) {
            ShowClipboardImageMessage("Η επικόλληση εικόνων χρειάζεται ενημερωμένο FlameSupport και στα δύο PC.");
            return true;
        }
        if (!TryDesktopInputEpoch(out int desktopEpoch) ||
            (active.MultiMonitor && presentedMonitorEpoch != requestedMonitorEpoch))
            return true;
        Image? image;
        try {
            image = Clipboard.GetImage();
        } catch (ExternalException) {
            image = null;
        }
        if (image == null) {
            ShowClipboardImageMessage("Η εικόνα δεν διαβάστηκε από το πρόχειρο. Δοκίμασε ξανά.");
            return true;
        }
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(active.Token);
        clipboardImagePaste = cancellation;
        _ = PasteClipboardImageAsync(active, image, desktopEpoch, requestedMonitorEpoch, cancellation);
        return true;
    }

    async Task PasteClipboardImageAsync(Session active, Image image, int desktopEpoch, int monitorEpoch,
        CancellationTokenSource cancellation)
    {
        using (image)
        using (cancellation) {
            try {
                var png = await Task.Run(() => ClipboardImageCodec.Encode(image), cancellation.Token);
                if (!await active.SendClipboardImageAsync(png, desktopEpoch, monitorEpoch, cancellation.Token) &&
                    session == active && !cancellation.IsCancellationRequested)
                    ShowClipboardImageMessage("Η εικόνα δεν επικολλήθηκε στο άλλο PC. Δοκίμασε ξανά.");
            } catch (OperationCanceledException) when (cancellation.IsCancellationRequested) {
                // A focus, session or monitor change cancels a transfer that has not been sent yet.
            } catch (InvalidDataException) {
                if (session == active && !cancellation.IsCancellationRequested)
                    ShowClipboardImageMessage("Η εικόνα είναι πολύ μεγάλη για επικόλληση.");
            } catch (Exception) {
                if (session == active && !cancellation.IsCancellationRequested)
                    ShowClipboardImageMessage("Η εικόνα δεν μεταφέρθηκε. Δοκίμασε ξανά.");
            } finally {
                if (ReferenceEquals(clipboardImagePaste, cancellation))
                    clipboardImagePaste = null;
            }
        }
    }

    void CancelClipboardImagePaste()
    {
        clipboardPasteKeyDown = false;
        var pending = clipboardImagePaste;
        clipboardImagePaste = null;
        pending?.Cancel();
    }

    void ShowClipboardImageMessage(string message)
    {
        if (CanControl && screen.IsHandleCreated && screen.Visible)
            monitorTips.Show(message, screen, new Point(14, 14), 3500);
    }

    Task<bool> ReceiveClipboardImageAsync(Session active, Bitmap image, Func<bool> current) =>
        InvokeAsync(() => {
            bool Allowed() => session == active && active.Host && active.Authenticated && active.ClipboardImages &&
                accepted && current() && DesktopAvailabilityCheck.Read() == DesktopAvailability.Interactive;
            bool PasteModifiersClear() => !KeyIsDown(Keys.ShiftKey) && !KeyIsDown(Keys.Menu) &&
                !KeyIsDown(Keys.LWin) && !KeyIsDown(Keys.RWin);
            if (!Allowed() || !PasteModifiersClear() || clipboardBridge?.TryApplyRemoteImage(image) != true)
                return false;
            lock (inputGate) {
                if (inputSession != active || !Allowed() || !PasteModifiersClear())
                    return false;
                // Ctrl can have been released while the image was in transit.
                // Keep a modifier already held locally or by the active viewer.
                bool controlHeld = KeyIsDown(Keys.ControlKey);
                if (!controlHeld) Key((int)Keys.ControlKey, false);
                Key((int)Keys.V, false);
                Key((int)Keys.V, true);
                if (!controlHeld) Key((int)Keys.ControlKey, true);
                return true;
            }
        });

    static bool KeyIsDown(Keys key) => (GetAsyncKeyState((int)key) & 0x8000) != 0;

    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
}
