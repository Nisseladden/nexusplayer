// A local chat client using Twitch's official TLS WebSocket IRC transport.
// Credentials never enter the browser or a command line.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

internal sealed class TwitchChat {
    internal sealed class Message {public string id="",name="",login="",color="",text="",badges="",emotes="";public bool local,notice;}
    internal sealed class Irc {
        public Dictionary<string,string> tags=new Dictionary<string,string>();public string prefix="",command="",target="",text="";
        public string Tag(string k){string v;return tags.TryGetValue(k,out v)?v:"";}
    }
    sealed class Session {
        public ClientWebSocket socket=new ClientWebSocket();
        public CancellationTokenSource cancel=new CancellationTokenSource();
        public object write=new object();
        public string owner,channel,login,token;public string badges="",color="",displayName="";public bool ready,done;
        public DateTime lease;public string status="Kobler til Twitch-chat…";
    }
    readonly object gate=new object();
    readonly List<Message> messages=new List<Message>();
    readonly Queue<DateTime> sends=new Queue<DateTime>();
    Session current;long revision;DateTime retry=DateTime.MinValue;
    readonly Timer leaseTimer;
    public TwitchChat(){leaseTimer=new Timer(delegate(object unused){lock(gate){if(current!=null&&DateTime.UtcNow>current.lease)StopLocked();}},null,5000,5000);}
    static string Unescape(string s){
        var b=new StringBuilder();for(int i=0;i<s.Length;i++){char c=s[i];if(c=='\\'&&i+1<s.Length){c=s[++i];c=c=='s'?' ':c==':'?';':c=='r'?'\r':c=='n'?'\n':c;}b.Append(c);}return b.ToString();
    }
    internal static Irc Parse(string line){
        var x=new Irc();if(String.IsNullOrEmpty(line))return x;
        if(line[0]=='@'){int n=line.IndexOf(' ');if(n<0)return x;foreach(string p in line.Substring(1,n-1).Split(';')){int eq=p.IndexOf('=');if(eq>0)x.tags[p.Substring(0,eq)]=Unescape(p.Substring(eq+1));}line=line.Substring(n+1);}
        if(line.StartsWith(":")){int n=line.IndexOf(' ');if(n<0)return x;x.prefix=line.Substring(1,n-1);line=line.Substring(n+1);}
        int colon=line.IndexOf(" :",StringComparison.Ordinal);if(colon>=0){x.text=line.Substring(colon+2);line=line.Substring(0,colon);}
        var parts=line.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);if(parts.Length>0)x.command=parts[0];if(parts.Length>1)x.target=parts[1];return x;
    }
    static string Nick(string prefix){int i=prefix.IndexOf('!');return (i<0?prefix:prefix.Substring(0,i)).ToLowerInvariant();}
    static bool Valid(string s){return Regex.IsMatch(s??"",@"^[a-z0-9_]{1,25}$",RegexOptions.IgnoreCase);}
    static void Write(Session s,string line){
        lock(s.write){if(s.cancel.IsCancellationRequested)throw new OperationCanceledException();
            byte[] b=Encoding.UTF8.GetBytes(line+"\r\n");s.socket.SendAsync(new ArraySegment<byte>(b),WebSocketMessageType.Text,true,s.cancel.Token).GetAwaiter().GetResult();
        }
    }
    void Append(Message m){messages.Add(m);if(messages.Count>160)messages.RemoveRange(0,messages.Count-160);revision++;}
    void StopLocked(){
        Session old=current;current=null;messages.Clear();revision++;retry=DateTime.MinValue;
        if(old!=null){try{old.cancel.Cancel();old.socket.Abort();}catch{}}
    }
    public void Stop(){lock(gate)StopLocked();}
    public void Shutdown(){leaseTimer.Dispose();Stop();}
    public void StopOwner(string owner){lock(gate){if(current!=null&&current.owner==owner)StopLocked();}}
    void Process(Session s,string line){
        var x=Parse(line);
        if(x.command=="PING"){Write(s,"PONG :"+(x.text!=""?x.text:x.target));return;}
        if(x.command=="RECONNECT")throw new IOException("Reconnect");
        lock(gate){
            if(current!=s)return;
            bool channel=x.target=="#"+s.channel;
            if(x.command=="NOTICE"&&x.target=="*"&&(x.text.IndexOf("authentication",StringComparison.OrdinalIgnoreCase)>=0||x.text.IndexOf("login",StringComparison.OrdinalIgnoreCase)>=0)){
                s.status="Twitch avviste chat-innloggingen. Forny tilgang i Twitch-panelet.";s.ready=false;throw new UnauthorizedAccessException();
            }
            if(channel&&(x.command=="ROOMSTATE"||x.command=="JOIN"&&Nick(x.prefix)==s.login||x.command=="USERSTATE")){s.ready=true;s.status="Chat · "+s.login;}
            if(!channel)return;
            if(x.command=="USERSTATE"){s.badges=x.Tag("badges");s.color=x.Tag("color");s.displayName=x.Tag("display-name");}
            if(x.command=="PRIVMSG"){
                string login=Nick(x.prefix),name=x.Tag("display-name"),color=x.Tag("color");
                if(!Regex.IsMatch(color,@"^#[0-9a-fA-F]{6}$"))color="";
                Append(new Message{id=x.Tag("id"),name=name==""?login:name,login=login,color=color,text=x.text,badges=x.Tag("badges"),emotes=x.Tag("emotes")});
            }else if(x.command=="NOTICE"){Append(new Message{name="Twitch",text=x.text,notice=true});}
            else if(x.command=="CLEARMSG"){string id=x.Tag("target-msg-id");if(id!=""&&messages.RemoveAll(m=>m.id==id)>0)revision++;}
            else if(x.command=="CLEARCHAT"){if(x.text==""){messages.Clear();revision++;}else if(messages.RemoveAll(m=>String.Equals(m.login,x.text,StringComparison.OrdinalIgnoreCase))>0)revision++;}
        }
    }
    void Run(Session s){
        bool denied=false;
        try{
            s.socket.Options.KeepAliveInterval=TimeSpan.FromSeconds(20);
            s.socket.ConnectAsync(new Uri("wss://irc-ws.chat.twitch.tv:443"),s.cancel.Token).GetAwaiter().GetResult();
            Write(s,"CAP REQ :twitch.tv/tags twitch.tv/commands");Write(s,"PASS oauth:"+s.token);Write(s,"NICK "+s.login);Write(s,"JOIN #"+s.channel);
            byte[] chunk=new byte[8192];
            while(!s.cancel.IsCancellationRequested){
                using(var ms=new MemoryStream()){
                    WebSocketReceiveResult r;
                    do{r=s.socket.ReceiveAsync(new ArraySegment<byte>(chunk),s.cancel.Token).GetAwaiter().GetResult();if(r.MessageType==WebSocketMessageType.Close)return;if(ms.Length+r.Count>1024*1024)throw new IOException();ms.Write(chunk,0,r.Count);}while(!r.EndOfMessage);
                    string block=Encoding.UTF8.GetString(ms.ToArray());
                    foreach(string line in block.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries))Process(s,line);
                }
            }
        }catch(UnauthorizedAccessException){denied=true;}
        catch{}
        finally{lock(gate){if(current==s){s.ready=false;s.done=true;retry=DateTime.UtcNow.AddSeconds(denied?60:10);if(!denied)s.status="Chat frakoblet · prøver igjen…";}}
            try{s.socket.Dispose();}catch{}try{s.cancel.Dispose();}catch{}
        }
    }
    void Start(string owner,string channel,string login,string token){
        StopLocked();var s=new Session{owner=owner,channel=channel,login=login,token=token,lease=DateTime.UtcNow.AddSeconds(25)};current=s;
        var t=new Thread(delegate(){Run(s);});t.IsBackground=true;t.Start();
    }
    public object State(string owner,string channel,string login,string token,long since){
        lock(gate){
            if(!Valid(channel)||!Valid(login)||!Regex.IsMatch(owner??"",@"^[a-zA-Z0-9_-]{8,100}$")||!Regex.IsMatch(token??"",@"^[a-zA-Z0-9_-]{10,500}$"))return new {ok=false,result="Chat kan ikke kobles til."};
            channel=channel.ToLowerInvariant();login=login.ToLowerInvariant();
            if(current==null||current.owner!=owner||current.channel!=channel||current.login!=login||current.token!=token||current.done&&DateTime.UtcNow>=retry)Start(owner,channel,login,token);
            var s=current;s.lease=DateTime.UtcNow.AddSeconds(25);
            return new {ok=true,ready=s.ready,result=s.status,channel=s.channel,user=s.login,revision=revision,messages=since==revision?null:messages.ToArray()};
        }
    }
    internal static bool ValidMessage(string text){return !String.IsNullOrWhiteSpace(text)&&!text.StartsWith("/")&&text.IndexOfAny(new[]{'\r','\n','\0'})<0&&Encoding.UTF8.GetByteCount(text)<=450;}
    public object Send(string owner,string channel,string text){
        lock(gate){
            var s=current;if(s==null||s.owner!=owner||s.channel!=channel||!s.ready||s.done)return new {ok=false,result="Chat er ikke tilkoblet."};
            text=(text??"").Trim();if(!ValidMessage(text))return new {ok=false,result="Skriv en vanlig chatmelding (maks 450 UTF-8-byte)."};
            var now=DateTime.UtcNow;while(sends.Count>0&&now-sends.Peek()>TimeSpan.FromSeconds(30))sends.Dequeue();
            if(sends.Count>=18||sends.Count>0&&now-sends.Last()<TimeSpan.FromSeconds(1.1))return new {ok=false,result="Vent litt før du sender neste melding."};
            sends.Enqueue(now);
            ThreadPool.QueueUserWorkItem(delegate(object unused){
                try{Write(s,"PRIVMSG #"+s.channel+" :"+text);lock(gate){if(current==s)Append(new Message{name=s.displayName==""?s.login:s.displayName,login=s.login,text=text,local=true,badges=s.badges,color=s.color});}}
                catch{lock(gate){if(current==s)Append(new Message{name="NEXUS",text="Kunne ikke sende meldingen.",notice=true});}}
            });
            return new {ok=true,result="Meldingen er sendt til chat-broen."};
        }
    }
}
