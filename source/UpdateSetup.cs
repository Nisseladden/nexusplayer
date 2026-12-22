// Portable, explicitly requested updates from the official NEXUS release feed.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

internal static class UpdateSetup {
    public const string CurrentVersion="1.2.2";
    const string Site="https://nexus-media-player.arbeidsomr-d-2296.chatgpt.site";
    const int MaxArchive=32*1024*1024, MaxExtracted=64*1024*1024;
    static readonly object Gate=new object();
    static readonly string Here=Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
    public static readonly string InstallRoot=FindInstallRoot();
    static readonly string Releases=Path.Combine(InstallRoot,".nexus-releases"), Pointer=Path.Combine(Releases,"latest.txt");
    static readonly Regex VersionPattern=new Regex(@"^[0-9]{1,4}\.[0-9]{1,4}(\.[0-9]{1,4})?$");
    static string status="idle",message="Check for a newer version.",latest="",digest="",downloadPath="",readyExe="";
    static bool busy,closed,restart;
    static string FindInstallRoot(){
        var p=Directory.GetParent(Here);
        return p!=null&&String.Equals(p.Name,".nexus-releases",StringComparison.OrdinalIgnoreCase)&&p.Parent!=null?p.Parent.FullName:Here;
    }
    static bool Newer(string v){Version a,b;return VersionPattern.IsMatch(v??"")&&Version.TryParse(v,out a)&&Version.TryParse(CurrentVersion,out b)&&a.CompareTo(b)>0;}
    static string ExeName(string version){return "NEXUS-Media-Player-"+version+".exe";}
    static string ReadLatest(){
        if(!File.Exists(Pointer))return "";
        string val=File.ReadAllText(Pointer).Trim();
        var m=Regex.Match(val,@"^([0-9]{1,4}\.[0-9]{1,4}(?:\.[0-9]{1,4})?)-[0-9a-f]{32}$");
        if(!m.Success||!Newer(m.Groups[1].Value))return "";
        string exe=Path.Combine(Releases,val,ExeName(m.Groups[1].Value));
        return File.Exists(exe)?exe:"";
    }
    static void Launch(string exe){
        using(var p=Process.Start(new ProcessStartInfo(exe){WorkingDirectory=Path.GetDirectoryName(exe),UseShellExecute=false})){
            if(p==null)throw new Exception("Could not launch the updated player.");
        }
    }
    public static bool RedirectToLatest(){
        try{string exe=ReadLatest();if(exe=="")return false;Launch(exe);return true;}catch{return false;}
    }
    public static object Handle(Dictionary<string,object> data){
        lock(Gate){
            object a;data.TryGetValue("action",out a);string action=Convert.ToString(a);
            if(action=="check"&&!busy&&!closed&&status!="ready"){busy=true;status="checking";message="Checking release feed…";Start(Check);}
            else if(action=="install"&&!busy&&!closed&&status=="available"){busy=true;status="installing";message="Downloading and verifying update…";Start(Install);}
            else if(action=="restart"&&!busy&&!closed&&status=="ready"){restart=true;message="Restarting the player…";status="restarting";}
            else if(action!="state"&&action!="check"&&action!="install"&&action!="restart")return new {ok=false,result="Unknown update action."};
            return new {ok=true,status=status,current=CurrentVersion,latest=latest,busy=busy,result=message};
        }
    }
    static void Start(ThreadStart action){var t=new Thread(action);t.IsBackground=true;t.Start();}
    static byte[] Fetch(string path,int max){
        ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
        var req=(HttpWebRequest)WebRequest.Create(Site+path);
        req.AllowAutoRedirect=false;req.Timeout=15000;req.ReadWriteTimeout=15000;req.UserAgent="NEXUS-Media-Player/"+CurrentVersion;req.CachePolicy=new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
        using(var resp=(HttpWebResponse)req.GetResponse()){
            if(resp.StatusCode!=HttpStatusCode.OK||resp.ContentLength>max)throw new Exception("Invalid release response.");
            using(var input=resp.GetResponseStream())using(var output=new MemoryStream()){
                byte[] buf=new byte[8192];int n;
                while((n=input.Read(buf,0,buf.Length))>0){if(output.Length+n>max)throw new Exception("Release exceeds size limit.");output.Write(buf,0,n);}
                return output.ToArray();
            }
        }
    }
    static void Check(){
        try{
            var manifest=new JavaScriptSerializer().Deserialize<Dictionary<string,string>>(Encoding.UTF8.GetString(Fetch("/release.json",8192)));
            string v=manifest["version"], hash=manifest["sha256"], path=manifest["path"];
            Version parsed;if(!VersionPattern.IsMatch(v??"")||!Version.TryParse(v,out parsed)||!Regex.IsMatch(hash??"",@"^[A-Fa-f0-9]{64}$")||path!="/NEXUS_Media_Player_"+v+"_Windows.zip")throw new Exception("Invalid release manifest.");
            lock(Gate){if(closed)return;latest=v;digest=hash;downloadPath=path;status=Newer(v)?"available":"current";message=Newer(v)?"Version "+v+" is available.":"You are up to date (v"+CurrentVersion+").";}
        }catch(Exception e){lock(Gate){status="error";message="Update check failed: "+e.Message;}}
        finally{lock(Gate){busy=false;}}
    }
    static void Extract(byte[] bytes,string target){
        var allowed=new Regex(@"^(?:app/[A-Za-z0-9_.-]+\.(?:js|css|html)|source/[A-Za-z0-9_.-]+\.(?:cs|ico)|tests/[A-Za-z0-9_.-]+\.js|START-NEXUS-MEDIA-PLAYER\.cmd|README\.(?:md|txt)|THIRD_PARTY\.md|LICENSE|\.gitignore)$",RegexOptions.IgnoreCase);
        long total=0;int count=0;
        using(var stream=new MemoryStream(bytes))using(var z=new ZipArchive(stream,ZipArchiveMode.Read)){
            foreach(var e in z.Entries){
                string name=e.FullName.Replace('\\','/');
                if(e.Name.Length==0){if(name!="app/"&&name!="source/"&&name!="tests/")throw new Exception("Unexpected directory in update.");continue;}
                if(!allowed.IsMatch(name)||++count>200)throw new Exception("Unexpected file in update.");
                total+=e.Length;if(total>MaxExtracted)throw new Exception("Update exceeds extracted size limit.");
                string destination=Path.Combine(target,name.Replace('/',Path.DirectorySeparatorChar));Directory.CreateDirectory(Path.GetDirectoryName(destination));
                using(var input=e.Open())using(var output=new FileStream(destination,FileMode.CreateNew,FileAccess.Write)){byte[] b=new byte[8192];int n;long written=0;while((n=input.Read(b,0,b.Length))>0){written+=n;if(written>e.Length)throw new Exception("Invalid ZIP entry.");output.Write(b,0,n);}}
            }
        }
        foreach(string name in new[]{"app/index.html","app/player.js","app/style.css","app/config.js","source/Player.cs","source/UpdateSetup.cs","source/nexus.ico","START-NEXUS-MEDIA-PLAYER.cmd"})
            if(!File.Exists(Path.Combine(target,name.Replace('/',Path.DirectorySeparatorChar))))throw new Exception("Incomplete release: "+name);
    }
    static void Compile(string folder,string version){
        string windows=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string csc=Path.Combine(windows,@"Microsoft.NET\Framework64\v4.0.30319\csc.exe");
        if(!File.Exists(csc))csc=Path.Combine(windows,@"Microsoft.NET\Framework\v4.0.30319\csc.exe");
        if(!File.Exists(csc))throw new Exception(".NET Framework compiler is missing.");
        string output=Path.Combine(folder,ExeName(version));
        string args="/nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 /reference:System.Web.Extensions.dll /reference:System.Core.dll /reference:System.Security.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll /win32icon:\""+Path.Combine(folder,"source","nexus.ico")+"\" /out:\""+output+"\"";
        foreach(string file in Directory.GetFiles(Path.Combine(folder,"source"),"*.cs"))args+=" \""+file+"\"";
        using(var p=Process.Start(new ProcessStartInfo(csc,args){WorkingDirectory=folder,UseShellExecute=false,CreateNoWindow=true})){
            if(p==null)throw new Exception("Could not start compiler.");
            if(!p.WaitForExit(60000)){try{p.Kill();}catch{}throw new Exception("Update compilation timed out.");}
            if(p.ExitCode!=0||!File.Exists(output))throw new Exception("Update could not compile. Current version was not replaced.");
        }
    }
    static void Install(){
        string stage="",pointerTemp="";
        try{
            string v,hash,path;lock(Gate){v=latest;hash=digest;path=downloadPath;}
            if(!Newer(v))throw new Exception("No newer release available.");
            byte[] bytes=Fetch(path,MaxArchive);
            using(var sha=SHA256.Create()){string actual=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");if(!String.Equals(actual,hash,StringComparison.OrdinalIgnoreCase))throw new Exception("Release checksum mismatch.");}
            Directory.CreateDirectory(Releases);
            string id=v+"-"+Guid.NewGuid().ToString("N");
            stage=Path.Combine(Releases,".stage-"+id);Directory.CreateDirectory(stage);
            Extract(bytes,stage);
            lock(Gate){if(closed)return;message="Building the verified update…";}
            Compile(stage,v);
            lock(Gate){
                if(closed)return;
                string dest=Path.Combine(Releases,id);Directory.Move(stage,dest);stage="";
                pointerTemp=Path.Combine(Releases,".latest-"+Guid.NewGuid().ToString("N")+".tmp");
                File.WriteAllText(pointerTemp,id,Encoding.ASCII);
                if(File.Exists(Pointer))File.Replace(pointerTemp,Pointer,null);else File.Move(pointerTemp,Pointer);
                pointerTemp="";readyExe=Path.Combine(dest,ExeName(v));status="ready";message="Version "+v+" is ready. Restart to switch to it.";
            }
        }catch(Exception e){lock(Gate){status="error";message="Update failed: "+e.Message;}}
        finally{if(stage!="")try{Directory.Delete(stage,true);}catch{}if(pointerTemp!="")try{File.Delete(pointerTemp);}catch{}lock(Gate){busy=false;}}
    }
    public static bool RestartRequested{get{lock(Gate){return restart;}}}
    public static void Shutdown(){lock(Gate){closed=true;}}
    public static void RestartIfRequested(){
        string exe;lock(Gate){if(!restart)return;exe=readyExe;}
        if(exe!="")Launch(exe);
    }
}
