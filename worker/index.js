import { DurableObject } from "cloudflare:workers";

const enc = new TextEncoder();
const un64 = s => Uint8Array.from(atob(s), c => c.charCodeAt(0));
const hex = b => Array.from(new Uint8Array(b), x => x.toString(16).padStart(2,"0")).join("");
const fail = (status=403,retry=0) => new Response("Request denied", {status,headers:retry?{"Retry-After":String(retry)}:{}});
const goodId = s => /^[1-9][0-9]{8}$/.test(s || "");
async function verify(req, key) {
  try {
    const t = req.headers.get("X-Time"), n = req.headers.get("X-Nonce"), sig = req.headers.get("X-Signature");
    if (!/^\d{10}$/.test(t||"") || Math.abs(Date.now()/1000-Number(t)) > 60 || !/^[a-f0-9]{32}$/.test(n||"") || !sig || sig.length>128) return false;
    const k = await crypto.subtle.importKey("spki",un64(key),{name:"ECDSA",namedCurve:"P-256"},false,["verify"]);
    return crypto.subtle.verify({name:"ECDSA",hash:"SHA-256"},k,un64(sig),enc.encode([req.method,new URL(req.url).pathname,t,n].join("|")));
  } catch { return false; }
}
export default {
  async fetch(req,env) {
    const path=new URL(req.url).pathname;
    if(path==="/"||path==="/health") return Response.json({app:"RemoteConnect",version:8,ok:true});
    if(path==="/updates/latest"&&req.method==="GET") {
      const key=new Request(new URL("/updates/latest",req.url).href);
      const cache=caches.default;
      const hit=await cache.match(key); if(hit)return hit;
      const upstream=await fetch("https://api.github.com/repos/Andrew201456/remoteconnect/releases/latest",{headers:{"User-Agent":"FlameDesk-Update-Relay","Accept":"application/vnd.github+json"},cf:{cacheTtl:300,cacheEverything:true}});
      if(!upstream.ok)return new Response("Update metadata temporarily unavailable",{status:503,headers:{"Retry-After":"300"}});
      const data=await upstream.json();
      if(data.draft||data.prerelease||!/^v\d+\.\d+\.\d+$/.test(data.tag_name)||!Array.isArray(data.assets))return fail(502);
      const response=Response.json(data,{headers:{"Cache-Control":"public, max-age=300"}});
      await cache.put(key,response.clone()); return response;
    }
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
      const ip=req.headers.get("CF-Connecting-IP") || "unknown";
      const ipHash=hex(await crypto.subtle.digest("SHA-256",enc.encode(ip)));
      
      const id=await store.transaction(async tx=>{
        const current=await tx.get("key:"+fp);
        if(current) return current;
        const now=Date.now();
        const rateKey="registration:"+ipHash;
        const rate=(await tx.get(rateKey)||[]).filter(t=>t>now-3600000);
        if(rate.length>=12) return null;
        const count=await tx.get("count")||0;
        if(count>=10000) return null;
        for(let i=0;i<32;i++){
          const candidate=String(100000000+crypto.getRandomValues(new Uint32Array(1))[0]%900000000);
          if(await tx.get("device:"+candidate)) continue;
          await tx.put("device:"+candidate,pub);
          await tx.put("key:"+fp,candidate);
          await tx.put("count",count+1);
          rate.push(now); await tx.put(rateKey,rate);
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
      if(recent.some(x=>x[0]===nonce)) return false;
      recent.push([nonce,now]);await tx.put("requests:"+id,recent);return true;
    });
    if(!permitted) return fail(429,125);
    const lookup=/^\/v2\/device\/([1-9]\d{8})$/.exec(path);
    if(lookup&&req.method==="GET"){
      const pub=await store.get("device:"+lookup[1]);
      return pub?Response.json({id:lookup[1],publicKey:pub}):fail(404);
    }
    const presence=/^\/v2\/presence\/([1-9]\d{8})$/.exec(path);
    if(presence&&req.method==="GET"){
      if(!await store.get("device:"+presence[1]))return fail(404);
      return this.env.ROOMS.get(this.env.ROOMS.idFromName("direct:"+presence[1])).fetch(new Request("https://room/status"));
    }
    // Only the registered host may credit an authenticated connection, bound to its exact listener nonce.
    const authenticated=/^\/v2\/direct\/([1-9]\d{8})\/authenticated\/([a-f0-9]{32})$/.exec(path);
    if(authenticated){
      if(req.method!=="POST"||authenticated[1]!==id)return fail();
      return this.env.ROOMS.get(this.env.ROOMS.idFromName("direct:"+id)).fetch(req);
    }
    // The signed caller ID, never a client-supplied peer label, identifies the viewer.
    const direct=/^\/v2\/direct\/([1-9]\d{8})\/(host|viewer)$/.exec(path);
    if(direct){
      const [,host,role]=direct;
      if(req.method!=="GET"||req.headers.get("Upgrade")?.toLowerCase()!=="websocket")return fail(404);
      if(role==="host"?id!==host:id===host||!await store.get("device:"+host))return fail();
      return this.env.ROOMS.get(this.env.ROOMS.idFromName("direct:"+host)).fetch(req);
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
    const path=new URL(req.url).pathname;
    if(req.method==="GET"&&path==="/status")
      // "Online" here means a new viewer can actually join, not just that
      // the host listener is connected. A paired viewer makes it unavailable.
      return Response.json({online:!!this.live("host")[0]&&!this.live("viewer")[0]});
    if(req.method==="POST"&&path.includes("/authenticated/"))return this.creditAuthenticated(req,path.split("/").pop());
    const role=path.split("/").pop();
    let host=this.live("host")[0], viewer=this.live("viewer")[0];
    // Repair orphaned pairs, but never evict a live matched session.
    // The directory authenticates the host's signature before this code.
    if(host&&viewer&&host.deserializeAttachment()?.pair!==viewer.deserializeAttachment()?.pair)
      return fail(409);
    if(role==="host"&&!viewer&&host){
      // A freshly authenticated listener can supersede an idle listener with
      // the same device identity. A delayed close cannot affect the new pair.
      host.serializeAttachment({pair:null});
      try{host.close(1000,"Listener replaced");}catch{}
      host=null;
    }
    if(role==="host"&&!host&&viewer){
      viewer.serializeAttachment({pair:null});
      try{viewer.close(1000,"Host disconnected");}catch{}
      viewer=null;
    }
    if(role==="host"?host||viewer:!host||viewer) return fail(409);
    const attemptId=crypto.randomUUID();
    if(role==="viewer"){
      const now=Date.now();
      const allowed=await this.ctx.storage.transaction(async tx=>{
        const key="unverified:v6:"+req.headers.get("X-Device");
        const attempts=((await tx.get(key))||[]).filter(a=>a.at>now-300000);
        const all=((await tx.get("unverified:v6:all"))||[]).filter(a=>a.at>now-300000);
        // Slow restarts may need repeated handshakes; preserve a high ceiling for sustained abuse.
        if(attempts.length>=60||all.length>=180)return false;
        const entry={id:attemptId,at:now};
        attempts.push(entry);all.push(entry);
        await tx.put(key,attempts);await tx.put("unverified:v6:all",all);return true;
      });
      if(!allowed)return fail(429,300);
      // Another request or disconnect can run while the transaction awaits storage.
      if(this.live("host")[0]!==host||this.live("viewer").length)return fail(409);
    }
    const [client,server]=Object.values(new WebSocketPair());
    this.ctx.acceptWebSocket(server,[role]);
    server.serializeAttachment({pair:null,nonce:req.headers.get("X-Nonce")});
    if(role==="viewer"){
      const pair=attemptId,viewerId=req.headers.get("X-Device");
      host.serializeAttachment({...host.deserializeAttachment(),pair,viewerId});server.serializeAttachment({pair});
      const path=new URL(req.url).pathname;
      const direct=path.startsWith("/v2/direct/");
      server.send(direct?"paired:"+path.split("/")[3]:"paired");
      host.send(direct?"paired:"+req.headers.get("X-Device"):"paired");
    }
    return new Response(null,{status:101,webSocket:client});
  }
  async creditAuthenticated(req,nonce){
    const host=this.live("host")[0],viewer=this.live("viewer")[0];
    const a=host?.deserializeAttachment();
    if(!a?.pair||a.nonce!==nonce||!goodId(a.viewerId)||viewer?.deserializeAttachment()?.pair!==a.pair)return fail(409);
    // Idempotently remove only this verified pair, not previous failed attempts.
    await this.ctx.storage.transaction(async tx=>{
      for(const key of ["unverified:v6:"+a.viewerId,"unverified:v6:all"]){
        const entries=(await tx.get(key))||[];
        await tx.put(key,entries.filter(entry=>entry.id!==a.pair));
      }
    });
    return new Response(null,{status:204});
  }
  live(role){return this.ctx.getWebSockets(role).filter(s=>s.readyState===1);}
  async webSocketMessage(ws,message){
    const role=this.ctx.getTags(ws)[0];
    if(!(message instanceof ArrayBuffer)||message.byteLength<37||message.byteLength>(role==="viewer"?4096:524288)){
      ws.close(1008,"Invalid message");return;
    }
    const pair=ws.deserializeAttachment()?.pair;
    const peer=pair?this.live(role==="host"?"viewer":"host").find(s=>s.deserializeAttachment()?.pair===pair):null;
    if(peer){try{peer.send(message);}catch{peer.close(1011,"Disconnected");}}
  }
  async webSocketClose(ws){
    const pair=ws.deserializeAttachment()?.pair;
    if(!pair)return;
    for(const peer of this.ctx.getWebSockets())if(peer!==ws&&peer.deserializeAttachment()?.pair===pair){try{peer.close(1000,"Session ended");}catch{}}
  }
  async webSocketError(ws){try{ws.close(1011,"Connection error");}catch{} await this.webSocketClose(ws);}
}
