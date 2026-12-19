using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

internal sealed class StreamingBridge {
    readonly object gate=new object();
    OwnedProcessGroup group;
    Process source, mux;
    readonly List<AnonymousPipeServerStream> pipes=new List<AnonymousPipeServerStream>();
    string session="",directory="",channel="",quality="",message="";
    volatile bool closed;
    static string Find(string exe){
        var roots=new List<string>();
        string bundle=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"tools","streamlink");
        roots.Add(Path.Combine(bundle,exe=="ffmpeg.exe"?"ffmpeg":"bin"));
        roots.AddRange((Environment.GetEnvironmentVariable("PATH")??"").Split(';'));
        roots.Add(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"tools"));
        roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Programs\Streamlink\bin"));
        roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Microsoft\WinGet\Links"));
        roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"Streamlink\bin"));
        roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),@"Streamlink\bin"));
        roots.Add(@"C:\ffmpeg\bin");
        foreach(string root in roots)try{if(String.IsNullOrWhiteSpace(root))continue;string p=Path.Combine(root.Trim().Trim('"'),exe);if(Path.IsPathRooted(p)&&File.Exists(p))return p;}catch{}
        return null;
    }
    static string Get(Dictionary<string,object> data,string key){object v;return data.TryGetValue(key,out v)?Convert.ToString(v):"";}
    static bool Alive(Process p){try{return p!=null&&!p.HasExited;}catch{return false;}}
    AnonymousPipeServerStream Pipe(PipeDirection direction){var p=new AnonymousPipeServerStream(direction,HandleInheritability.Inheritable);pipes.Add(p);return p;}
    static void Background(Action action){var t=new Thread(delegate(){try{action();}catch{}});t.IsBackground=true;t.Start();}
    void Stop(){
        if(group!=null){group.Dispose();group=null;}
        foreach(var p in pipes)try{p.Dispose();}catch{}pipes.Clear();
        if(source!=null){source.Dispose();source=null;}if(mux!=null){mux.Dispose();mux=null;}
        if(directory!="")try{Directory.Delete(directory,true);}catch{}
        session="";directory="";channel="";quality="";message="";
    }
    void Start(string name,string level,string sl,string ff){
        Stop();
        session=Guid.NewGuid().ToString("N");channel=name;quality=level;message="Kobler til strømmen…";
        directory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NEXUS-Media-Player","Streaming",session);
        Directory.CreateDirectory(directory);
        group=new OwnedProcessGroup();
        var fi=Pipe(PipeDirection.Out);var fo=Pipe(PipeDirection.In);var fe=Pipe(PipeDirection.In);
        mux=group.Start(ff,"-hide_banner -loglevel warning -nostdin -fflags +genpts+discardcorrupt -i pipe:0 -map 0:v:0 -map 0:a:0? -c copy -bsf:a aac_adtstoasc -f hls -hls_time 2 -hls_list_size 8 -hls_delete_threshold 4 -hls_segment_type fmp4 -hls_fmp4_init_filename init.mp4 -hls_segment_filename \""+Path.Combine(directory,"seg%08d.m4s")+"\" -hls_flags delete_segments+independent_segments+temp_file \""+Path.Combine(directory,"index.m3u8")+"\"",directory,fi,fo,fe);
        var si=Pipe(PipeDirection.Out);var so=Pipe(PipeDirection.In);var se=Pipe(PipeDirection.In);
        source=group.Start(sl,"--stdout --loglevel info --ffmpeg-ffmpeg \""+ff+"\" --twitch-supported-codecs h264 https://www.twitch.tv/"+name+" "+level,directory,si,so,se);
        si.Dispose();
        string id=session;
        Background(delegate(){try{so.CopyTo(fi);}finally{fi.Dispose();}});
        Background(delegate(){fo.CopyTo(Stream.Null);});
        Background(delegate(){fe.CopyTo(Stream.Null);});
        Background(delegate(){using(var r=new StreamReader(se)){string line;while((line=r.ReadLine())!=null){
            string next=null;if(Regex.IsMatch(line,@"advertisement|ad break|ad segment",RegexOptions.IgnoreCase))next="Waiting for stream content.";
            else if(Regex.IsMatch(line,@"resuming|opening stream",RegexOptions.IgnoreCase))next="Venter på videosegmenter…";
            if(next!=null)lock(gate){if(session==id)message=next;}
        }}});
    }
    public object Handle(Dictionary<string,object> data){
        lock(gate){
            if(closed)return new {ok=false,result="NEXUS avsluttes."};
            string action=Get(data,"action");
            if(action=="stop"){Stop();return new {ok=true,result="Stoppet."};}
            if(action!="start"&&action!="state")return new {ok=false,result="Ukjent streaminghandling."};
            string sl=Find("streamlink.exe"),ff=Find("ffmpeg.exe");
            if(action=="start"){
                string name=Get(data,"channel").ToLowerInvariant(),level=Get(data,"quality");
                if(!Regex.IsMatch(name,@"^[a-z0-9_]{1,25}$")||!new[]{"best","720p60,720p,best","480p,best","360p,best"}.Contains(level))return new {ok=false,result="Ugyldig kanal eller kvalitet."};
                if(sl==null||ff==null)return new {ok=false,result="Local playback engine is missing. Install it under Playback engine setup, or use the official Twitch player."};
                if(channel!=name||quality!=level||!Alive(source)||!Alive(mux))try{Start(name,level,sl,ff);}catch{Stop();return new {ok=false,result="Kunne ikke starte Streamlink eller FFmpeg. Kontroller at hele ZIP-filen er pakket ut og at Windows tillater oppstart av verktøyene."};}
            }
            var segments=new List<string>();bool recent=false;
            if(directory!="")try{
                string list=Path.Combine(directory,"index.m3u8");
                if(File.Exists(list)){foreach(string line in File.ReadAllLines(list)){string value=line.Trim();if(Regex.IsMatch(value,@"^seg[0-9]{8}\.m4s$"))segments.Add(value);}
                    recent=(DateTime.UtcNow-File.GetLastWriteTimeUtc(list)).TotalSeconds<14;}
            }catch{}
            bool running=Alive(source)&&Alive(mux);
            string status=session==""?"idle":!running?"ended":recent&&segments.Count>0?"live":"waiting";
            string detail=status=="live"?"Live · lokal avspilling":status=="ended"?"Strømmen avsluttet. Kanalen kan være offline.":status=="waiting"?message:"Velg en kanal.";
            return new {ok=true,streamlink=sl!=null,ffmpeg=ff!=null,session=session,channel=channel,quality=quality,segments=segments.ToArray(),status=status,result=detail};
        }
    }
    public byte[] ReadMedia(string id,string file){
        lock(gate){
            if(session==""||session!=id||!Regex.IsMatch(file,@"^(init\.mp4|seg[0-9]{8}\.m4s)$"))return null;
            try{using(var f=new FileStream(Path.Combine(directory,file),FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                if(f.Length<=0||f.Length>32*1024*1024)return null;byte[] b=new byte[(int)f.Length];int n=0;while(n<b.Length){int k=f.Read(b,n,b.Length-n);if(k==0)return null;n+=k;}return b;
            }}catch{return null;}
        }
    }
    public void Shutdown(){lock(gate){closed=true;Stop();}}
}
