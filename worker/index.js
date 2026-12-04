import { DurableObject } from "cloudflare:workers";

const enc = new TextEncoder();
const un64 = s => Uint8Array.from(atob(s), c => c.charCodeAt(0));
const hex = b => Array.from(new Uint8Array(b), x => x.toString(16).padStart(2,"0")).join("");
const fail = (status=403) => new Response("Request denied", {status});
const goodId = s => /^[1-9][0-9]{8}$/.test(s || "");
async function verify(req, key) {
  try {
    const t = req.headers.get("X-Time"), n = req.headers.get("X-Nonce"), sig = req.headers.get("X-Signature");
    if (!/^\d{10}$/.test(t||"") || Math.abs(Date.now()/1000-Number(t)) > 60 || !/^[a-f0-9]{32}$/.test(n||"") || !sig || sig.length>128) return false;
    const k = await crypto.subtle.importKey("spki",un64(key),{name:"ECDSA",namedCurve:"P-256"},false,["verify"]);
    return crypto.subtle.verify({name:"ECDSA",hash:"SHA-256"},k,un64(sig),enc.encode([req.method,new URL(req.url).pathname,t,n].join("|")));
  } catch { return false; }
}
async function enrollmentMatches(req, env) {
  const given = req.headers.get("X-Enrollment") || "";
  if (typeof env.ENROLLMENT_KEY !== "string" || env.ENROLLMENT_KEY.length < 24 || given.length > 256) return false;
  const a = new Uint8Array(await crypto.subtle.digest("SHA-256",enc.encode(given)));
  const b = new Uint8Array(await crypto.subtle.digest("SHA-256",enc.encode(env.ENROLLMENT_KEY)));
  let diff=0; for(let i=0;i<a.length;i++) diff |= a[i]^b[i];
  return diff===0;
}
export default {
  async fetch(req,env) {
    const path=new URL(req.url).pathname;
    if(path==="/"||path==="/health") return Response.json({app:"RemoteConnect",version:2,ok:true});
    if(!path.startsWith("/v2/")) return fail(404);
    return env.DIRECTORY.get(env.DIRECTORY.idFromName("private-v2")).fetch(req);
  }
};
export class Directory extends DurableObject {
  async fetch(req) {
    const path=new URL(req.url).pathname, store=this.ctx.storage;
    if(path==="/v2/register" && req.method==="POST") {
      const pub=req.headers.get("X-Public-Key");
      if(!pub||pub.length>256||!await verify(req,pub)) return fail();
      const fp=hex(await crypto.subtle.digest("SHA-256",un64(pub)));
      const existing=await store.get("key:"+fp);
      if(existing) return Response.json({id:existing});
      if(!await enrollmentMatches(req,this.env)) return fail();
      const id=await store.transaction(async tx=>{
        const current=await tx.get("key:"+fp);
        if(current) return current;
        const count=await tx.get("count")||0;
        if(count>=16) return null;
        for(let i=0;i<32;i++){
          const candidate=String(100000000+crypto.getRandomValues(new Uint32Array(1))[0]%900000000);
          if(await tx.get("device:"+candidate)) continue;
          await tx.put("device:"+candidate,pub);
          await tx.put("key:"+fp,candidate);
          await tx.put("count",count+1);
          return candidate;
        }
        return null;
      });
      return id?Response.json({id}):fail(429);
    }
    const id=req.headers.get("X-Device");
    if(!goodId(id)) return fail();
    const key=await store.get("device:"+id);
    if(!key||!await verify(req,key)) return fail();
    const nonce=req.headers.get("X-Nonce"), now=Date.now();
    const permitted=await store.transaction(async tx=>{
      const recent=((await tx.get("requests:"+id))||[]).filter(x=>x[1]>now-125000);
      if(recent.some(x=>x[0]===nonce)||recent.length>=60) return false;
      recent.push([nonce,now]);await tx.put("requests:"+id,recent);return true;
    });
    if(!permitted) return fail(429);
    const lookup=/^\/v2\/device\/([1-9]\d{8})$/.exec(path);
    if(lookup&&req.method==="GET"){
      const pub=await store.get("device:"+lookup[1]);
      return pub?Response.json({id:lookup[1],publicKey:pub}):fail(404);
    }
    const room=/^\/v2\/room\/([1-9]\d{8})\/([1-9]\d{8})\/(host|viewer)$/.exec(path);
    if(!room||req.method!=="GET"||req.headers.get("Upgrade")?.toLowerCase()!=="websocket") return fail(404);
    const [,host,viewer,role]=room;
    if(host===viewer||id!==(role==="host"?host:viewer)||!await store.get("device:"+(role==="host"?viewer:host))) return fail();
    return this.env.ROOMS.get(this.env.ROOMS.idFromName("v2:"+host+":"+viewer)).fetch(req);
  }
}

export class Room extends DurableObject {
  async fetch(req) {
    const role=new URL(req.url).pathname.split("/").pop();
    const host=this.ctx.getWebSockets("host")[0], viewer=this.ctx.getWebSockets("viewer")[0];
    if(role==="host"?host||viewer:!host||viewer) return fail(409);
    if(role==="viewer"){
      const now=Date.now();
      const allowed=await this.ctx.storage.transaction(async tx=>{
        const attempts=((await tx.get("attempts"))||[]).filter(t=>t>now-300000);
        if(attempts.length>=5)return false;
        attempts.push(now);await tx.put("attempts",attempts);return true;
      });
      if(!allowed)return fail(429);
    }
    const [client,server]=Object.values(new WebSocketPair());
    this.ctx.acceptWebSocket(server,[role]);
    if(role==="viewer"){server.send("paired");host.send("paired");}
    return new Response(null,{status:101,webSocket:client});
  }
  async webSocketMessage(ws,message){
    const role=this.ctx.getTags(ws)[0];
    if(!(message instanceof ArrayBuffer)||message.byteLength<37||message.byteLength>(role==="viewer"?4096:524288)){
      ws.close(1008,"Invalid message");return;
    }
    const peer=this.ctx.getWebSockets(role==="host"?"viewer":"host")[0];
    if(peer){try{peer.send(message);}catch{peer.close(1011,"Disconnected");}}
  }
  async webSocketClose(ws){
    for(const peer of this.ctx.getWebSockets())if(peer!==ws){try{peer.close(1000,"Session ended");}catch{}}
  }
  async webSocketError(ws){try{ws.close(1011,"Connection error");}catch{} await this.webSocketClose(ws);}
}
