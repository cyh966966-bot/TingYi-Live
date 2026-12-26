using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Hibiki {
    // Windows shared-mode render loopback. No microphone endpoint is opened.
    public sealed class AudioSource {
        public readonly int Id;
        public readonly string Name;
        public readonly bool Youtube;
        public AudioSource(int id, string name, bool youtube=false) {Id=id;Name=name;Youtube=youtube;}
        public override string ToString(){return Name;}
        public static List<AudioSource> List(){
            var result=new List<AudioSource>();
            var names=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){
                {"chrome","Chrome"},{"msedge","Edge"},{"firefox","Firefox"},{"brave","Brave"},
                {"vivaldi","Vivaldi"},{"opera","Opera"},{"arc","Arc"},{"zen","Zen"},
                {"browser","浏览器"},{"360chrome","360 浏览器"},{"qqbrowser","QQ 浏览器"},
                {"floorp","Floorp"},{"waterfox","Waterfox"},{"thorium","Thorium"}
            };
            foreach(var p in Process.GetProcesses()) {
                using(p) try {
                    string name;
                    if(!names.TryGetValue(p.ProcessName,out name) || p.MainWindowHandle==IntPtr.Zero) continue;
                    bool yt=p.MainWindowTitle.IndexOf("youtube",StringComparison.OrdinalIgnoreCase)>=0;
                    result.Add(new AudioSource(p.Id,name+(yt?"  ·  YouTube":"")+"    #"+p.Id,yt));
                } catch {}
            }
            result.Sort((a,b)=>a.Youtube==b.Youtube ? a.Name.CompareTo(b.Name) : (a.Youtube?-1:1));
            result.Add(new AudioSource(0,"系统声音（所有应用）"));
            return result;
        }
    }
    [StructLayout(LayoutKind.Sequential,Pack=2)]
    struct WaveFormat {
        public ushort format,channels;
        public uint rate,bytesPerSec;
        public ushort blockAlign,bits,extra;
    }
    [StructLayout(LayoutKind.Explicit,Size=24)]
    struct PropVariant {
        [FieldOffset(0)] public ushort type;
        [FieldOffset(8)] public uint size;
        [FieldOffset(16)] public IntPtr data;
    }
    [ComImport,Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class DeviceEnumerator {}
    [ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevices {
        void Enum(int flow,int state,out IntPtr devices);
        void Default(int flow,int role,out IDevice device);
    }
    [ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevice {
        void Activate(ref Guid iid,int ctx,IntPtr parameters,[MarshalAs(UnmanagedType.IUnknown)] out object client);
    }
    [ComImport,Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IClient {
        void Initialize(int share,uint flags,long duration,long period,ref WaveFormat fmt,IntPtr session);
        void BufferSize(out uint frames);
        void Latency(out long delay);
        void Padding(out uint frames);
        void CheckFormat(int mode,IntPtr format,out IntPtr nearest);
        void MixFormat(out IntPtr format);
        void Period(out long normal,out long minimum);
        void Start();
        void Stop();
        void Reset();
        void Event(IntPtr handle);
        void Service(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }
    [ComImport,Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICapture {
        void Buffer(out IntPtr data,out uint frames,out uint flags,IntPtr position,IntPtr timestamp);
        void Release(uint frames);
        void Next(out uint frames);
    }
    [ComImport,Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IOperation {
        [PreserveSig] int GetActivateResult(out int status,[MarshalAs(UnmanagedType.IUnknown)] out object result);
    }
    [ComVisible(true),Guid("41D949AB-9862-444A-80F6-C261334DA5EB"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IComplete {
        [PreserveSig] int ActivateCompleted([MarshalAs(UnmanagedType.Interface)] IOperation op);
    }
    [ComVisible(true),Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] public interface IAgile {}
    [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
    public sealed class Completion : IComplete,IAgile {
        public readonly ManualResetEvent Ready=new ManualResetEvent(false);
        public object Result; public int Status;
        public int ActivateCompleted(IOperation op) {
            try {int h=op.GetActivateResult(out Status,out Result);if(h<0)Status=h;}
            catch(Exception ex){Status=ex.HResult;}
            finally { Ready.Set(); }
            return 0;
        }
    }
    public static class Capture {
        [DllImport("Mmdevapi.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int ActivateAudioInterfaceAsync(string path,ref Guid iid,ref PropVariant args,
            [MarshalAs(UnmanagedType.Interface)] IComplete handler, out IOperation op);
        static void Free(object value){ if(value!=null && Marshal.IsComObject(value))Marshal.ReleaseComObject(value); }
        static IClient Open(int pid) {
            Guid iid=typeof(IClient).GUID;
            if(pid==0) {
                IDevices devices=(IDevices)new DeviceEnumerator();
                IDevice device=null;
                try {
                    devices.Default(0,1,out device);
                    object result;device.Activate(ref iid,23,IntPtr.Zero,out result);
                    return (IClient)result;
                } finally {Free(device);Free(devices);}
            }
            var args=new PropVariant{type=65,size=12,data=Marshal.AllocCoTaskMem(12)};
            IOperation op=null;
            var handler=new Completion();
            try {
                // AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK, include target and descendants
                Marshal.Copy(new int[]{1,pid,0},0,args.data,3);
                Marshal.ThrowExceptionForHR(ActivateAudioInterfaceAsync(@"VAD\Process_Loopback",ref iid,ref args,handler,out op));
                if(!handler.Ready.WaitOne(4500))throw new TimeoutException("浏览器音频连接超时，请改选系统声音。");
                handler.Ready.Dispose();
                Marshal.ThrowExceptionForHR(handler.Status);
                if(handler.Result==null) throw new Exception("无法连接浏览器，请重新选择声音来源。");
                return (IClient)handler.Result;
            } finally {Free(op);Marshal.FreeCoTaskMem(args.data);}
        }
        public static void Read(int pid, CancellationToken token, Action started, Action<float[]> deliver) {
            IClient client=null;
            ICapture capture=null;
            bool running=false;
            Process browser=pid>0 ? Process.GetProcessById(pid):null;
            using(var signal=new AutoResetEvent(false))
            try {
                client=Open(pid);
                // The Windows audio engine supplies mono PCM at the model's native rate.
                var format=new WaveFormat{format=1,channels=1,rate=16000,bytesPerSec=32000,blockAlign=2,bits=16};
                client.Initialize(0,0x80060000,0,0,ref format,IntPtr.Zero);
                object service;Guid iid=typeof(ICapture).GUID;
                client.Service(ref iid,out service);capture=(ICapture)service;
                client.Event(signal.SafeWaitHandle.DangerousGetHandle());
                short[] pcm=new short[4096];float[] frame=new float[512];int pos=0;
                var timer=Stopwatch.StartNew();long last=0,check=0;
                var handles=new WaitHandle[]{token.WaitHandle,signal};
                token.ThrowIfCancellationRequested();
                client.Start();running=true;started();
                while(!token.IsCancellationRequested){
                    int cause=WaitHandle.WaitAny(handles,40);
                    if(cause==0)break;
                    uint count;capture.Next(out count);
                    if(count==0 && timer.ElapsedMilliseconds-last>=45) {
                        // Some endpoints stop delivering callbacks while the player is paused.
                        deliver(new float[512]);last+=32;
                    }
                    while(count!=0 && !token.IsCancellationRequested){
                        IntPtr data;uint flags,n;
                        capture.Buffer(out data,out n,out flags,IntPtr.Zero,IntPtr.Zero);
                        try{
                            if(n==0)break;
                            if(n>pcm.Length)pcm=new short[n];
                            if((flags&2)!=0 || data==IntPtr.Zero)Array.Clear(pcm,0,(int)n);
                            else Marshal.Copy(data,pcm,0,(int)n);
                            for(int i=0;i<n;++i){
                                frame[pos++]=pcm[i]*(1f/32768);
                                if(pos==512){deliver(frame);frame=new float[512];pos=0;}
                            }
                        } finally {capture.Release(n);}
                        last=timer.ElapsedMilliseconds;
                        capture.Next(out count);
                    }
                    if(browser!=null && timer.ElapsedMilliseconds-check>1500) {
                        check=timer.ElapsedMilliseconds;
                        if(browser.HasExited)throw new Exception("浏览器已关闭，请重新选择声音来源。");
                    }
                }
            } finally {
                if(running)try{client.Stop();}catch{}
                Free(capture);Free(client);if(browser!=null)browser.Dispose();
            }
        }
    }
}

