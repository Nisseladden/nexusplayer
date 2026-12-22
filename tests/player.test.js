const fs=require('fs'),vm=require('vm'),assert=require('assert');
const nodes=new Map(),events={},requests=[],windows=[],timers=new Map();
let timer=0,stage='idle',playerResets=0,hasChat=false,updateStage='idle';
class Element{
 constructor(id=''){this.id=id;this.style={};this.value='';this.hidden=false;this.children=[];this.textContent='';this.disabled=false;this.classes=new Set();this.classList={toggle:(key,flag)=>flag?this.classes.add(key):this.classes.delete(key),remove:key=>this.classes.delete(key),contains:key=>this.classes.has(key)}}
 set innerHTML(s){this.html=s;for(const m of s.matchAll(/id="(stream-[^"]+)"/g))nodes.set(m[1],new Element(m[1]));}
 querySelector(sel){return nodes.get(sel.slice(1))}
 setAttribute(k,v){this[k]=v} append(...xs){this.children.push(...xs)} replaceChildren(){this.children=[]}
 pause(){} load(){playerResets++} removeAttribute(k){delete this[k]}
}
const root=new Element('root'),body=new Element('body'),storage={};
const window={addEventListener:(k,v)=>events[k]=v,open:(...args)=>{windows.push(args);return {closed:false,postMessage(){}}}};
const context={window,document:{body,querySelector:root.querySelector.bind(root),getElementById:()=>null,createElement:()=>new Element(),addEventListener:(k,v)=>events[k]=v},location:{origin:'http://127.0.0.1:47932',hostname:'127.0.0.1'},localStorage:{getItem:k=>storage[k],setItem:(k,v)=>storage[k]=v},setInterval:()=>0,setTimeout:(fn,ms)=>{timers.set(++timer,{fn,ms});return timer},clearTimeout:id=>timers.delete(id),URL,console,fetch:async(url,opt)=>{
 const b=opt.body?JSON.parse(opt.body):{};requests.push({url,b,headers:opt.headers});
 if(url==='/api/twitch'){
  if(b.action==='twitch-login'||b.action==='twitch-chat-authorize')stage='pending';
  if(b.action==='chat-state')return {json:async()=>({ok:true,ready:true,result:'Chat · testviewer',revision:1,messages:[{name:'Someone',text:'<img src=x>',color:'#ff00ff'},{name:'Mod',badges:'moderator/1',emotes:'25:2-6',text:'😀 Kappa widepeepo <script>'},{name:'Test',text:'Unknown <b>'}]})};
  if(b.action==='chat-assets')return {json:async()=>({ok:true,updated:1,loading:false,badges:[{key:'moderator/1',name:'Moderator',url:'https://static-cdn.jtvnw.net/badges/v1/example/2'}],emotes:[{name:'widepeepo',source:'7tv',url:'https://cdn.7tv.app/emote/ABC/2x.webp'},{name:'fake',source:'7tv',url:'https://evil.example/fake.webp'}]})};
  if(b.action==='chat-send'||b.action==='chat-stop')return {json:async()=>({ok:true})};
  if(b.action==='twitch-logout')stage='idle';
  return {json:async()=>({ok:true,status:stage,connected:stage==='connected',chatAllowed:hasChat&&stage==='connected',user:stage==='connected'?'testviewer':'',clientId:stage==='idle'?'':'a'.repeat(30),code:stage==='pending'?'ABCD1234':'',streams:stage==='connected'?[{channel:'shroud',name:'Shroud',title:'<img src=x>',game:'FPS',viewers:403}]:[],result:'test'})};
 }
 if(url==='/api/update'){if(b.action==='check')updateStage='available';if(b.action==='install')updateStage='ready';if(b.action==='restart')updateStage='restarting';return {json:async()=>({ok:true,status:updateStage,current:'1.2.2',latest:'1.3',busy:false,result:'test update'})};}
 if(url==='/api/engine')return {json:async()=>({ok:true,ready:true,busy:false,result:'ready'})};return {json:async()=>({ok:true,streamlink:true,ffmpeg:true})};
}};
vm.createContext(context);vm.runInContext(fs.readFileSync('app/player.js','utf8'),context);
const flush=()=>new Promise(setImmediate),get=id=>nodes.get('stream-'+id);
(async()=>{
 const streaming=window.NexusStreaming;streaming.mount(root,{token:'test-session'});await flush();
 assert.equal(get('update-button').textContent,'Check for updates');get('update-button').onclick();await flush();
 assert.equal(get('update-button').textContent,'Install v1.3');get('update-button').onclick();await flush();
 assert.equal(get('update-button').textContent,'Restart to update');get('update-button').onclick();await flush();
 assert(get('update-button').disabled);assert(requests.filter(r=>r.url==='/api/update').every(r=>r.headers['X-Nexus-Token']==='test-session'));
 get('follow').onclick();await flush();
 get('client-id').value='a'.repeat(30);get('twitch-form').onsubmit({preventDefault(){}});await flush();
 assert(requests.some(r=>r.b.action==='twitch-login'&&r.b.clientId==='a'.repeat(30)));
 assert.equal(get('account-code').textContent,'ABCD1234');get('activate').onclick();
 await flush();assert(requests.some(r=>r.url==='/api?action=twitch-activate&code=ABCD1234'&&r.headers['X-Nexus-Token']==='test-session'));
 stage='connected';get('account-refresh').onclick();await flush();
 assert.equal(get('live-list').children.length,1);const card=get('live-list').children[0];
 assert.equal(card.children[0].children[1].textContent,'FPS · <img src=x>');
 get('live-search').value='nobody';get('live-search').oninput();assert.equal(get('live-list').children.length,0);
 get('live-search').value='';get('live-search').oninput();
 const oldResets=playerResets;get('theatre').onclick();assert(root.classList.contains('streamTheatre'));assert(body.classList.contains('nexusTheatre'));assert.equal(playerResets,oldResets);
 get('video-only').onclick();assert(root.classList.contains('streamVideoOnly'));assert(body.classList.contains('nexusVideoOnly'));assert(!root.classList.contains('streamTheatre'));assert(!get('video-exit').hidden);assert.equal(playerResets,oldResets);
 get('video-exit').onclick();assert(!root.classList.contains('streamVideoOnly'));assert(root.classList.contains('streamTheatre'));assert(get('video-exit').hidden);assert.equal(playerResets,oldResets);
 events.keydown({key:'v',altKey:true,preventDefault(){}});assert(root.classList.contains('streamVideoOnly'));
 events.keydown({key:'Escape',preventDefault(){}});assert(!root.classList.contains('streamVideoOnly'));assert(root.classList.contains('streamTheatre'));assert.equal(playerResets,oldResets);
 get('follow').onclick();await flush();get('live-list').children[0].onclick();await flush();
 assert(requests.some(r=>r.b.action==='start'&&r.b.channel==='shroud'));assert(get('account').hidden);
 assert(!get('party'));assert(!get('pop'));assert(!requests.some(r=>r.url==='/api/voice'));
 assert(!get('chat-auth').hidden);get('chat-auth').onclick();await flush();
 assert(requests.some(r=>r.b.action==='twitch-chat-authorize'));assert.equal(get('account-code').textContent,'ABCD1234');
 hasChat=true;stage='connected';get('account-refresh').onclick();await flush();await flush();
 assert(requests.some(r=>r.b.action==='chat-state'&&r.b.channel==='shroud'));
 assert.equal(get('chat-messages').children[0].children[1].textContent,': <img src=x>');
 const emoteRow=get('chat-messages').children[1];
 assert.equal(emoteRow.children[0].alt,'Moderator');
 assert.equal(emoteRow.children[0].className,'streamChatBadge');
 const art=emoteRow.children[2].children.filter(x=>x.src);
 assert.equal(art.length,2);assert.equal(art[0].alt,'Kappa');assert(art[0].src.includes('/25/'));assert.equal(art[1].alt,'widepeepo');
 assert(emoteRow.children[2].children.some(x=>x.textContent==='<script>'));
 get('emote-toggle').onclick();assert.equal(get('emote-list').children.length,1);get('emote-list').children[0].onclick();assert.equal(get('chat-input').value,'widepeepo ');
 assert(!get('chat-send').disabled);get('chat-input').value='Hello Twitch';get('chat-form').onsubmit({preventDefault(){}});await flush();
 assert(requests.some(r=>r.b.action==='chat-send'&&r.b.message==='Hello Twitch'&&r.b.channel==='shroud'));assert.equal(get('chat-input').value,'');
 assert(!requests.some(r=>Object.keys(r.b).some(k=>['access_token','refresh_token','password'].includes(k))));

 events.keydown({key:'Escape',preventDefault(){}});assert(!body.classList.contains('nexusTheatre'));
 get('follow').onclick();await flush();get('account-logout').onclick();await flush();assert(get('account-logout').hidden);
 await streaming.action('video-only-on');assert(body.classList.contains('nexusVideoOnly'));streaming.unmount();assert(!body.classList.contains('nexusVideoOnly'));assert(!body.classList.contains('nexusTheatre'));assert(requests.filter(r=>r.url==='/api/twitch').every(r=>r.headers['X-Nexus-Token']==='test-session'));
 console.log('PASS: same-account chat consent, safe text rendering, chat send, channel watch, theatre, logout');
})().catch(e=>{console.error(e);process.exitCode=1});
