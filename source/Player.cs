using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

internal static class Nexus {
    const int Port=47932;
    const string BaseUrl="http://127.0.0.1:47932";
    static readonly string Root=AppDomain.CurrentDomain.BaseDirectory;
    static readonly string Profile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NEXUS-Media-Player");
    static readonly JavaScriptSerializer Json=new JavaScriptSerializer(){MaxJsonLength=32*1024*1024};
    static readonly StreamingBridge Streaming=new StreamingBridge();
    static readonly TwitchAccount Twitch=new TwitchAccount();
    static TcpListener listener;
    static volatile bool stopping;
    static string token;
    [STAThread] static void Main() {
        try { if(!UpdateSetup.RedirectToLatest()){Run();UpdateSetup.RestartIfRequested();} } catch(Exception e) { MessageBox.Show(e.Message,"NEXUS Media Player",MessageBoxButtons.OK,MessageBoxIcon.Error); }
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr LoadImage(IntPtr instance,string name,uint type,int cx,int cy,uint flags);
    [DllImport("user32.dll",SetLastError=true)]
    static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll",SetLastError=true)]
    static extern IntPtr SendMessageTimeout(IntPtr hwnd,uint msg,IntPtr wParam,IntPtr lParam,uint flags,uint timeout,out IntPtr result);
    static void ApplyWindowIcons(IntPtr hwnd,IntPtr small,IntPtr large){
        IntPtr ignored;
        // Apply only to the owned player window, never to other Chrome windows.
        if(small!=IntPtr.Zero)SendMessageTimeout(hwnd,0x0080,IntPtr.Zero,small,2,250,out ignored);
        if(large!=IntPtr.Zero)SendMessageTimeout(hwnd,0x0080,new IntPtr(1),large,2,250,out ignored);
    }
    static void Run() {
        Directory.CreateDirectory(Profile);
        if(!File.Exists(Path.Combine(Root,"app","index.html")))throw new Exception("Extract the entire ZIP before launching.");
        listener=new TcpListener(IPAddress.Loopback,Port);
        try{listener.Start();}catch(SocketException){throw new Exception("NEXUS Media Player is already running, or port 47932 is occupied. Close the other player first.");}
        OwnedProcessGroup browser=null; Process child=null; Thread server=null; IntPtr smallIcon=IntPtr.Zero,largeIcon=IntPtr.Zero;
        try{
            byte[] data=new byte[32];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(data);token=BitConverter.ToString(data).Replace("-","").ToLowerInvariant();
            server=new Thread(Serve);server.IsBackground=true;server.Start();
            browser=OpenOwnedApp(BaseUrl+"/#"+token,out child);
            string iconFile=Path.Combine(Root,"source","nexus.ico");
            smallIcon=LoadImage(IntPtr.Zero,iconFile,1,16,16,0x10);
            largeIcon=LoadImage(IntPtr.Zero,iconFile,1,48,48,0x10);
            long nextIconAt=0;int iconAttempts=0;
            var startup=Stopwatch.StartNew();Stopwatch missing=null;IntPtr window=IntPtr.Zero;
            while(!stopping){
                if(window!=IntPtr.Zero&&browser.HasWindow(window)){
                    missing=null;
                    if(iconAttempts<3&&startup.ElapsedMilliseconds>=nextIconAt){
                        ApplyWindowIcons(window,smallIcon,largeIcon);iconAttempts++;nextIconAt=startup.ElapsedMilliseconds+900;
                    }
                }
                else {IntPtr found=browser.FindAppWindow();if(found!=IntPtr.Zero){window=found;missing=null;iconAttempts=0;nextIconAt=0;}
                else if(window==IntPtr.Zero){if(startup.ElapsedMilliseconds>45000||(child.HasExited&&startup.ElapsedMilliseconds>5000))throw new Exception("Could not open the player window.");}
                else{if(missing==null)missing=Stopwatch.StartNew();if(missing.ElapsedMilliseconds>1600)break;}}
                Thread.Sleep(200);
            }
        }finally{
            stopping=true;try{listener.Stop();}catch{}Streaming.Shutdown();Twitch.Shutdown();EngineSetup.Shutdown();UpdateSetup.Shutdown();
            if(browser!=null)browser.Dispose();if(child!=null)child.Dispose();if(server!=null)server.Join(750);if(smallIcon!=IntPtr.Zero)DestroyIcon(smallIcon);if(largeIcon!=IntPtr.Zero)DestroyIcon(largeIcon);
        }
    }
    static void Serve(){
        try{while(!stopping){using(TcpClient c=listener.AcceptTcpClient()){try{Handle(c);}catch{}}}}
        catch(SocketException){}catch(ObjectDisposedException){}
    }
    static void Handle(TcpClient client) {
        client.ReceiveTimeout=3000;client.SendTimeout=10000;
        using(NetworkStream stream=client.GetStream()) {
            // Cap total header bytes and do not parse any request body.
            var bytes=new List<byte>();
            while(bytes.Count<16384) {
                int b=stream.ReadByte();if(b<0)return;bytes.Add((byte)b);
                int n=bytes.Count;
                if(n>=4&&bytes[n-4]==13&&bytes[n-3]==10&&bytes[n-2]==13&&bytes[n-1]==10)break;
            }
            if(bytes.Count>=16384){Respond(stream,400,"text/plain","Bad request");return;}
            string[] lines=Encoding.ASCII.GetString(bytes.ToArray()).Split(new[]{"\r\n"},StringSplitOptions.None);
            string[] request=lines[0].Split(' ');
            if(request.Length!=3||(request[0]!="GET"&&request[0]!="POST")||!request[2].StartsWith("HTTP/1.")){Respond(stream,403,"text/plain","Forbidden");return;}
            var headers=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            for(int i=1;i<lines.Length;i++){int colon=lines[i].IndexOf(':');if(colon>0)headers[lines[i].Substring(0,colon).Trim()]=lines[i].Substring(colon+1).Trim();}
            string host,provided,fetch;
            if(!headers.TryGetValue("Host",out host)||host!="127.0.0.1:47932"){Respond(stream,403,"text/plain","Forbidden host");return;}
            string path=request[1];
            if(request[0]=="POST") {
                string origin,ct,cl,encoding;int length;
                if((path!="/api/streaming"&&path!="/api/twitch"&&path!="/api/engine"&&path!="/api/update")||!headers.TryGetValue("X-Nexus-Token",out provided)||provided!=token||
                   (headers.TryGetValue("Sec-Fetch-Site",out fetch)&&fetch!="same-origin")||
                   !headers.TryGetValue("Origin",out origin)||origin!=BaseUrl||
                   !headers.TryGetValue("Content-Type",out ct)||!ct.StartsWith("application/json",StringComparison.OrdinalIgnoreCase)||
                   headers.TryGetValue("Transfer-Encoding",out encoding)||
                   !headers.TryGetValue("Content-Length",out cl)||!Int32.TryParse(cl,out length)||length<2||length>16000) {
                    Respond(stream,403,"application/json; charset=utf-8",Json.Serialize(Result(false,"Ugyldig lokal integrasjonsforespørsel.")));return;
                }
                byte[] body=new byte[length];int read=0;
                while(read<length){int n=stream.Read(body,read,length-read);if(n<=0)return;read+=n;}
                object result;
                try{Dictionary<string,object> parsed;try{parsed=Json.DeserializeObject(Encoding.UTF8.GetString(body)) as Dictionary<string,object>;}catch{parsed=null;}if(parsed==null)throw new Exception("Ugyldig forespørsel.");result=path=="/api/streaming"?Streaming.Handle(parsed):path=="/api/twitch"?Twitch.Handle(parsed):path=="/api/update"?UpdateSetup.Handle(parsed):EngineSetup.Handle(parsed);}
                catch(Exception e){result=Result(false,e.Message);}
                finally{Array.Clear(body,0,body.Length);}
                Respond(stream,200,"application/json; charset=utf-8",Json.Serialize(result));if(path=="/api/update"&&UpdateSetup.RestartRequested)stopping=true;return;
            }
            if(path.StartsWith("/stream-media?")) {
                if(!headers.TryGetValue("X-Nexus-Token",out provided)||provided!=token||(headers.TryGetValue("Sec-Fetch-Site",out fetch)&&fetch!="same-origin")){Respond(stream,403,"text/plain","Forbidden");return;}
                var match=Regex.Match(path,@"^/stream-media\?session=([a-f0-9]{32})&file=(init\.mp4|seg[0-9]{8}\.m4s)$");
                byte[] media=match.Success?Streaming.ReadMedia(match.Groups[1].Value,match.Groups[2].Value):null;
                if(media==null)Respond(stream,404,"text/plain","Not found");else RespondBytes(stream,200,"video/mp4",media);return;
            }
            if(path.StartsWith("/api?")) {
                if(!headers.TryGetValue("X-Nexus-Token",out provided)||provided!=token||(headers.TryGetValue("Sec-Fetch-Site",out fetch)&&fetch!="same-origin")) {
                    Respond(stream,403,"application/json; charset=utf-8",Json.Serialize(Result(false,"Ugyldig lokal sesjon. Start NEXUS på nytt.")));return;
                }
                var q=new Dictionary<string,string>(StringComparer.Ordinal);
                foreach(string pair in path.Substring(5).Split('&')) {
                    int p=pair.IndexOf('=');if(p<0)continue;
                    q[Uri.UnescapeDataString(pair.Substring(0,p))]=Uri.UnescapeDataString(pair.Substring(p+1).Replace("+"," "));
                }
                object result;try{result=Api(q);}catch(Exception e){result=Result(false,e.Message);}
                Respond(stream,200,"application/json; charset=utf-8",Json.Serialize(result));return;
            }
            if(path=="/favicon.ico"||path=="/favicon.ico?v=1.2.2"){
                RespondBytes(stream,200,"image/x-icon",File.ReadAllBytes(Path.Combine(Root,"source","nexus.ico")));return;
            }
            string name,content;
            switch(path) {
                case "/":case "/index.html":name="index.html";content="text/html";break;
                case "/style.css":name="style.css";content="text/css";break;
                case "/player.js":name="player.js";content="application/javascript";break;
                case "/config.js":name="config.js";content="application/javascript";break;
                default:Respond(stream,404,"text/plain","Not found");return;
            }
            Respond(stream,200,content+"; charset=utf-8",File.ReadAllText(Path.Combine(Root,"app",name),Encoding.UTF8));
        }
    }
    static void Respond(NetworkStream stream,int code,string type,string body) {
        RespondBytes(stream,code,type,Encoding.UTF8.GetBytes(body));
    }
    static void RespondBytes(NetworkStream stream,int code,string type,byte[] b) {
        string reason=code==200?"OK":code==400?"Bad Request":code==403?"Forbidden":"Not Found";
        string head="HTTP/1.1 "+code+" "+reason+"\r\nContent-Type: "+type+"\r\nContent-Length: "+b.Length+"\r\nConnection: close\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\nContent-Security-Policy: default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: https://static-cdn.jtvnw.net https://cdn.7tv.app; connect-src 'self'; media-src 'self' blob:; frame-src https://player.twitch.tv https://www.twitch.tv; frame-ancestors 'none'; base-uri 'none'; form-action 'self'\r\n\r\n";
        byte[] h=Encoding.ASCII.GetBytes(head);stream.Write(h,0,h.Length);stream.Write(b,0,b.Length);stream.Flush();
    }
    static string Get(Dictionary<string,string> q,string key){string v;return q.TryGetValue(key,out v)?v:"";}
    static object Result(bool ok,string msg){return new {ok=ok,result=msg};}
    static object Api(Dictionary<string,string> q) {
        switch(Get(q,"action")){
            case "health":return new {ok=true,result="NEXUS Media Player",version=UpdateSetup.CurrentVersion};
            case "shutdown":stopping=true;return Result(true,"Closing player.");
            case "twitch-activate":
                string code=Get(q,"code");
                if(!Regex.IsMatch(code,@"^[A-Za-z0-9-]{4,30}$"))return Result(false,"Invalid device code.");
                Process.Start(new ProcessStartInfo("https://www.twitch.tv/activate?public=true&device-code="+Uri.EscapeDataString(code)){UseShellExecute=true});
                return Result(true,"Twitch opened in your normal browser.");
            default:return Result(false,"Unknown action.");
        }
    }
    static OwnedProcessGroup OpenOwnedApp(string url,out Process process) {
        process=null;
        var roots=new[]{Environment.GetEnvironmentVariable("ProgramFiles"),Environment.GetEnvironmentVariable("ProgramFiles(x86)"),Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)};
        var paths=new List<string>();
        foreach(string r in roots)if(!String.IsNullOrEmpty(r))paths.Add(Path.Combine(r,"Google","Chrome","Application","chrome.exe"));
        foreach(string r in roots)if(!String.IsNullOrEmpty(r))paths.Add(Path.Combine(r,"Microsoft","Edge","Application","msedge.exe"));
        foreach(string p in paths)if(File.Exists(p)){
            OwnedProcessGroup group=null;
            try{
                group=new OwnedProcessGroup();
                string args="--app="+url+" --user-data-dir=\""+Path.Combine(Profile,"Browser")+"\" --no-first-run --disable-background-mode --disable-background-timer-throttling --window-size=1480,950";
                process=group.Start(p,args,Root);return group;
            }catch{if(group!=null)group.Dispose();}
        }
        // A normal browser fallback could share unrelated tabs: do not launch it.
        throw new Exception("Kunne ikke starte et eget Chrome- eller Edge-appvindu. Kontroller nettleserinstallasjonen og Windows-policy.");
    }
}
