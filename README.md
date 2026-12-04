# RemoteConnect v2 — private, paired Windows remote access

Experimental portable Windows 10/11 x64 app. Both PCs run the same exe. No background service, automatic startup, administrator elevation or hidden access. Use only with the device owner's and workplace's permission.

## Cloudflare deployment
The existing Worker uses the repository's wrangler.toml. V2 adds a SQLite-backed DIRECTORY Durable Object and reuses ROOMS. In the Cloudflare dashboard, open remoteconnect > Settings > Variables and Secrets. Add a **Secret** named `ENROLLMENT_KEY`, containing a random private value at least 24 characters (recommend 32 random ASCII letters/digits). Do not commit this value to GitHub or send it in chat. The server rejects new devices if the secret is unset. Restart/deploy the Worker; /health must show version 2. Observability is disabled in wrangler.toml; check dashboard logging separately. Cloudflare still sees network metadata, including source IP and request paths. The directory stores public keys, assigned IDs and short rate-limit records, not screen images or connection passwords.

## Setup four devices
1. Download the successful v2 GitHub Actions artifact and extract RemoteConnect.exe.
2. Open it on each PC. Click Register device and enter the private enrollment key on that PC. Registration assigns a unique 9-digit ID to the local non-exportable CNG signing key. It is stable for the same Windows account/key and Worker directory; reinstalling Windows or deleting the key can change the ID. The enrollment key is not stored by the app. Existing devices do not need it again.
3. On PC A enter PC B's ID in Settings and click Save allowed ID. On PC B use Copy verification fingerprint and exchange the full fingerprint directly using a trusted channel. Paste it on PC A, verify and confirm. Do the reverse on PC B. Repeat separately for the second pair. Each PC allows exactly one verified peer; no wildcard access. A changed ID requires explicit re-pairing.
4. Choose the same strong connection password (at least 12 characters) on the paired PCs. Use a different password for each pair. The app does not save it to disk.
5. On the host click Share my screen. On the other PC click Connect. The saved ID is the target; no temporary invitation code is needed. The host approves the request.
6. Optionally, before clicking Share my screen, explicitly enable the checkbox for automatic approval by the pinned peer while the app stays open, then confirm the warning. The host remains visibly armed for at most 8 hours before the connection, the handshake/approval timeout is 1 minute, and the session ends on disconnect. The setting is not persisted; there is no startup service or silent reconnect.
7. Disconnect or close the app to stop sharing. Revoke access removes the local pin when disconnected. To remove an enrolled device from the server directory, the administrator must manage that directory separately; local revocation is not global account deletion.

## Security model and limits
A private enrollment secret limits new registrations (maximum 16 registered devices). The directory allocates IDs transactionally, verifies signed requests and applies per-device request limits and per-pair connection attempt limits. Pinned ECDSA public keys are verified locally against a fingerprint from the other PC. The peers authenticate fresh P-256 ECDH ephemeral keys with signatures over the full handshake. Password-derived material and the ECDH shared secret feed HKDF-SHA256 directional AES-256-GCM keys. Only after both sides confirm possession of the password and signed keys can the host approve access. The relay sees handshake public material and encrypted traffic, not readable frames or input. This design aims at forward secrecy but has not been independently reviewed or penetration-tested. Do not rely on it for sensitive production systems until tested and reviewed. Keep GitHub private if desired; the code contains no deployment secrets. The exe is not code-signed. Primary display only, JPEG at up to 5 fps, no file transfer/clipboard or secure desktop/UAC support.

## Build
GitHub Actions > Build Windows portable app > latest successful v2 run > RemoteConnect-win-x64 artifact. Or locally with .NET 10 SDK:
```
dotnet publish app/RemoteConnect.csproj -c Release -r win-x64 --self-contained true -o publish
```
