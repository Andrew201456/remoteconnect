# FlameDesk — Windows remote access

## Use
Use **FlameDesk.exe** or **FlameDesk-Setup.exe** from GitHub Releases on both Windows PCs. Each Windows user profile gets a persistent nine-digit ID. A new profile or lost identity key gets a new ID.

1. On the PC receiving connections, open Settings, set a unique password (at least 12 characters) and confirm access. Keep the app open.
2. On the controlling PC, enter the other ID and password and click Connect. No reciprocal setup is needed.
3. The host shows the caller ID and a local stop button. Settings can disable incoming access. Closing the app stops access.

Existing restricted settings still require the previous peer identity. To switch to access from any PC with the password, explicitly save a fresh password in Settings. Do not reuse the old password. The host stores its password locally under Windows DPAPI. The viewer clears the password field on connection. Use only with permission.

## Installer windows on Windows

From a normal session, use **⋯ → Ζήτησε λειτουργία εγκατάστασης** when both computers have version 1.1.16 or later. This ends remote control before the host sees the request. Someone at the host must confirm locally, approve the Windows prompt under the same account, and verify the requesting ID before allowing the new session. The viewer attempts to reconnect automatically. A rejected request does not grant administrator access.

If a normal session can see the desktop but Windows rejects clicks in an elevated application, disconnect first. At the host, right-click the FlameDesk tray icon and select **Εγκαταστάσεις για μία σύνδεση**. This option is available on an idle, configured host with incoming access enabled. Approve Windows elevation as the same Windows account. Changing users is unsupported.

Connect again and have the person at the host verify the authenticated viewer ID before accepting. Only do this for a trusted operator. This grants full administrator control for the session, not just access to the installer. The app closes on disconnect. Open it normally for subsequent sessions. No service change is required.

## Updates
With no active session, select Έλεγχος για ενημερώσεις at the bottom of the main window. If a newer stable version exists, the app downloads it from this repository’s GitHub Releases, checks the size, SHA-256 digest and version, replaces itself and restarts. The previous executable is kept alongside it with a .previous suffix. Older FlameSupport and RemoteConnect installs can update in place with their existing device keys and access settings. Updates trust this GitHub repository and HTTPS. This is not an Authenticode signature. No GitHub token is embedded in the client.

The main build workflow tests and publishes version 1.0.RUN_NUMBER. Keep the workflow run counter increasing.

## Windows prompts and the lock screen

FlameDesk keeps the existing connection open when Windows locks or switches to a protected screen. The viewer distinguishes a reported session lock from a protected prompt or an unavailable desktop. Complete Windows sign-in or approve the prompt at the host. A fresh frame from the same session restores the viewer automatically. No separate Remote Desktop client launches, and FlameDesk never asks for Windows credentials.

The lock hint comes from the current Windows session and is only for display. It cannot grant remote control. Both peers retain the protected desktop checks, and older hosts show the generic notice. Update both PCs for the more specific status.

## Optional Windows session service (foundation)

The main **FlameDesk-Setup.exe** includes the optional Windows session service component, selected by default. Only that component requests administrator approval; the ordinary app remains installed in the original user profile. The **Έλεγχος νέων εκδόσεων** action updates only the desktop app. Neither app updates nor their subsequent restart download or launch the service installer. To install or update the optional service, explicitly choose Settings → General → Install / update service (update the app first if necessary), or use the separately published **FlameDesk-Service-Setup.exe**. Declining UAC leaves the app usable. The service runs under LocalService in Program Files, starts at boot, and can be stopped in Services or removed separately in Installed Apps. It is machine-wide and is not removed by uninstalling one user's desktop application.

This initial service observes Windows console-session changes and supplies a bounded read-only local status message to the Settings → General page. Its pipe accepts no commands, no credentials and no network clients. It has no remote listener, screen capture, input injection, user impersonation or access to the user's DPAPI-protected device keys. Existing FlameDesk authentication, device IDs and protected-desktop input blocking remain unchanged.

**Native FlameDesk remote login, secure desktop capture, UAC, Ctrl+Alt+Del and pre-logon connections are not supported by this service.** The status service is infrastructure, not a way to unlock Windows. Keep the existing desktop app for normal remote sessions. Service installation and updates require explicit Windows administrator approval.

## Picture quality
Update both PCs for live quality control. Choose before connecting or during a session. F8 opens the same menu in fullscreen. The viewer remembers the selection locally.

- **Speed** uses a 1280×720 canvas and targets 2 Mbps.
- **Balanced** uses up to 1600×900, with fast H.264 encoding and a bitrate target of 3.2 Mbps that drops when frame acknowledgments slow down.
- **Detail** uses up to 1920×1080 and targets 5.2 Mbps at Full HD.
- **Automatic** uses the Balanced resolution limit and adjusts compression according to acknowledgment delay and capture cost.

