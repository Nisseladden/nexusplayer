// Windows-owned child process groups. Never kill processes by executable name.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;

internal sealed class OwnedProcessGroup : IDisposable {
    IntPtr job;
    readonly object gate=new object();
    const uint KILL_ON_CLOSE=0x2000, CREATE_SUSPENDED=4, CREATE_NO_WINDOW=0x08000000;
    [StructLayout(LayoutKind.Sequential)] struct BasicLimits {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass, SchedulingClass;
    }
    [StructLayout(LayoutKind.Sequential)] struct IoCounters {
        public ulong ReadOperationCount,WriteOperationCount,OtherOperationCount,ReadTransferCount,WriteTransferCount,OtherTransferCount;
    }
    [StructLayout(LayoutKind.Sequential)] struct ExtendedLimits {
        public BasicLimits BasicLimitInformation;
        public IoCounters IoInfo;
        public UIntPtr ProcessMemoryLimit,JobMemoryLimit,PeakProcessMemoryUsed,PeakJobMemoryUsed;
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct StartupInfo {
        public uint cb;
        public string lpReserved,lpDesktop,lpTitle;
        public uint dwX,dwY,dwXSize,dwYSize,dwXCountChars,dwYCountChars,dwFillAttribute,dwFlags;
        public ushort wShowWindow,cbReserved2;
        public IntPtr lpReserved2,hStdInput,hStdOutput,hStdError;
    }
    [StructLayout(LayoutKind.Sequential)] struct ProcessInfo {
        public IntPtr hProcess,hThread;
        public uint dwProcessId,dwThreadId;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern IntPtr CreateJobObject(IntPtr attributes,string name);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool SetInformationJobObject(IntPtr job,int kind,ref ExtendedLimits info,uint size);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool AssignProcessToJobObject(IntPtr job,IntPtr process);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool IsProcessInJob(IntPtr process,IntPtr job,out bool result);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool CreateProcess(string app,StringBuilder command,IntPtr processAttributes,IntPtr threadAttributes,bool inheritHandles,uint flags,IntPtr environment,string cwd,ref StartupInfo startup,out ProcessInfo info);
    [DllImport("kernel32.dll",SetLastError=true)] static extern uint ResumeThread(IntPtr thread);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool TerminateProcess(IntPtr process,uint code);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr OpenProcess(uint access,bool inherit,uint processId);
    delegate bool EnumWindowsCallback(IntPtr hwnd,IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsCallback callback,IntPtr data);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd,uint msg,IntPtr wParam,IntPtr lParam);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd,StringBuilder name,int capacity);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd,StringBuilder title,int capacity);

    public OwnedProcessGroup(){
        job=CreateJobObject(IntPtr.Zero,null);
        if(job==IntPtr.Zero)throw new Win32Exception(Marshal.GetLastWin32Error());
        var limits=new ExtendedLimits();limits.BasicLimitInformation.LimitFlags=KILL_ON_CLOSE;
        if(!SetInformationJobObject(job,9,ref limits,(uint)Marshal.SizeOf(typeof(ExtendedLimits)))){
            int code=Marshal.GetLastWin32Error();Dispose();throw new Win32Exception(code);
        }
    }
    // Launch suspended so even children spawned immediately are born inside the group.
    public Process Start(string exe,string args,string cwd,AnonymousPipeServerStream stdin=null,AnonymousPipeServerStream stdout=null,AnonymousPipeServerStream stderr=null){
        lock(gate){
            if(job==IntPtr.Zero)throw new ObjectDisposedException("OwnedProcessGroup");
            var si=new StartupInfo();si.cb=(uint)Marshal.SizeOf(typeof(StartupInfo));
            bool redirect=stdin!=null&&stdout!=null&&stderr!=null;
            if(redirect){
                si.dwFlags=0x100;
                si.hStdInput=stdin.ClientSafePipeHandle.DangerousGetHandle();
                si.hStdOutput=stdout.ClientSafePipeHandle.DangerousGetHandle();
                si.hStdError=stderr.ClientSafePipeHandle.DangerousGetHandle();
            }
            ProcessInfo pi;
            if(!CreateProcess(exe,new StringBuilder("\""+exe+"\" "+args),IntPtr.Zero,IntPtr.Zero,redirect,CREATE_SUSPENDED|(redirect?CREATE_NO_WINDOW:0),IntPtr.Zero,cwd,ref si,out pi))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            Process process=null;
            try{
                if(!AssignProcessToJobObject(job,pi.hProcess))throw new Win32Exception(Marshal.GetLastWin32Error());
                process=Process.GetProcessById((int)pi.dwProcessId);
                // Ensure the managed process has opened its handle before a quick CLI exit.
                IntPtr handle=process.Handle;
                if(redirect){stdin.DisposeLocalCopyOfClientHandle();stdout.DisposeLocalCopyOfClientHandle();stderr.DisposeLocalCopyOfClientHandle();}
                if(ResumeThread(pi.hThread)==UInt32.MaxValue)throw new Win32Exception(Marshal.GetLastWin32Error());
                return process;
            }catch{
                TerminateProcess(pi.hProcess,1);if(process!=null)process.Dispose();throw;
            }finally{CloseHandle(pi.hThread);CloseHandle(pi.hProcess);}
        }
    }
    bool OwnsWindow(IntPtr hwnd) {
        if(!IsWindow(hwnd))return false;
        uint pid;GetWindowThreadProcessId(hwnd,out pid);
        if(pid==0)return false;
        IntPtr p=OpenProcess(0x1000,false,pid); // PROCESS_QUERY_LIMITED_INFORMATION
        if(p==IntPtr.Zero)return false;
        try{bool isMember;return job!=IntPtr.Zero&&IsProcessInJob(p,job,out isMember)&&isMember;}
        finally{CloseHandle(p);}
    }
    public bool HasWindow(IntPtr hwnd){lock(gate){return hwnd!=IntPtr.Zero&&OwnsWindow(hwnd);}}
    public IntPtr FindAppWindow(){
        lock(gate){
            if(job==IntPtr.Zero)return IntPtr.Zero;
            IntPtr found=IntPtr.Zero;
            EnumWindows(delegate(IntPtr hwnd,IntPtr data){
                if(!IsWindowVisible(hwnd))return true;
                var cls=new StringBuilder(128);GetClassName(hwnd,cls,cls.Capacity);
                if(!cls.ToString().StartsWith("Chrome_WidgetWin_",StringComparison.Ordinal))return true;
                var title=new StringBuilder(256);GetWindowText(hwnd,title,title.Capacity);
                if(title.ToString().IndexOf("NEXUS",StringComparison.OrdinalIgnoreCase)<0||!OwnsWindow(hwnd))return true;
                found=hwnd;return false;
            },IntPtr.Zero);
            return found;
        }
    }
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hwnd,int command);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    public void HideWindow(IntPtr hwnd){lock(gate){if(OwnsWindow(hwnd))ShowWindowAsync(hwnd,0);}}
    public void RestoreWindow(IntPtr hwnd){lock(gate){if(OwnsWindow(hwnd)){ShowWindowAsync(hwnd,9);SetForegroundWindow(hwnd);}}}
    public void RequestClose(IntPtr hwnd){lock(gate){if(OwnsWindow(hwnd))PostMessage(hwnd,0x0010,IntPtr.Zero,IntPtr.Zero);}}
    public void Dispose(){
        lock(gate){if(job!=IntPtr.Zero){CloseHandle(job);job=IntPtr.Zero;}}
    }
}
