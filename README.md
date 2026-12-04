# RemoteConnect — portable Windows remote access

## Use
Open the same RemoteConnect.exe on each authorized Windows PC. It automatically registers a persistent nine-digit ID. No enrollment secret or account is required.
On each PC open Settings, enter the other PC's nine-digit ID and a strong password for **this** PC (12+ characters), then explicitly confirm that the paired PC may connect without additional approval. Settings are saved in the current Windows user's registry, protected with DPAPI. The app automatically listens while it is open. Enter the target ID on the main screen and click Connect; supply the target PC's password. Each PC can have a different password. Both PCs must have paired each other's ID. Only the pinned peer may authenticate. Closing the app disables access; disconnect locally pauses access until resumed. Settings can revoke the saved peer.
 
## Cloudflare
Existing Git-connected remoteconnect Worker, deploy command `npx wrangler deploy`. No ENROLLMENT_KEY required; an existing secret can be deleted. /health should return version 3. The server allocates unique IDs to signed Windows device identities transactionally, rate limits registrations and requests, and relays connections. Registration is public; this is not a private enrollment directory. Public keys, device IDs and rate-limit records (including hashed IP for registration) are stored. No passwords, screen frames or input are stored by the application backend. Cloudflare sees metadata and public handshake material. Observability disabled in configuration; not anonymous.

## Security
Initial pairing trusts the server directory to resolve the correct public key; the app pins that key locally and verifies signed ephemeral ECDH during sessions, with password-bound directional AES-GCM keys. Use only a trusted Worker and verify the nine-digit ID with your peer. Local settings use Windows DPAPI for the current user, which does not protect against malware or compromise of that user. The EXE is unsigned. No independent audit or end-to-end testing yet; not recommended for sensitive workplace systems without approval and testing. Primary display only, adaptive JPEG stream targeting up to 20 fps (requires both PCs updated; actual performance depends on network and hardware), no admin/UAC, no startup service, no hidden execution. Binary frames are encrypted; unchanged frames are skipped and at most two frames await acknowledgment. F11 toggles borderless fullscreen; maximizing also hides the connection controls. The controlled PC shows a persistent red topmost access notice with the peer ID and a local stop button.

## Build
GitHub Actions > Build Windows portable app > latest successful run > RemoteConnect-win-x64. Extract the single executable.
