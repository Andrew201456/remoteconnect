# RemoteConnect — attended Windows remote support

Experimental prototype for Windows 10/11 x64. Both computers use the same portable executable. No accounts, service, startup registration, unattended access, or administrator elevation.

## Cloudflare
Connect this repository to the existing remoteconnect Worker (main branch), root directory, deploy command `npx wrangler deploy`. The Wrangler configuration creates a SQLite-backed Durable Object namespace called ROOMS. The Worker name must match your existing Worker. Open its workers.dev URL: /health returns {"app":"RemoteConnect","version":1,"ok":true}. A direct Wrangler deployment is also possible after local authentication: `npx wrangler deploy`. No database or TURN service required for this prototype. The Worker relays encrypted frames and control messages; it is not direct WebRTC and may consume Worker resources.

## Download / build
On GitHub Actions, open "Build Windows portable app", select the successful run and download RemoteConnect-win-x64 under Artifacts. Extract RemoteConnect.exe. Both computers use that same file. It is unsigned; inspect the source before running. You can also build locally with the .NET 10 SDK:
```
dotnet publish app/RemoteConnect.csproj -c Release -r win-x64 --self-contained true -o publish
```

## Connect
1. Open the exe on both PCs. The deployed Worker URL (https://remoteconnect.asmylonas8.workers.dev/) is already embedded; no setup is needed.
2. On the central PC copy the permanent device ID. On the client paste it into Allowed remote device ID. Optionally enter the client's ID on the central PC as well. This pin is remembered per Windows user.
3. Enter the same strong password (at least 8 characters) on both computers. It is not stored.
4. On the client click Share my screen; send the temporary connection code privately to the central PC.
5. On the central PC paste the code and click Connect.
6. On the client verify the remote device ID and click Allow screen & control. No capture or input is allowed before explicit approval. Disconnect at any time.

Device IDs are SHA-256 fingerprints of locally generated non-exportable Windows CNG ECDSA public keys. Challenge signatures prove the peer owns its identity key. Session packets are authenticated and encrypted with directional AES-GCM keys derived from the temporary 128-bit invitation and the connection password (PBKDF2-SHA256). Invitations expire locally after five minutes without approval. Use a strong password and share the invitation separately. This prototype has not undergone independent security review. Do not deploy for sensitive or unattended production use. A server may interrupt sessions but should not see the encrypted screen content. Primary display only, JPEG at up to 5 fps, no file transfer or clipboard. Windows secure desktop/UAC and elevated windows are not supported. Test on two consenting PCs before use.
