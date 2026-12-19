// Public Twitch and 7TV chat artwork metadata. No chat text is sent to these APIs.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

internal sealed class TwitchChatAssets {
    sealed class Badge { public string key="",name="",url=""; }
    sealed class Emote { public string name="",url="",source=""; }
    sealed class Entry {
        public Dictionary<string,Badge> badges=new Dictionary<string,Badge>();
        public Dictionary<string,Emote> emotes=new Dictionary<string,Emote>();
        public DateTime next=DateTime.MinValue;
        public bool partial;
    }
    readonly object gate=new object();
    readonly Dictionary<string,Entry> channels=new Dictionary<string,Entry>(StringComparer.OrdinalIgnoreCase);
    Entry global=new Entry();
    bool busy,closed; long revision;
    static object Get(object obj,string key){object result;var d=obj as Dictionary<string,object>;return d!=null&&d.TryGetValue(key,out result)?result:null;}
    static string Str(object obj,string key){return Convert.ToString(Get(obj,key))??"";}
    static IList Rows(object obj,string key){return Get(obj,key) as IList??new object[0];}
    static bool Id(string x){return Regex.IsMatch(x??"",@"^[a-zA-Z0-9_-]{1,100}$");}
    static bool Name(string x){return x.Length>0&&x.Length<=100&&!Regex.IsMatch(x,@"\s");}
    static bool Cdn(string x){Uri u;return Uri.TryCreate(x,UriKind.Absolute,out u)&&u.Scheme=="https"&&u.Host=="static-cdn.jtvnw.net"&&u.IsDefaultPort&&u.UserInfo=="";}
    static object Http(string url,string client,string bearer,bool missingOk=false){
        ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
        var r=(HttpWebRequest)WebRequest.Create(url);r.AllowAutoRedirect=false;r.Timeout=8000;r.ReadWriteTimeout=8000;r.UserAgent="NEXUS-Media-Player";r.Accept="application/json";
        if(url.StartsWith("https://api.twitch.tv/helix/",StringComparison.Ordinal)){r.Headers["Client-Id"]=client;r.Headers["Authorization"]="Bearer "+bearer;}
        try{
            using(var response=(HttpWebResponse)r.GetResponse())using(var input=response.GetResponseStream())using(var output=new MemoryStream()){
                var b=new byte[8192];int count;while((count=input.Read(b,0,b.Length))>0){if(output.Length+count>8*1024*1024)throw new IOException("Metadata too large");output.Write(b,0,count);}
                return new JavaScriptSerializer(){MaxJsonLength=8*1024*1024,RecursionLimit=40}.DeserializeObject(System.Text.Encoding.UTF8.GetString(output.ToArray()));
            }
        }catch(WebException e){var res=e.Response as HttpWebResponse;if(res!=null){using(res){if(missingOk&&res.StatusCode==HttpStatusCode.NotFound)return null;}}throw;}
    }
    static void Badges(Entry e,object json){
        foreach(var set in Rows(json,"data")){var key=Str(set,"set_id");if(!Id(key))continue;
            foreach(var v in Rows(set,"versions")){string id=Str(v,"id"),url=Str(v,"image_url_2x");if(!Id(id)||!Cdn(url)||e.badges.Count>=2000)continue;
                string k=key+"/"+id;e.badges[k]=new Badge{key=k,name=Str(v,"title")==""?key:Str(v,"title"),url=url};}
        }
    }
    static void TwitchEmotes(Entry e,object json){
        foreach(var v in Rows(json,"data")){string id=Str(v,"id"),name=Str(v,"name");if(!Id(id)||!Name(name)||e.emotes.Count>=3000)continue;
            e.emotes["twitch:"+name]=new Emote{name=name,url="https://static-cdn.jtvnw.net/emoticons/v2/"+id+"/default/dark/2.0",source="twitch"};}
    }
    static void Seven(Entry e,object json){
        foreach(var v in Rows(json,"emotes")){string id=Str(v,"id"),name=Str(v,"name");if(!Id(id)||!Name(name)||e.emotes.Count>=3000)continue;
            var files=Rows(Get(Get(v,"data"),"host"),"files");string file="";
            foreach(var f in files){string n=Str(f,"name");if(n=="2x.webp"){file=n;break;}if(n=="1x.webp")file=n;}
            if(file=="")continue;
            e.emotes["7tv:"+name]=new Emote{name=name,url="https://cdn.7tv.app/emote/"+id+"/"+file,source="7tv"};}
    }
    static void Attempt(Entry e,Action run){try{run();}catch{e.partial=true;}}
    static Entry Global(string client,string token){
        var e=new Entry();
        Attempt(e,()=>Badges(e,Http("https://api.twitch.tv/helix/chat/badges/global",client,token)));
        Attempt(e,()=>TwitchEmotes(e,Http("https://api.twitch.tv/helix/chat/emotes/global",client,token)));
        Attempt(e,()=>Seven(e,Http("https://7tv.io/v3/emote-sets/global","","")));
        e.next=DateTime.UtcNow.AddMinutes(e.partial?1:15);return e;
    }
    static Entry Channel(string channel,string client,string token){
        var e=new Entry();string uid="";
        Attempt(e,()=>{foreach(var u in Rows(Http("https://api.twitch.tv/helix/users?login="+Uri.EscapeDataString(channel),client,token),"data")){uid=Str(u,"id");break;}});
        if(Regex.IsMatch(uid,@"^[0-9]{1,25}$")){
            Attempt(e,()=>Badges(e,Http("https://api.twitch.tv/helix/chat/badges?broadcaster_id="+uid,client,token)));
            Attempt(e,()=>Seven(e,Get(Http("https://7tv.io/v3/users/twitch/"+uid,"","",true),"emote_set")));
        }else e.partial=true;
        e.next=DateTime.UtcNow.AddMinutes(e.partial?1:5);return e;
    }
    public object State(string channel,string client,string token){
        if(!Regex.IsMatch(channel??"", @"^[a-zA-Z0-9_]{1,25}$"))return new {ok=false};
        lock(gate){
            if(closed)return new {ok=false};
            Entry entry;channels.TryGetValue(channel,out entry);
            bool g=global.next<=DateTime.UtcNow,c=entry==null||entry.next<=DateTime.UtcNow;
            if(!busy&&(g||c)){
                busy=true;var worker=new Thread(delegate(){
                    try{
                        Entry a=g?Global(client,token):null,b=c?Channel(channel,client,token):null;
                        lock(gate){if(closed)return;
                            if(a!=null){if(a.partial){foreach(var p in global.badges)if(!a.badges.ContainsKey(p.Key))a.badges[p.Key]=p.Value;foreach(var p in global.emotes)if(!a.emotes.ContainsKey(p.Key))a.emotes[p.Key]=p.Value;}global=a;}
                            if(b!=null){if(channels.Count>=16&&!channels.ContainsKey(channel))channels.Clear();Entry old;if(b.partial&&channels.TryGetValue(channel,out old)){foreach(var p in old.badges)if(!b.badges.ContainsKey(p.Key))b.badges[p.Key]=p.Value;foreach(var p in old.emotes)if(!b.emotes.ContainsKey(p.Key))b.emotes[p.Key]=p.Value;}channels[channel]=b;}revision++;}
                    }finally{lock(gate)busy=false;}
                });worker.IsBackground=true;worker.Start();
            }
            var badges=new Dictionary<string,Badge>(global.badges);var emotes=new Dictionary<string,Emote>(global.emotes);
            if(entry!=null){foreach(var p in entry.badges)badges[p.Key]=p.Value;foreach(var p in entry.emotes)emotes[p.Key]=p.Value;}
            return new {ok=true,loading=busy&&(g||c),updated=revision,partial=global.partial||(entry!=null&&entry.partial),badges=new List<Badge>(badges.Values).ToArray(),emotes=new List<Emote>(emotes.Values).ToArray()};
        }
    }
    public void Shutdown(){lock(gate){closed=true;channels.Clear();global=new Entry();}}
}
