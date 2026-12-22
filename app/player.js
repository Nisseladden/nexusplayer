(() => {
'use strict';
const CLIENT_ID=/^[A-Za-z0-9]{15,80}$/.test(window.NEXUS_TWITCH_CLIENT_ID||"")?window.NEXUS_TWITCH_CLIENT_ID:"";
const key='nexus.streaming.v1';
let prefs={channel:'',mode:'local',quality:'best',muted:false,theatre:false}, root=null, token='', detached=false, popup=null, popout=false, active=false, serial=0, timer=null, media=null, buffer=null, objectUrl='', generation='', last='', busy=false, attemptedPlay=false;
try{const saved=JSON.parse(localStorage.getItem(key)||'{}');prefs={...prefs,...saved};}catch{}
const $=id=>root?.querySelector('#stream-'+id);
let accountTimer=null,accountBusy=false,accountSeq=0,account={status:'idle',streams:[]},accountOpen=false;
let videoOnly=false;
let chatTimer=null,chatOwner='',chatSeq=0,chatRevision=-1,chatChannel='',chatReady=false,chatBusy=false,chatSendBusy=false;
let chatAssetsTimer=null,chatAssetsVersion=-1,chatLastMessages=[],chatBadges=new Map(),chatSeven=new Map(),chatGlobals=new Map();
const valid=s=>/^[a-z0-9_]{1,25}$/i.test(s);
function syncOwner(){if(popout&&window.opener)window.opener.postMessage({type:'stream-state',prefs,active},location.origin)}
function save(){try{localStorage.setItem(key,JSON.stringify(prefs))}catch{}syncOwner()}
function msg(s){if($('status'))$('status').textContent=s;if($('cinema-status'))$('cinema-status').textContent=s;}
async function request(action,extra={}){try{if(!token)throw Error();const r=await fetch('/api/streaming',{method:'POST',headers:{'Content-Type':'application/json','X-Nexus-Token':token},body:JSON.stringify({action,...extra}),cache:'no-store'});return await r.json()}catch{return {ok:false,result:'Windows-broen er ikke tilgjengelig.'}}}
async function twitchRequest(action,extra={}){
 try{if(!token)throw Error();const r=await fetch('/api/twitch',{method:'POST',headers:{'Content-Type':'application/json','X-Nexus-Token':token},body:JSON.stringify({action,...extra}),cache:'no-store'});return await r.json()}catch{return {ok:false,result:'Twitch-broen er ikke tilgjengelig.'}}
}
let engineTimer=null;
async function engine(action='state'){
 try{const response=await fetch('/api/engine',{method:'POST',headers:{'Content-Type':'application/json','X-Nexus-Token':token},body:JSON.stringify({action}),cache:'no-store'});const r=await response.json();if($('deps'))$('deps').textContent=r.result||'';if($('engine')){if(!r.ready)$('engine').closest('details').open=true;$('engine').hidden=!!r.ready;$('engine').disabled=!!r.busy;$('engine').textContent=r.busy?'Installing…':'Install local playback engine';}clearTimeout(engineTimer);if(r.busy)engineTimer=setTimeout(()=>engine(),1800);return r;}catch{return {ok:false};}
}
let updateTimer=null,updateState='idle';
async function updater(action='state'){
 clearTimeout(updateTimer);
 const button=$('update-button'),status=$('update-status');
 if(!button||!status)return;
 button.disabled=true;
 try{
  const response=await fetch('/api/update',{method:'POST',headers:{'Content-Type':'application/json','X-Nexus-Token':token},body:JSON.stringify({action}),cache:'no-store'});
  const r=await response.json();
  if(!r.ok)throw Error(r.result||'Update service unavailable.');
  updateState=r.status||'idle';status.textContent='v'+r.current+' · '+(r.result||'');
  button.textContent=updateState==='available'?'Install v'+r.latest:updateState==='ready'?'Restart to update':updateState==='restarting'?'Restarting…':r.busy?'Working…':'Check for updates';
  button.disabled=!!r.busy||updateState==='restarting';
  if(r.busy)updateTimer=setTimeout(()=>updater(),700);
 }catch(e){status.textContent='Update service unavailable. Try again.';button.disabled=false;button.textContent='Check for updates';updateState='idle';}
}
function chatStatus(text,ready=false){chatReady=ready;if($('chat-status'))$('chat-status').textContent=text;if($('chat-input'))$('chat-input').disabled=!ready||chatSendBusy;if($('chat-send'))$('chat-send').disabled=!ready||chatSendBusy;}
function chatStop(){clearTimeout(chatAssetsTimer);chatAssetsVersion=-1;chatLastMessages=[];chatBadges.clear();chatSeven.clear();chatGlobals.clear();if($('emote-picker'))$('emote-picker').hidden=true;clearTimeout(chatTimer);chatTimer=null;chatSeq++;chatBusy=false;chatSendBusy=false;chatReady=false;chatRevision=-1;chatChannel='';const owner=chatOwner;chatOwner='';if(owner)twitchRequest('chat-stop',{owner});if($('chat-messages'))$('chat-messages').replaceChildren();if($('chat-input'))$('chat-input').value='';chatStatus('Select a channel.');}
function safeArt(url){try{const u=new URL(url);return u.protocol==='https:'&&['static-cdn.jtvnw.net','cdn.7tv.app'].includes(u.hostname)&&!u.port&&!u.username&&!u.password;}catch{return false;}}
function imageArt(url,name,cls){const img=document.createElement('img');img.className=cls;img.alt=name;img.title=name;img.decoding='async';img.referrerPolicy='no-referrer';img.src=url;img.onerror=()=>{const fallback=document.createElement('span');fallback.textContent=cls==='streamChatBadge'?'':name;if(typeof img.replaceWith==='function')img.replaceWith(fallback);};return img;}
function plainText(parent,str,local){for(const word of str.split(/(\s+)/)){if(!word)continue;const art=(local?chatGlobals.get(word):null)||chatSeven.get(word);if(art){parent.append(imageArt(art.url,word,'streamChatEmote'));}else{const part=document.createElement('span');part.textContent=word;parent.append(part);}}}
function renderMessage(parent,m){
 const raw=String(m.text||''),action=raw.startsWith('\x01ACTION ')&&raw.endsWith('\x01'),body=action?raw.slice(8,-1):raw,chars=Array.from(body),ranges=[];
 if(!m.notice)for(const entry of String(m.emotes||'').split('/')){const [id,pos]=entry.split(':');if(!/^[A-Za-z0-9_-]{1,100}$/.test(id||'')||!pos)continue;
  for(const range of pos.split(',')){const match=/^(\d{1,5})-(\d{1,5})$/.exec(range);if(!match)continue;const start=Number(match[1]),end=Number(match[2]);if(start<=end&&end<chars.length)ranges.push({start,end,id});}}
 ranges.sort((a,b)=>a.start-b.start||a.end-b.end);
 const prefix=m.notice?' · ':action?' ':': ';
 // Fast plain-text path preserves the original text and avoids splitting non-emote messages.
 if(m.notice||(!ranges.length&&!body.split(/\s+/).some(w=>chatSeven.has(w)||(m.local&&chatGlobals.has(w))))){parent.textContent=prefix+body;return;}
 const p=document.createElement('span');p.textContent=prefix;parent.append(p);let cursor=0;
 for(const r of ranges){if(r.start<cursor)continue;plainText(parent,chars.slice(cursor,r.start).join(''),!!m.local);const name=chars.slice(r.start,r.end+1).join('');parent.append(imageArt('https://static-cdn.jtvnw.net/emoticons/v2/'+r.id+'/default/dark/2.0',name,'streamChatEmote'));cursor=r.end+1;}
 plainText(parent,chars.slice(cursor).join(''),!!m.local);
}
function chatRender(messages,force=false){const box=$('chat-messages');if(!box||!Array.isArray(messages))return;const old=chatLastMessages;chatLastMessages=messages;const bottom=box.scrollHeight-box.scrollTop-box.clientHeight<55||!box.children.length;const previous=box.scrollTop;
 let keep=0;if(!force&&box.children.length===old.length&&typeof box.removeChild==='function'){const a=old.map(m=>JSON.stringify(m)),b=messages.map(m=>JSON.stringify(m));for(let drop=0;drop<a.length;drop++){const count=a.length-drop;if(count<=b.length&&a.slice(drop).every((v,i)=>v===b[i])){keep=count;for(let i=0;i<drop;i++)box.removeChild(box.firstChild);break;}}}
 if(!keep)box.replaceChildren();
 for(const m of messages.slice(keep)){const row=document.createElement('div');row.className='streamChatMessage'+(m.notice?' notice':'');const name=document.createElement('b');name.textContent=m.name||m.login||'Twitch';if(/^#[0-9a-f]{6}$/i.test(m.color||'')&&!m.notice)name.style.color=m.color;
  const text=document.createElement('span');renderMessage(text,m);for(const key of String(m.badges||'').split(',')){const badge=chatBadges.get(key);if(badge&&!m.notice)row.append(imageArt(badge.url,badge.name||key,'streamChatBadge'));}row.append(name,text);if(m.local){const local=document.createElement('small');local.textContent=' · sendt lokalt';row.append(local);}box.append(row);}
 box.scrollTop=bottom?box.scrollHeight:previous;
}
function renderEmotePicker(){const list=$('emote-list');if(!list||$('emote-picker').hidden)return;list.replaceChildren();const q=$('emote-search').value.toLowerCase().trim();const all=[...chatSeven.values(),...chatGlobals.values()];const filtered=all.filter(e=>e.name.toLowerCase().includes(q));for(const emote of filtered.slice(0,160)){const b=document.createElement('button');b.type='button';b.className='streamEmoteChoice';b.title=emote.name+' · '+(emote.source==='7tv'?'7TV':'Twitch');b.append(imageArt(emote.url,emote.name,'streamChatEmote'));b.onclick=()=>{const input=$('chat-input');if(!input||input.disabled)return;const next=(input.value.trimEnd()+' '+emote.name+' ').trimStart();if(next.length<=450)input.value=next;$('emote-picker').hidden=true;input.focus?.();};list.append(b);} $('emote-count').textContent=filtered.length?filtered.length+' emotes'+(filtered.length>160?' · søk for flere':''):'Ingen emotes funnet';}
async function chatAssetsPoll(){if(!root||!chatOwner||detached)return;const seq=chatSeq;const r=await twitchRequest('chat-assets',{channel:chatChannel});if(seq!==chatSeq||!root||detached)return;
 if(r.ok&&r.updated!==chatAssetsVersion){chatAssetsVersion=r.updated;chatBadges=new Map((r.badges||[]).filter(e=>safeArt(e.url)).map(e=>[e.key,e]));chatSeven=new Map();chatGlobals=new Map();for(const e of r.emotes||[]){if(safeArt(e.url)&&e.name)(e.source==='7tv'?chatSeven:chatGlobals).set(e.name,e);}chatRender(chatLastMessages,true);renderEmotePicker();}
 if(chatOwner)chatAssetsTimer=setTimeout(chatAssetsPoll,r.loading?2000:r.partial||!r.ok?60000:300000);
}
async function chatPoll(){if(!root||detached||!active||!chatOwner||chatBusy)return;chatBusy=true;const seq=chatSeq,owner=chatOwner,channel=chatChannel;
 const r=await twitchRequest('chat-state',{owner,channel,revision:chatRevision});if(seq!==chatSeq||!root||detached)return;chatBusy=false;
 if(r.ok){chatStatus(r.result||'Twitch-chat',!!r.ready);if(Array.isArray(r.messages)){chatRevision=r.revision;chatRender(r.messages);}}
 else{chatStatus(r.result||'Chat ikke tilgjengelig.');if(r.needsAuth){accountUpdate('twitch-state');}}
 if(active&&chatOwner&&!detached)chatTimer=setTimeout(chatPoll,r.ok?1000:5000);
}
function chatSync(){if(!root||detached||!active||!valid(prefs.channel))return;
 const allowed=!!account.user&&!!account.chatAllowed;$('chat-auth').hidden=allowed||['starting','pending','restoring','loading'].includes(account.status);
 if(!allowed){if(chatOwner)chatStop();chatStatus(account.connected?'Godkjenn chat-tilgang med samme Twitch-konto.':'Sign in to Twitch to use chat.');return;}
 if(chatOwner&&chatChannel===prefs.channel)return;if(chatOwner)chatStop();chatChannel=prefs.channel;chatOwner='view-'+Date.now().toString(36)+'-'+Math.random().toString(36).slice(2);chatRevision=-1;chatStatus('Kobler til Twitch-chat…');chatPoll();chatAssetsPoll();
}
async function chatSend(){const input=$('chat-input');if(!input||!chatReady||chatSendBusy)return;const text=input.value.trim();if(!text)return;const seq=chatSeq,owner=chatOwner,channel=chatChannel;chatSendBusy=true;chatStatus('Sender…',true);
 const result=await twitchRequest('chat-send',{owner,channel,message:text});if(seq!==chatSeq||!root)return;chatSendBusy=false;
 if(result.ok&&input.value.trim()===text)input.value='';if(!result.ok&&$('chat-messages')){const warning=document.createElement('div');warning.className='streamChatMessage notice';warning.textContent=result.result||'Meldingen kunne ikke sendes.';$('chat-messages').append(warning);$('chat-messages').scrollTop=$('chat-messages').scrollHeight;}chatStatus(result.ok?'Chat · '+account.user:result.result||'Meldingen kunne ikke sendes.',chatReady);if(typeof input.focus==='function')input.focus();
}
function chatAuthorize(){accountOpen=true;$('account').hidden=false;if(account.connected&&account.user&&!account.chatAllowed&&!account.busy)accountUpdate('twitch-chat-authorize');else accountUpdate('twitch-state');}
function renderAccount(){
 if(!root||!$('account-state'))return;
 const list=Array.isArray(account.streams)?account.streams:[];
 $('account-state').textContent=account.result||'Koble til Twitch for å se fulgte livekanaler.';
 $('follow').textContent=(account.user?'● '+account.user:'Connect Twitch')+' · '+list.length+' live';
 const pending=account.status==='pending',connecting=['starting','restoring','loading'].includes(account.status);
 $('account-login').hidden=!!account.connected||!!account.user||pending||connecting;
 $('account-activate').hidden=!pending;$('account-code').textContent=pending?account.code:'';
 $('account-cancel').hidden=!!account.connected||(!pending&&!connecting);
 $('account-logout').hidden=!account.connected&&!account.user;
 $('account-chat').hidden=!account.user||!!account.chatAllowed||!!account.busy;$('account-refresh').hidden=!account.connected&&!account.user;$('account-refresh').disabled=!!account.busy;
 if(account.clientId&&!$('client-id').value)$('client-id').value=account.clientId;
 $('account-updated').textContent=account.updated?'Oppdatert '+account.updated+' · automatisk hvert minutt':'';
 const channels=$('live-list');channels.replaceChildren();
 const filter=$('live-search').value.toLowerCase().trim();
 list.filter(x=>[x.channel,x.name,x.game,x.title].some(y=>String(y||'').toLowerCase().includes(filter))).forEach(x=>{
  if(!valid(x.channel))return;
  const b=document.createElement('button');b.type='button';b.className='streamLiveCard';b.classList.toggle('selected',prefs.channel===x.channel);
  const left=document.createElement('span'),name=document.createElement('b'),detail=document.createElement('small'),count=document.createElement('span');
  name.textContent=x.name||x.channel;detail.textContent=[x.game,x.title].filter(Boolean).join(' · ');left.append(name,detail);
  count.className='streamLiveCount';count.textContent='● '+Number(x.viewers||0).toLocaleString('nb-NO');b.append(left,count);
  b.onclick=()=>{watch(x.channel);if(prefs.theatre){accountOpen=false;$('account').hidden=true;}};channels.append(b);
 });
 if(account.user&&!list.length&&!account.busy){const no=document.createElement('p');no.textContent='None of your followed channels are live right now.';channels.append(no);}
 chatSync();
}
function accountSchedule(){clearTimeout(accountTimer);if(root&&!detached)accountTimer=setTimeout(()=>accountUpdate('twitch-state'),['starting','pending','loading','restoring'].includes(account.status)||account.busy?2000:60000)}
async function accountUpdate(action='twitch-state',extra={}){
 if(!root||detached)return;if(accountBusy&&action==='twitch-state')return;
 const n=++accountSeq;accountBusy=true;clearTimeout(accountTimer);
 const r=await twitchRequest(action,extra);if(n!==accountSeq||!root||detached)return;
 accountBusy=false;if(r.ok)account=r;else account={...account,result:r.result};renderAccount();accountSchedule();
}
function stopAccount(){clearTimeout(accountTimer);accountSeq++;accountBusy=false;}
function updateTheatre(){
 if(!root)return;const on=!!prefs.theatre&&!detached&&!videoOnly;
 const wide=videoOnly&&!detached;
 root.classList.toggle('streamVideoOnly',wide);document.body.classList.toggle('nexusVideoOnly',wide);
 $('video-only').setAttribute('aria-pressed',String(wide));$('video-exit').hidden=!wide;
 root.classList.toggle('streamTheatre',on);document.body.classList.toggle('nexusTheatre',on);
 $('theatre').textContent=on?'Exit theatre':'▣ Theatre mode';$('theatre').setAttribute('aria-pressed',String(on));
 $('now').textContent=prefs.channel?'▶ '+prefs.channel:'No channel selected';
 if($('account'))$('account').hidden=!accountOpen;
}
function toggleTheatre(value){if(!root)return {ok:false,result:'Åpne Streaming først.'};videoOnly=false;prefs.theatre=typeof value==='boolean'?value:!prefs.theatre;accountOpen=false;save();updateTheatre();return {ok:true,last:prefs.theatre?'Theatre mode aktivert.':'Theatre mode avsluttet.'}}
function toggleVideoOnly(value){
 if(!root||detached)return {ok:false,result:'Open the player first.'};
 videoOnly=typeof value==='boolean'?value:!videoOnly;
 accountOpen=false;updateTheatre();
 if(videoOnly)$('video-exit').focus?.();else $('video-only').focus?.();
 return {ok:true,last:videoOnly?'Windowed fullscreen enabled.':'Windowed fullscreen closed.'};
}
function external(channel,chat=false){if(!valid(channel))return;window.open('https://www.twitch.tv/'+(chat?'popout/':'')+channel+(chat?'/chat?popout=':''),'_blank','noopener,noreferrer')}
function release(){clearTimeout(timer);timer=null;serial++;busy=false;generation='';last='';attemptedPlay=false;buffer=null;media=null;const v=$('video');if(v){v.pause();v.removeAttribute('src');v.load();}if(objectUrl){URL.revokeObjectURL(objectUrl);objectUrl='';}}
function clearPlayer(){release();chatStop();if($('embed'))$('embed').removeAttribute('src');if($('video'))$('video').hidden=true;if($('embed'))$('embed').hidden=true;if($('placeholder'))$('placeholder').hidden=false;}
function frames(){const c=prefs.channel;if(!valid(c)||!root)return;const parent=encodeURIComponent(location.hostname);$('placeholder').hidden=true;chatSync();
 if(prefs.mode==='twitch'){$('video').hidden=true;$('embed').hidden=false;$('embed').src='https://player.twitch.tv/?channel='+c+'&parent='+parent+'&autoplay=true&muted='+!!prefs.muted;msg('Twitch · avspilling i offisiell spiller');}
 else{$('embed').hidden=true;$('video').hidden=false;$('video').muted=!!prefs.muted;}
}
function codec(bytes){const b=new Uint8Array(bytes);let video='',audio=false;for(let i=4;i+7<b.length;i++){const tag=String.fromCharCode(...b.subarray(i,i+4));if(tag==='avcC'&&b[i+4]===1)video='avc1.'+[...b.subarray(i+5,i+8)].map(x=>x.toString(16).padStart(2,'0')).join('');if(tag==='mp4a')audio=true;}return video?'video/mp4; codecs="'+video+(audio?', mp4a.40.2':'')+'"':'';}
async function bytes(session,file){const r=await fetch('/stream-media?session='+session+'&file='+file,{headers:{'X-Nexus-Token':token},cache:'no-store'});if(!r.ok)throw Error('Segment ikke tilgjengelig');return r.arrayBuffer();}
function append(sb,data){return new Promise((resolve,reject)=>{const finish=()=>{sb.removeEventListener('error',fail);resolve()};const fail=()=>{sb.removeEventListener('updateend',finish);reject(Error('Videosegment kunne ikke spilles'))};sb.addEventListener('updateend',finish,{once:true});sb.addEventListener('error',fail,{once:true});try{sb.appendBuffer(data)}catch(e){sb.removeEventListener('updateend',finish);sb.removeEventListener('error',fail);reject(e)}})}
async function init(session,seq){const data=await bytes(session,'init.mp4');if(seq!==serial)return false;const type=codec(data);if(!type||!window.MediaSource||!MediaSource.isTypeSupported(type)){msg('Denne videokodeken støttes ikke av nettleseren. Velg Twitch eller annen kvalitet.');return false;}
 const m=new MediaSource();media=m;const v=$('video');objectUrl=URL.createObjectURL(m);v.src=objectUrl;await new Promise((resolve,reject)=>{m.addEventListener('sourceopen',resolve,{once:true});m.addEventListener('sourceclose',reject,{once:true});setTimeout(reject,5000)});if(seq!==serial)return false;buffer=m.addSourceBuffer(type);await append(buffer,data);generation=session;last='';return true;}
function schedule(){if(active&&root&&!detached&&prefs.mode==='local')timer=setTimeout(poll,1300)}
async function poll(){if(busy||!root||!active||detached||prefs.mode!=='local')return;busy=true;const seq=serial;try{
 const s=await request('state');if(seq!==serial)return;if(!s.ok){msg(s.result);return;}msg(s.result);if(s.status==='ended'){active=false;chatStop();syncOwner();return;}if(!s.session||!s.segments?.length)return;
 if(generation!==s.session){if(objectUrl){release();schedule();return;}if(!await init(s.session,seq))return;}
 if(seq!==serial||!buffer)return;const sb=buffer,v=$('video');let list=s.segments;if(last){const idx=list.indexOf(last);if(idx>=0)list=list.slice(idx+1);else if(list[0]>last){release();schedule();return;}else list=[];}else list=list.slice(-3);
 for(const name of list){const data=await bytes(s.session,name);if(seq!==serial)return;await append(sb,data);if(seq!==serial)return;last=name;}
 if(sb.buffered.length){const start=sb.buffered.start(0),end=sb.buffered.end(sb.buffered.length-1);if(v.currentTime<start||end-v.currentTime>18)v.currentTime=Math.max(start,end-3);if(!sb.updating&&v.currentTime-start>35)sb.remove(start,v.currentTime-15);if(!attemptedPlay){attemptedPlay=true;v.play().catch(()=>{});}}
 }catch{if(seq===serial){msg('Venter på neste videosegment…');release();schedule();}}finally{if(seq===serial){busy=false;schedule();}}}
function draw(){if(!root)return;chatStop();root.innerHTML=`<section class="streamHero"><div class="streamHeroTitle"><h1>NEXUS Media Player <span class="streamVersion">v1.2.2</span></h1><p>Twitch · live video & chat</p></div><div class="streamToolbar"><span id="stream-now" class="streamNow">No channel selected</span><button id="stream-follow" title="Followed live channels">Connect Twitch</button><button id="stream-theatre" aria-pressed="false">▣ Theatre mode</button><button id="stream-video-only" aria-pressed="false" title="Windowed fullscreen (Alt+V) — video only">⛶ Windowed fullscreen</button></div></section>
<section id="stream-account" class="panel streamAccount" hidden><div class="streamAccountHead"><h2>Followed live channels</h2><div><button id="stream-account-refresh">Refresh</button><button id="stream-account-chat" class="primary" hidden>Enable chat</button><button id="stream-account-logout">Disconnect</button><button id="stream-account-close" aria-label="Close">×</button></div></div><p id="stream-account-state" role="status"></p><div id="stream-account-login"><p id="stream-client-help">First time: create a <b>Public</b> app i <a target="_blank" rel="noopener noreferrer" href="https://dev.twitch.tv/console/apps">Twitch Developer Console ↗</a> (use a unique application name, redirect URL <code>http://localhost:3000</code>, choose a suitable category). Copy the Client ID. Do not enter a Client Secret or password.</p><form id="stream-twitch-form"><input id="stream-client-id" placeholder="Twitch Client ID" autocomplete="off" maxlength="80" required><button type="submit" class="primary">Sign in with Twitch</button></form></div><div id="stream-account-activate" hidden><div class="streamCode" id="stream-account-code"></div><button id="stream-activate" class="primary">Open Twitch and authorize</button><small>Authorize followed channels, read and send chat messages.</small></div><button id="stream-account-cancel" hidden>Cancel sign-in</button><input id="stream-live-search" placeholder="Search followed live channels…" autocomplete="off"><div id="stream-live-list" class="streamLiveList"></div><small id="stream-account-updated"></small> <a href="https://www.twitch.tv/settings/connections" target="_blank" rel="noopener noreferrer">Manage Twitch access</a></section>
<section class="panel streamControls"><form id="stream-form"><label>Channel<input id="stream-channel" placeholder="e.g. shroud" maxlength="100" autocomplete="off"></label><label>Playback<select id="stream-mode"><option value="twitch">Official Twitch player</option><option value="local">Local · Streamlink</option></select></label><label>Quality<select id="stream-quality"><option value="best">Best available</option><option value="720p60,720p,best">720p</option><option value="480p,best">480p</option><option value="360p,best">360p</option></select></label><button class="primary" type="submit">▶ Watch stream</button><button id="stream-stop" type="button">■ Stop</button></form><div class="streamRow"><span id="stream-status" role="status">Select a channel</span><button id="stream-mute">Mute / unmute</button><button id="stream-web">Twitch ↗</button><button id="stream-chatlink">Chat ↗</button></div><details><summary>Playback engine setup</summary><p id="stream-deps">Checking playback engine…</p><button id="stream-engine" type="button">Install local playback engine</button><p>Install the local engine once to use Streamlink and FFmpeg. The official Twitch player may require its own login. Local playback depends on the stream and network; advertisements and interruptions may still occur.</p></details><div class="streamUpdate"><small id="stream-update-status" role="status">Checking installed version…</small><button id="stream-update-button" type="button">Check for updates</button></div></section><div class="streamGrid"><div class="streamStage"><div id="stream-placeholder" class="streamEmpty"><span>▶</span><h2>Select a channel</h2><p>Video appears here.</p></div><video id="stream-video" controls playsinline hidden></video><iframe id="stream-embed" title="Twitch video" allow="autoplay; fullscreen" allowfullscreen referrerpolicy="origin" hidden></iframe><button id="stream-video-exit" type="button" class="streamVideoExit" title="Exit windowed fullscreen (Esc or Alt+V)" aria-label="Exit windowed fullscreen" hidden>⤡</button></div><div class="streamChat"><div class="streamChatTitle">LIVE CHAT</div><div id="stream-chat-messages" class="streamChatMessages" role="log" aria-live="off"></div><div class="streamChatBottom"><small id="stream-chat-status" role="status">Select a channel.</small><button id="stream-chat-auth" hidden>Sign in / enable chat</button><div id="stream-emote-picker" class="streamEmotePicker" hidden><input id="stream-emote-search" placeholder="Search Twitch / 7TV…" autocomplete="off" aria-label="Søk etter emotes"><small id="stream-emote-count"></small><div id="stream-emote-list" class="streamEmoteList"></div></div><form id="stream-chat-form"><button id="stream-emote-toggle" type="button" title="Twitch og 7TV emotes" aria-label="Velg emote">☺</button><input id="stream-chat-input" maxlength="450" placeholder="Send a message…" autocomplete="off" disabled><button id="stream-chat-send" type="submit" disabled>Send</button></form></div></div></div><div class="streamCinemaControls"><button id="stream-cinema-mute">Mute / unmute</button><button id="stream-cinema-stop">■ Stop</button><span id="stream-cinema-status"></span></div>`;
 $('channel').value=prefs.channel;$('mode').value=prefs.mode;$('quality').value=prefs.quality;
 $('form').onsubmit=e=>{e.preventDefault();watch($('channel').value)};$('stop').onclick=()=>action('stop');$('mute').onclick=()=>action(prefs.muted?'unmute':'mute');$('web').onclick=()=>external(prefs.channel);$('chatlink').onclick=()=>external(prefs.channel,true);
 $('video-only').onclick=()=>toggleVideoOnly();$('video-exit').onclick=()=>toggleVideoOnly(false);$('theatre').onclick=()=>toggleTheatre();$('follow').onclick=()=>{accountOpen=!accountOpen;$('account').hidden=!accountOpen;if(accountOpen)accountUpdate('twitch-state')};$('account-close').onclick=()=>{accountOpen=false;$('account').hidden=true};
 if(CLIENT_ID){$('client-id').value=CLIENT_ID;$('client-id').hidden=true;$('client-help').textContent='Connect your Twitch account. No developer account needed.';}
 $('twitch-form').onsubmit=e=>{e.preventDefault();accountUpdate('twitch-login',{clientId:CLIENT_ID||$('client-id').value.trim()})};
 $('activate').onclick=()=>{const c=account.code;if(!/^[A-Za-z0-9-]{4,30}$/.test(c))return;fetch('/api?action=twitch-activate&code='+encodeURIComponent(c),{headers:{'X-Nexus-Token':token},cache:'no-store'}).then(r=>r.json()).then(r=>{if(!r.ok)msg(r.result)}).catch(()=>msg('Open twitch.tv/activate in your normal browser and enter the displayed code.'));};
 $('account-chat').onclick=chatAuthorize;$('chat-auth').onclick=chatAuthorize;$('chat-form').onsubmit=e=>{e.preventDefault();chatSend()};$('emote-toggle').onclick=()=>{const el=$('emote-picker');el.hidden=!el.hidden;if(!el.hidden){renderEmotePicker();$('emote-search').focus?.();}};$('emote-search').oninput=renderEmotePicker;
 $('account-cancel').onclick=()=>accountUpdate('twitch-cancel');$('account-logout').onclick=()=>accountUpdate('twitch-logout');$('account-refresh').onclick=()=>accountUpdate('twitch-refresh');$('live-search').oninput=renderAccount;
 $('cinema-mute').onclick=()=>action(prefs.muted?'unmute':'mute');$('cinema-stop').onclick=()=>action('stop');
 renderAccount();updateTheatre();accountUpdate('twitch-state');
 $('mode').onchange=()=>{$('quality').disabled=$('mode').value!=='local'};$('mode').onchange();
 $('engine').onclick=()=>engine('install');engine();
 $('update-button').onclick=()=>updater(updateState==='available'?'install':updateState==='ready'?'restart':'check');updater();
}
async function watch(input){let c=String(input||'').trim().replace(/^https?:\/\/(?:www\.)?twitch\.tv\//i,'').replace(/\/$/,'').toLowerCase();if(!valid(c)){msg('Skriv Twitch-brukernavn eller kanaladresse.');return {ok:false,result:'Ugyldig Twitch-kanal.'};}
 const mode=$('mode')?.value||prefs.mode,quality=$('quality')?.value||prefs.quality;
 clearPlayer();prefs={...prefs,channel:c,mode,quality};active=true;save();updateTheatre();renderAccount();if($('channel'))$('channel').value=c;
 if(mode==='local'){msg('Starting local playback…');const seq=serial,s=await request('start',{channel:c,quality});if(seq!==serial)return {ok:false,result:'Avbrutt.'};if(!s.ok){active=false;chatStop();syncOwner();msg(s.result);$('deps')?.closest('details')?.setAttribute('open','');engine();return s;}frames();schedule();}
 else{const seq=serial;await request('stop');if(seq===serial&&active&&root)frames();}return {ok:true,last:'Viser '+c};
}
function resume(){if(!root||detached||!active||!valid(prefs.channel))return;frames();if(prefs.mode==='local')schedule();}
async function action(name,channel){if(!popout&&detached&&popup&&!popup.closed&&name!=='pop'){popup.postMessage({type:'stream-action',name,channel},location.origin);return {ok:true,last:'Kommando sendt til streamingvinduet.'}}
 if(name==='watch')return watch(channel);
 if(name==='video-only')return toggleVideoOnly();
 if(name==='video-only-on')return toggleVideoOnly(true);
 if(name==='video-only-off')return toggleVideoOnly(false);
 if(name==='theatre')return toggleTheatre();
 if(name==='theatre-on')return toggleTheatre(true);
 if(name==='theatre-off')return toggleTheatre(false);
 if(name==='stop'){active=false;syncOwner();clearPlayer();await request('stop');msg('Stoppet.');return {ok:true,last:'Stream stoppet.'};}
 if(name==='mute'||name==='unmute'){if(prefs.mode==='twitch'&&active)return {ok:false,result:'Bruk lydknappen i Twitch-spilleren. Stemmemuting støttes i lokal modus.'};prefs.muted=name==='mute';save();if($('video'))$('video').muted=prefs.muted;return {ok:true,last:prefs.muted?'Stream dempet.':'Lyd aktivert.'};}
 return {ok:false,result:'Ukjent streamingkommando.'};}
function mount(el,options){root=el;accountOpen=false;videoOnly=false;token=options.token||'';popout=!!options.popout;draw();if(popout){active=!!options.active;resume();}else if(detached)msg('Avspilling i separat vindu.');else resume();}
function unmount(){if(!root)return;clearTimeout(updateTimer);stopAccount();document.body.classList.remove('nexusTheatre');document.body.classList.remove('nexusVideoOnly');videoOnly=false;clearPlayer();root=null;if(!detached){active=false;request('stop');}}
window.addEventListener('message',e=>{if(e.origin!==location.origin)return;if(!popout&&e.source===popup&&e.data?.type==='stream-state'){prefs={...prefs,...e.data.prefs};active=!!e.data.active;}else if(!popout&&e.source===popup&&e.data?.type==='stream-ready'){popup.postMessage({type:'stream-init',prefs,active},location.origin);}else if(popout&&e.source===window.opener){if(e.data?.type==='stream-init'){prefs={...prefs,...e.data.prefs};active=!!e.data.active;draw();resume();}if(e.data?.type==='stream-action')action(e.data.name,e.data.channel);}else return;});
setInterval(()=>{if(!popout&&detached&&popup?.closed){detached=false;popup=null;try{prefs={...prefs,...JSON.parse(localStorage.getItem(key)||'{}')}}catch{}if(root){draw();resume();}else{active=false;request('stop');}}},600);
document.addEventListener('keydown',e=>{if(!root||detached)return;if(e.key==='Escape'&&videoOnly){e.preventDefault();toggleVideoOnly(false);}else if(e.key==='Escape'&&prefs.theatre){e.preventDefault();toggleTheatre(false);}else if(e.altKey&&e.key.toLowerCase()==='v'){e.preventDefault();toggleVideoOnly();}else if(e.altKey&&e.key.toLowerCase()==='t'){e.preventDefault();toggleTheatre();}});
window.NexusStreaming={mount,unmount,action,codec,ownsTheatre:()=>!!root||!!(detached&&popup&&!popup.closed)};
if(document.getElementById('stream-window-root')){const t=decodeURIComponent(location.hash.slice(1));history.replaceState(null,'',location.pathname);mount(document.getElementById('stream-window-root'),{token:t,popout:true});if(window.opener)window.opener.postMessage({type:'stream-ready'},location.origin);}
})();
