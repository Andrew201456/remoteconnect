# UAC / secure desktop support

## Goal
Allow a connected viewer to **see** and **click** Windows UAC consent prompts
(and other Winlogon secure-desktop UI) without a black screen or input block.

## Requirements
1. **FlameDesk Session Service** installed and running as **LocalSystem**
   (not LocalService). The service installer sets `obj= LocalSystem`.
2. Matching app + service versions from the same GitHub Release.
3. The service launches a session-bound helper (`--secure-desktop-helper`)
   that can `OpenInputDesktop` / `SetThreadDesktop` on Winlogon.

## Behaviour
- Without the service/helper: stream stays open, but local GDI/DXGI cannot
  read Winlogon. Soft-retries avoid killing the session; the viewer may show
  temporary "restoring image" until Default returns.
- With the helper:
  - `DesktopAvailabilityCheck` keeps the stream gate open during UAC.
  - Host capture falls back to `SecureDesktopBridge.CaptureAsync` (helper GDI
    on the input desktop) when DXGI cannot duplicate Winlogon.
  - Host input is forwarded through `SecureDesktopBridge` to the helper
    (`SendInput` on the secure desktop).
  - The same helper receives clicks and keys aimed at High-integrity windows
    on the normal desktop (Task Manager, installers). Medium-integrity
    `SendInput` is dropped by UIPI even when the desktop is still Default.

## Update flow
1. App update via **Έλεγχος για ενημερώσεις** (GitHub Releases).
2. After that app restarts, or when the app is already current but the service
   is missing or older, the same action downloads `FlameDesk-Service-Setup.exe`
   from the matching release and asks for one administrator approval.
   Declining the prompt leaves the desktop app usable, without UAC or
   elevated-window input.
3. Settings → General → Install / update service remains available.

## Security notes
- The control pipe is local-only, denies network SIDs, and is only useful while
  an authenticated FlameDesk host session is active.
- The helper runs as SYSTEM inside the console session. Uninstalling the service
  removes that capability.
- This does not bypass UAC policy or logon credentials; it only lets a permitted
  remote operator interact with the same UI a local user would see.
