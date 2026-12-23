import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {test} from 'node:test';
const source=readFileSync(new URL('../worker/index.js',import.meta.url),'utf8')
 .replace('import { DurableObject } from "cloudflare:workers";','class DurableObject {constructor(ctx,env){this.ctx=ctx;this.env=env}}')
 .replace('return new Response(null,{status:101,webSocket:client});','return {status:101};');
const {Directory,Room}=await import('data:text/javascript;base64,'+Buffer.from(source).toString('base64'));
globalThis.WebSocketPair=class {constructor(){return [{},{readyState:1,messages:[],send(m){this.messages.push(m)},serializeAttachment(a){this.attachment=a},deserializeAttachment(){return this.attachment},close(){this.readyState=3}}]}};
function storage(){
 const map=new Map();
 return {get:k=>map.get(k),put:(k,v)=>map.set(k,v),transaction(fn){return fn(this)}};
}
test('signed direct routing, persistent IDs, replay rejection, exclusivity and relay',async()=>{
 const sockets={},ctx={storage:storage(),getWebSockets:r=>r?(sockets[r]?[sockets[r]]:[]):Object.values(sockets),acceptWebSocket:(s,[r])=>sockets[r]=s,getTags:s=>[s===sockets.host?'host':'viewer']};
 const room=new Room(ctx),names=[];
 const dir=new Directory({storage:storage()},{ROOMS:{idFromName:n=>n,get:n=>({fetch:req=>{names.push(n);return room.fetch(req)}})}});
 async function device(){
  const keys=await crypto.subtle.generateKey({name:'ECDSA',namedCurve:'P-256'},true,['sign','verify']);
  const pub=Buffer.from(await crypto.subtle.exportKey('spki',keys.publicKey)).toString('base64');
  async function request(path,id='',method=id?'GET':'POST'){
   const time=String(Math.floor(Date.now()/1000)),nonce=crypto.randomUUID().replaceAll('-','');
   const sig=await crypto.subtle.sign({name:'ECDSA',hash:'SHA-256'},keys.privateKey,Buffer.from([method,path,time,nonce].join('|')));
   return new Request('https://test'+path,{method,headers:{Upgrade:'websocket','X-Device':id,'X-Time':time,'X-Nonce':nonce,'X-Signature':Buffer.from(sig).toString('base64'),'X-Public-Key':pub}});
  }
  const register=async()=> (await (await dir.fetch(await request('/v2/register'))).json()).id;
  const id=await register();assert.match(id,/^[1-9]\d{8}$/);assert.equal(await register(),id);
  return {id,request};
 }
 const a=await device(),b=await device();assert.notEqual(a.id,b.id);
 const path='/v2/direct/'+a.id+'/';
 const presence=async(d,id)=>{
  const response=await dir.fetch(await d.request('/v2/presence/'+id,d.id,'GET'));
  assert.equal(response.status,200);
  return (await response.json()).online;
 };
 const call=async(d,role,id=d.id)=> (await dir.fetch(await d.request(path+role,id))).status;
 assert.equal(await presence(b,a.id),false);
 assert.equal(await call(b,'host',a.id),403);
 assert.equal(await call(b,'host'),403);
 assert.equal(await call(b,'viewer'),409);
 const req=await a.request(path+'host',a.id);
 assert.equal((await dir.fetch(req)).status,101);
 assert.equal((await dir.fetch(req)).status,429);
 const idle=sockets.host;
 assert.equal(await call(a,'host'),101);
 assert.equal(idle.readyState,3);
 await room.webSocketClose(idle);
 assert.equal(sockets.host.readyState,1);
 assert.equal(await presence(b,a.id),true);
 assert.equal(await call(a,'viewer'),403);
 assert.equal(await call(b,'viewer'),101);
 assert.equal(await presence(a,a.id),false);
 assert.equal(await call(a,'host'),409);
 assert.equal(await call(b,'viewer'),409);
 assert.deepEqual(sockets.host.messages,['paired:'+b.id]);
 assert.deepEqual(sockets.viewer.messages,['paired:'+a.id]);
 assert(names.every(n=>n==='direct:'+a.id));
 const packet=new ArrayBuffer(100);await room.webSocketMessage(sockets.viewer,packet);
 assert.equal(sockets.host.messages.at(-1),packet);
 const oldViewer=sockets.viewer;oldViewer.close();
 await room.webSocketClose(oldViewer);
 assert.equal(sockets.host.readyState,3);
 assert.equal(await presence(b,a.id),false);
 assert.equal(await call(a,'host'),101);
 assert.equal(await call(b,'viewer'),101);
 await room.webSocketClose(oldViewer);
 assert.equal(sockets.host.readyState,1);
 assert.equal(sockets.viewer.readyState,1);
 const credit=async()=>{
   const nonce=sockets.host.deserializeAttachment().nonce;
   return (await dir.fetch(await a.request(path+'authenticated/'+nonce,a.id,'POST'))).status;
 };
 assert.equal(await credit(),204);
 assert.equal(await credit(),204);
 const nonce=sockets.host.deserializeAttachment().nonce;
 assert.equal((await dir.fetch(await b.request(path+'authenticated/'+nonce,b.id,'POST'))).status,403);
 assert.equal((await dir.fetch(await a.request(path+'authenticated/'+'0'.repeat(32),a.id,'POST'))).status,409);
 for(let i=0;i<15;i++){
   const prev=sockets.viewer;prev.close();await room.webSocketClose(prev);
   assert.equal(await call(a,'host'),101);
   assert.equal(await call(b,'viewer'),101);
   assert.equal(await credit(),204);
 }
 // The very first uncredited connection remains counted; successes cannot clear it.
 for(let i=0;i<11;i++){
   sockets.viewer.close();await room.webSocketClose(sockets.viewer);
   assert.equal(await call(a,'host'),101);
   assert.equal(await call(b,'viewer'),101);
 }
 sockets.viewer.close();await room.webSocketClose(sockets.viewer);
 assert.equal(await call(a,'host'),101);
 assert.equal(await call(b,'viewer'),429);
});
