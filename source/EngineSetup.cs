// One-click installation of the unmodified, pinned upstream Windows x64 engine.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Threading;

internal static class EngineSetup {
    const string Url="https://github.com/streamlink/windows-builds/releases/download/8.6.3-1/streamlink-8.6.3-1-py315-x86_64.zip";
    const string Digest="3b1f1470d4b135080a8107ca2917379ca3ff5acadbcdc215568b79eea1450497";
    static readonly object Gate=new object();
    static readonly string Tools=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"tools");
    static bool busy,closed;static string message="Local engine is optional; install it to use Streamlink.";static int percent;
    static WebClient current;
    static bool Ready(){return File.Exists(Path.Combine(Tools,"streamlink","bin","streamlink.exe"))&&File.Exists(Path.Combine(Tools,"streamlink","ffmpeg","ffmpeg.exe"));}
    public static object Handle(Dictionary<string,object> data){
        lock(Gate){
            object action;data.TryGetValue("action",out action);
            if(Convert.ToString(action)=="install"&&!busy&&!Ready()&&!closed){busy=true;message="Downloading the official Streamlink package...";percent=0;var t=new Thread(Install);t.IsBackground=true;t.Start();}
            if(Convert.ToString(action)!="install"&&Convert.ToString(action)!="state")return new {ok=false,result="Unknown action."};
            return new {ok=true,ready=Ready(),busy=busy,percent=percent,result=Ready()?"Local engine ready.":message};
        }
    }
    static void Install(){
        string work=Path.Combine(Tools,".setup-"+Guid.NewGuid().ToString("N"));string zip=Path.Combine(work,"upstream.zip"),extract=Path.Combine(work,"unpacked");
        try{
            Directory.CreateDirectory(work);ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
            using(var wc=new WebClient()){lock(Gate){if(closed)return;current=wc;}wc.Headers[HttpRequestHeader.UserAgent]="NEXUS-Media-Player";wc.DownloadFile(Url,zip);}
            lock(Gate){current=null;if(closed)return;message="Verifying package...";percent=75;}
            if(new FileInfo(zip).Length>300L*1024*1024)throw new Exception("Package is too large.");
            using(var sha=SHA256.Create())using(var f=File.OpenRead(zip)){if(!String.Equals(BitConverter.ToString(sha.ComputeHash(f)).Replace("-",""),Digest,StringComparison.OrdinalIgnoreCase))throw new Exception("Checksum mismatch; installation stopped.");}
            Directory.CreateDirectory(extract);
            string root=Path.GetFullPath(extract)+Path.DirectorySeparatorChar;long total=0;
            using(var archive=ZipFile.OpenRead(zip)){
                foreach(var e in archive.Entries){string target=Path.GetFullPath(Path.Combine(root,e.FullName.Replace('/',Path.DirectorySeparatorChar)));if(!target.StartsWith(root,StringComparison.OrdinalIgnoreCase))throw new Exception("Invalid archive path.");total+=e.Length;if(total>1000L*1024*1024)throw new Exception("Archive exceeds size limit.");if(e.Name.Length==0){Directory.CreateDirectory(target);continue;}Directory.CreateDirectory(Path.GetDirectoryName(target));using(var input=e.Open())using(var output=File.Create(target))input.CopyTo(output);}
            }
            string path=extract;if(!File.Exists(Path.Combine(path,"bin","streamlink.exe"))){var dirs=Directory.GetDirectories(extract);if(dirs.Length==1)path=dirs[0];}
            if(!File.Exists(Path.Combine(path,"bin","streamlink.exe"))||!File.Exists(Path.Combine(path,"ffmpeg","ffmpeg.exe")))throw new Exception("Engine files missing.");
            lock(Gate){if(closed)return;string dest=Path.Combine(Tools,"streamlink");if(!Directory.Exists(dest))Directory.Move(path,dest);else if(!Ready())throw new Exception("Remove the incomplete tools/streamlink folder and retry.");percent=100;message="Local engine installed.";}
        }catch(Exception e){lock(Gate){message="Installation failed: "+e.Message;}}
        finally{try{Directory.Delete(work,true);}catch{}lock(Gate){current=null;busy=false;}}
    }
    public static void Shutdown(){lock(Gate){closed=true;if(current!=null)try{current.CancelAsync();}catch{}}}
}
