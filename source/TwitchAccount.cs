// Official Twitch device-code OAuth for a user-registered public client.
// Tokens stay in the Windows bridge and are stored using per-user DPAPI.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

internal sealed class TwitchAccount {
    const string FollowScope="user:read:follows", Scope="user:read:follows chat:read chat:edit", IdBase="https://id.twitch.tv/oauth2/", ApiBase="https://api.twitch.tv/helix/";
    static readonly string Vault=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NEXUS-Media-Player","twitch.dpapi");
    static readonly byte[] Purpose=Encoding.UTF8.GetBytes("NEXUS-Media-Player/Twitch/v1");
    readonly object gate=new object();
    readonly TwitchChat chat=new TwitchChat();
    readonly TwitchChatAssets assets=new TwitchChatAssets();
    bool chatAllowed;
    string client="",access="",refresh="",user="",uid="",device="",code="",status="idle",notice="Koble til Twitch for å se fulgte livekanaler.";
    DateTime expires=DateTime.MinValue,next=DateTime.MinValue,lastRefresh=DateTime.MinValue,validated=DateTime.MinValue,backoff=DateTime.MinValue;
    int interval=5,epoch;bool loaded,busy,closed;
    List<object> streams=new List<object>();
    sealed class Fault:Exception {public int Code;public Fault(int c,string message):base(message){Code=c;}}
    static Dictionary<string,object> Dict(object x){return x as Dictionary<string,object>;}
    static object Get(object x,string k){object v;var d=Dict(x);return d!=null&&d.TryGetValue(k,out v)?v:null;}
    static string Str(object x,string k){return Convert.ToString(Get(x,k),CultureInfo.InvariantCulture)??"";}
    static int Number(object x,string k,int fallback){int value;return Int32.TryParse(Str(x,k),out value)?value:fallback;}
    static string Escape(string x){return Uri.EscapeDataString(x??"");}
    static bool ValidClient(string x){return Regex.IsMatch(x??"",@"^[a-zA-Z0-9]{15,80}$");}
    static Dictionary<string,object> Json(string x){return new JavaScriptSerializer(){MaxJsonLength=4*1024*1024,RecursionLimit=32}.DeserializeObject(x) as Dictionary<string,object>;}
    static Dictionary<string,object> Http(string url,string body=null,string bearer=null,string cid=null,bool validate=false){
        ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
        var req=(HttpWebRequest)WebRequest.Create(url);
        req.AllowAutoRedirect=false;req.Timeout=12000;req.ReadWriteTimeout=12000;req.Accept="application/json";req.UserAgent="NEXUS-Media-Player";
        if(!String.IsNullOrEmpty(bearer))req.Headers["Authorization"]=(validate?"OAuth ":"Bearer ")+bearer;
        if(!String.IsNullOrEmpty(cid))req.Headers["Client-Id"]=cid;
        if(body!=null){req.Method="POST";req.ContentType="application/x-www-form-urlencoded";byte[] bytes=Encoding.UTF8.GetBytes(body);req.ContentLength=bytes.Length;using(var output=req.GetRequestStream())output.Write(bytes,0,bytes.Length);}
        try{using(var res=(HttpWebResponse)req.GetResponse())using(var r=new StreamReader(res.GetResponseStream())){string text=r.ReadToEnd();return Json(text)??new Dictionary<string,object>();}}
        catch(WebException e){var res=e.Response as HttpWebResponse;if(res==null)throw new Fault(0,"Nettverksfeil");using(res){int c=(int)res.StatusCode;string msg="";try{using(var r=new StreamReader(res.GetResponseStream()))msg=Str(Json(r.ReadToEnd()),"message");}catch{}throw new Fault(c,msg);}}
    }
    void Store(){
        Directory.CreateDirectory(Path.GetDirectoryName(Vault));
        byte[] raw=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(new {client=client,access=access,refresh=refresh}));
        string tmp=Vault+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllBytes(tmp,ProtectedData.Protect(raw,Purpose,DataProtectionScope.CurrentUser));if(File.Exists(Vault))File.Replace(tmp,Vault,null);else File.Move(tmp,Vault);}
        finally{Array.Clear(raw,0,raw.Length);try{if(File.Exists(tmp))File.Delete(tmp);}catch{}}
    }
    void Load(){
        if(loaded)return;loaded=true;
        try{if(!File.Exists(Vault))return;if(new FileInfo(Vault).Length>65536)throw new Exception();
            byte[] raw=ProtectedData.Unprotect(File.ReadAllBytes(Vault),Purpose,DataProtectionScope.CurrentUser);
            try{var data=Json(Encoding.UTF8.GetString(raw));client=Str(data,"client");access=Str(data,"access");refresh=Str(data,"refresh");if(!ValidClient(client)||access==""||refresh=="")throw new Exception();status="restoring";notice="Kobler til lagret Twitch-konto…";}finally{Array.Clear(raw,0,raw.Length);}
        }catch{client="";access="";refresh="";status="idle";notice="Kunne ikke åpne lagret Twitch-tilkobling. Logg inn på nytt.";}
    }
    void Clear(bool forget){
        chat.Stop();chatAllowed=false;epoch++;busy=false;access="";refresh="";user="";uid="";device="";code="";streams=new List<object>();status="idle";next=DateTime.MinValue;validated=DateTime.MinValue;lastRefresh=DateTime.MinValue;backoff=DateTime.MinValue;
        if(forget)try{if(File.Exists(Vault))File.Delete(Vault);}catch{notice="Kunne ikke slette lokal Twitch-tilkobling.";}
    }
    bool Current(int n){return !closed&&epoch==n;}
    void Work(Action<int> action){
        if(busy||closed)return;busy=true;int n=epoch;
        var t=new Thread(delegate(){
            try{action(n);}
            catch(Fault e){lock(gate){if(Current(n)){if(e.Code==401||((e.Code==400)&&status=="loading"&&user=="")){Clear(true);notice="Twitch-tilkoblingen er utløpt. Logg inn på nytt.";}else{status=access!=""?"connected":"idle";notice=e.Code==429?"Twitch begrenser forespørsler. Prøver igjen senere.":status=="idle"?"Twitch-innlogging feilet. Kontroller at Client ID tilhører en Public-app.":"Kunne ikke hente Twitch akkurat nå. Prøver igjen senere.";next=DateTime.UtcNow.AddSeconds(60);if(e.Code==429)backoff=next;}}}}
            catch{lock(gate){if(Current(n)){status=access!=""?"connected":"idle";notice="Twitch kunne ikke nås eller lokal lagring feilet. Prøv igjen.";next=DateTime.UtcNow.AddSeconds(60);}}}
            finally{lock(gate){if(Current(n))busy=false;}}
        });t.IsBackground=true;t.Start();
    }
    void Begin(int n,string id){
        var data=Http(IdBase+"device","client_id="+Escape(id)+"&scopes="+Escape(Scope));
        lock(gate){if(!Current(n))return;
            device=Str(data,"device_code");code=Str(data,"user_code");
            if(device==""||!Regex.IsMatch(code,@"^[A-Za-z0-9-]{4,30}$"))throw new Exception();
            interval=Math.Max(5,Math.Min(60,Number(data,"interval",5)));expires=DateTime.UtcNow.AddSeconds(Math.Min(1800,Math.Max(1,Number(data,"expires_in",1800))));
            next=DateTime.UtcNow.AddSeconds(interval);status="pending";notice="Åpne Twitch og godkjenn tilgang med koden.";
        }
    }
    void SavePair(int n,Dictionary<string,object> data){
        string a=Str(data,"access_token"),r=Str(data,"refresh_token");
        if(a==""||r=="")throw new Exception();
        lock(gate){if(!Current(n))return;chat.Stop();chatAllowed=false;access=a;refresh=r;device="";code="";status="loading";validated=DateTime.MinValue;Store();}
    }
    void Poll(int n,string id,string d){
        Dictionary<string,object> result;
        try{result=Http(IdBase+"token","client_id="+Escape(id)+"&scopes="+Escape(Scope)+"&device_code="+Escape(d)+"&grant_type="+Escape("urn:ietf:params:oauth:grant-type:device_code"));}
        catch(Fault e){lock(gate){if(!Current(n))return;if(e.Message=="authorization_pending"||e.Message=="slow_down"||e.Code==429||e.Code==0){if(e.Message=="slow_down"||e.Code==429)interval=Math.Min(60,interval+5);next=DateTime.UtcNow.AddSeconds(interval);return;}device="";code="";status="idle";notice="Innloggingen ble avvist eller utløpt. Prøv igjen.";}return;}
        SavePair(n,result);Fetch(n);
    }
    bool Renew(int n,string id,string r){
        Dictionary<string,object> pair;
        try{pair=Http(IdBase+"token","grant_type=refresh_token&client_id="+Escape(id)+"&refresh_token="+Escape(r));}
        catch(Fault e){if(e.Code==400||e.Code==401)throw new Fault(401,"expired");throw;}
        SavePair(n,pair);lock(gate){return Current(n);}
    }
    void Fetch(int n){
        string id,a,r,u,login;DateTime valid;bool chatScope;
        lock(gate){if(!Current(n))return;id=client;a=access;r=refresh;u=uid;login=user;valid=validated;chatScope=chatAllowed;}
        for(int attempt=0;attempt<2;attempt++){
            try{
                if(u==""||DateTime.UtcNow-valid>TimeSpan.FromMinutes(55)){
                    var v=Http(IdBase+"validate",null,a,null,true);
                    var scopes=Get(v,"scopes") as IList;
                    if(Str(v,"client_id")!=id||scopes==null||!scopes.Cast<object>().Any(x=>Convert.ToString(x)==FollowScope))throw new Fault(401,"invalid scope");
                    chatScope=scopes.Cast<object>().Any(x=>Convert.ToString(x)=="chat:read")&&scopes.Cast<object>().Any(x=>Convert.ToString(x)=="chat:edit");
                    u=Str(v,"user_id");login=Str(v,"login");if(!Regex.IsMatch(u,@"^[0-9]{1,25}$"))throw new Fault(401,"invalid user");
                    valid=DateTime.UtcNow;
                }
                var result=new List<object>();var seen=new HashSet<string>();var cursors=new HashSet<string>();string cursor="";
                do{
                    lock(gate){if(!Current(n))return;}
                    var page=Http(ApiBase+"streams/followed?user_id="+Escape(u)+"&first=100"+(cursor==""?"":"&after="+Escape(cursor)),null,a,id);
                    var rows=Get(page,"data") as IList;if(rows==null)throw new Exception();
                    foreach(var item in rows){string name=Str(item,"user_login");if(!Regex.IsMatch(name,@"^[A-Za-z0-9_]{1,25}$")||!seen.Add(name))continue;
                        result.Add(new {channel=name,name=Str(item,"user_name"),title=Str(item,"title"),game=Str(item,"game_name"),viewers=Number(item,"viewer_count",0)});
                    }
                    cursor=Str(Get(page,"pagination"),"cursor");
                    if(cursor!=""&&!cursors.Add(cursor))throw new Exception();
                }while(cursor!=""&&cursors.Count<100);
                lock(gate){if(!Current(n))return;streams=result;uid=u;user=login;validated=valid;chatAllowed=chatScope;status="connected";notice=result.Count==0?"Ingen du følger er live akkurat nå.":result.Count+" livekanaler";if(cursor!="")notice+=" (listen er avgrenset)";lastRefresh=DateTime.UtcNow;next=lastRefresh.AddSeconds(60);}return;
            }catch(Fault e){if(e.Code!=401||attempt!=0)throw;if(!Renew(n,id,r))return;lock(gate){if(!Current(n))return;a=access;r=refresh;}valid=DateTime.MinValue;u="";}
        }
    }
    public object Handle(Dictionary<string,object> data){
        lock(gate){if(closed)return new {ok=false,result="NEXUS avsluttes."};Load();
            string action=Str(data,"action");
            if(action=="chat-stop"){chat.StopOwner(Str(data,"owner"));return new {ok=true};}
            if(action=="chat-assets"){
                if(access==""||user=="")return new {ok=false,needsAuth=true};
                return assets.State(Str(data,"channel"),client,access);
            }
            if(action=="chat-state"||action=="chat-send"){
                if(access==""||!chatAllowed||user=="")return new {ok=false,needsAuth=true,result="Godkjenn chat-tilgang med Twitch-kontoen din."};
                if(action=="chat-send")return chat.Send(Str(data,"owner"),Str(data,"channel"),Str(data,"message"));
                long since;if(!Int64.TryParse(Str(data,"revision"),out since))since=-1;
                return chat.State(Str(data,"owner"),Str(data,"channel"),user,access,since);
            }

            if(action=="twitch-logout"){Clear(true);notice="Twitch frakoblet. Du kan også fjerne NEXUS under Twitch Connections.";}
            else if(action=="twitch-cancel"){if(access==""){Clear(false);loaded=false;Load();if(access=="")notice="Innlogging avbrutt.";}}
            else if(action=="twitch-chat-authorize"){if(!busy&&ValidClient(client)){string id=client;Clear(false);client=id;status="starting";notice="Henter kode for chat-tilgang…";Work(n=>Begin(n,id));}}
            else if(action=="twitch-login"){string id=Str(data,"clientId").Trim();if(!ValidClient(id))return new {ok=false,result="Legg inn gyldig Client ID fra Twitch Developer Console."};if(access!="")return new {ok=false,result="Koble fra eksisterende konto først."};if(!busy){Clear(false);client=id;status="starting";notice="Henter innloggingskode…";Work(n=>Begin(n,id));}}
            else if(action!="twitch-state"&&action!="twitch-refresh")return new {ok=false,result="Ukjent Twitch-handling."};
            if(status=="pending"&&DateTime.UtcNow>=expires){device="";code="";status="idle";notice="Koden er utløpt. Logg inn på nytt.";}
            if(!busy&&status=="pending"&&DateTime.UtcNow>=next){string id=client,d=device;next=DateTime.UtcNow.AddSeconds(interval);Work(n=>Poll(n,id,d));}
            if(!busy&&access!=""&&DateTime.UtcNow>=backoff&&(status=="restoring"||DateTime.UtcNow>=next||(action=="twitch-refresh"&&DateTime.UtcNow-lastRefresh>TimeSpan.FromSeconds(10)))){status="loading";notice="Henter livekanaler…";next=DateTime.UtcNow.AddSeconds(60);Work(Fetch);}
            return new {ok=true,status=status,connected=access!="",chatAllowed=chatAllowed,clientId=client,user=user,code=status=="pending"?code:"",busy=busy,result=notice,streams=streams.ToArray(),updated=lastRefresh==DateTime.MinValue?"":lastRefresh.ToLocalTime().ToString("HH:mm")};
        }
    }
    public void Shutdown(){lock(gate){closed=true;epoch++;chat.Shutdown();assets.Shutdown();}}
}