Speed, Balanced and Automatic target up to 60 FPS on modern streams and fall back to 30 FPS when capture takes longer or frame acknowledgments slow down. Detail targets up to 30 FPS. All profiles preserve the source aspect ratio. Balanced, Detail and Automatic use a smaller canvas for smaller displays. Screen sharing requires a working H.264 encoder on the host and a working H.264 decoder on the viewer.

H.264 batches travel in authenticated parts when necessary. The viewer acknowledges the final access unit in each batch. No Worker update is needed for these stream changes.

### Live session tuning

Open **Ροή** in the session toolbar or press **F9**. The **Προβολή** menu contains the monitor, image size, quality profile and full-screen controls. Each selection applies immediately. You can compare the Windows and FFmpeg H.264 encoders, 4:2:0 and 4:4:4, resolution caps, frame rates and bitrate without reconnecting. Profiles still supply the defaults. NVIDIA NVENC, Intel Quick Sync and AMD AMF can be selected in H.264 4:2:0 after the host verifies real encoder output. Automatic encoding prefers a hardware encoder that passed the host probe, then Windows Media Foundation or x264 in H.264 4:2:0. H.264 4:4:4 is available manually through FFmpeg/x264. The adaptive option can reduce pacing and bitrate under load. Keep both computers updated for live controls.

Diagnostics distinguish capture, encoding, socket send, frame acknowledgment turnaround, viewer decoding and drawing. The acknowledgment timing includes both network directions and viewer processing. Desktop changes determine actual frame rate, so an idle screen can send fewer frames than the target.

System audio is off at the start of each session. On the host, open the active connection window from the taskbar and select «Επίτρεψε ήχο για αυτή τη σύνδεση» for one session, or allow system audio in Settings → Audio for future connections too. Click the speaker on the viewer toolbar to start or stop audio. F9 adjusts local volume. Older versions require reconnecting after changing host settings.

### AVC 4:4:4 add-on

At first launch FlameDesk automatically downloads (about 87 MiB), verifies and installs the FFmpeg add-on for the current Windows user. The app reuses it on later launches. If the download fails, use **Settings → Install H.264 encoder** to retry. With an add-on on only one PC the session can use H.264 4:2:0. With the add-on on both PCs you can choose `H.264 4:4:4`. Its default x264 frame rate is 30 FPS.

[FFmpeg 8.0 x64 shared build](https://github.com/FFmpeg-Builds/FFmpeg-Builds/releases/download/autobuild-2025-12-31-14-28/ffmpeg-n8.0.1-34-gbfa334de42-win64-gpl-shared-8.0.zip)

## Connection transports

After identity and password authentication, current clients try the existing authenticated LAN path first. If unavailable, both updated clients attempt an ICE/STUN WebRTC data channel (reliable ordered SCTP over DTLS/UDP), with a session-key proof before switching. The public Cloudflare STUN endpoint `stun.cloudflare.com:3478` receives network addressing information to discover a usable peer path; candidates are exchanged within the already encrypted signaling session. Direct peers may learn each other's public IP address. If negotiation fails (including restrictive NAT or firewall), the encrypted Cloudflare WebSocket relay remains in use. No TURN service or credentials are provisioned. If a direct session subsequently disconnects, reconnect; live transport migration is not implemented. The toolbar and diagnostics show the selected path. Keep both clients updated.

The WebRTC implementation uses SIPSorcery 10.0.21, subject to its [upstream license and conditions](https://www.nuget.org/packages/SIPSorcery/10.0.21). All existing application-level identity, password, AES-GCM sequence validation and local access controls apply on every transport.

## Cloudflare
Existing Git-connected remoteconnect Worker, deploy command `npx wrangler deploy`. No ENROLLMENT_KEY required; an existing secret can be deleted. /health should return version 4. The server allocates unique IDs to signed Windows device identities transactionally, rate limits registrations and requests, and relays connections. Registration is public; this is not a private enrollment directory. Public keys, device IDs and rate-limit records (including hashed IP for registration) are stored. No passwords, screen frames or input are stored by the application backend. Cloudflare sees metadata and public handshake material. Observability disabled in configuration; not anonymous.

## Security
Direct connections trust the signed-request directory to resolve IDs. Both endpoints verify signed ephemeral ECDH and derive password-bound directional AES-GCM keys. The viewer proves password knowledge first. Use a strong random password because a malicious endpoint could attempt offline guesses. The relay limits each host to five connection attempts per five minutes, including successful connections. Older paired clients retain their separate legacy route. Use only a trusted Worker and verify the nine-digit ID with your peer. Local settings use Windows DPAPI for the current user, which does not protect against malware or compromise of that user. The EXE is unsigned. No independent audit or end-to-end testing yet; not recommended for sensitive workplace systems without approval and testing. Monitor selection and adaptive H.264 capture run without admin rights, a startup service or hidden execution. Binary frames are encrypted, and a bounded send window limits queued video. F11 toggles borderless fullscreen; maximizing also hides the connection controls. The controlled PC shows a persistent red topmost access notice with the peer ID and a local stop button.

## Build
Download the **FlameDesk-win-x64** artifact from the latest successful Windows build in GitHub Actions.
