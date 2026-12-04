import { DurableObject } from "cloudflare:workers";

export default {
  async fetch(request, env) {
    const url = new URL(request.url);
    if (url.pathname === "/" || url.pathname === "/health")
      return Response.json({ app: "RemoteConnect", version: 1, ok: true });
    const m = /^\/room\/([a-f0-9]{64})\/(host|viewer)$/.exec(url.pathname);
    if (!m) return new Response("Not found", { status: 404 });
    if (request.headers.get("Upgrade")?.toLowerCase() !== "websocket")
      return new Response("WebSocket required", { status: 426 });
    return env.ROOMS.get(env.ROOMS.idFromName(m[1])).fetch(request);
  }
};

export class Room extends DurableObject {
  async fetch(request) {
    const role = new URL(request.url).pathname.split("/").pop();
    const host = this.ctx.getWebSockets("host")[0];
    const viewer = this.ctx.getWebSockets("viewer")[0];
    if (role === "host" ? host || viewer : !host || viewer)
      return new Response("Room unavailable", { status: 409 });
    const pair = new WebSocketPair();
    const [client, server] = Object.values(pair);
    this.ctx.acceptWebSocket(server, [role]);
    if (role === "viewer") {
      server.send("paired");
      host.send("paired");
    }
    return new Response(null, { status: 101, webSocket: client });
  }
  async webSocketMessage(ws, message) {
    if (!(message instanceof ArrayBuffer) || message.byteLength > 524288 || message.byteLength < 37) {
      ws.close(1008, "Invalid message");
      return;
    }
    const role = this.ctx.getTags(ws)[0];
    if (role === "viewer" && message.byteLength > 4096) {
      ws.close(1008, "Invalid input");
      return;
    }
    const peer = this.ctx.getWebSockets(role === "host" ? "viewer" : "host")[0];
    if (peer) {
      try { peer.send(message); } catch { peer.close(1011, "Disconnected"); }
    }
  }
  async webSocketClose(ws) {
    for (const peer of this.ctx.getWebSockets()) {
      if (peer !== ws) { try { peer.close(1000, "Session ended"); } catch {} }
    }
  }
  async webSocketError(ws) {
    try { ws.close(1011, "Connection error"); } catch {}
    await this.webSocketClose(ws);
  }
}
