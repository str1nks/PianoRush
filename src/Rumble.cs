using System;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

// All HID output (including opening and recovering a failed handle) stays off
// the input, audio and render threads.
internal sealed partial class Rumble : IDisposable
{
    internal interface Port : IDisposable { bool Send(byte[] packet); }
    sealed class HidPort : Port
    {
        readonly SafeFileHandle handle;
        readonly int openError;
        readonly ManualResetEvent done = new ManualResetEvent(false);
        internal HidPort(string path)
        {
            handle=CreateFile(path,0x40000000,3,IntPtr.Zero,3,0x40000000,IntPtr.Zero);
            openError=Marshal.GetLastWin32Error();
        }
        public unsafe bool Send(byte[] packet)
        {
            if(handle.IsInvalid) { LastError="open "+openError; return false; }
            done.Reset();
            NativeOverlapped op=new NativeOverlapped();
            op.EventHandle=done.SafeWaitHandle.DangerousGetHandle();
            int bytes;
            fixed(byte* ptr=packet)
            {
                if(!WriteFile(handle,ptr,packet.Length,out bytes,&op))
                {
                    int err=Marshal.GetLastWin32Error();
                    if(err!=997) { LastError="write "+err; return false; }
                    if(!done.WaitOne(65))
                    {
                        CancelIoEx(handle,&op);
                        // Keep the buffer pinned until cancellation completes.
                        GetOverlappedResult(handle,&op,out bytes,true);
                        LastError="timeout";
                        return false;
                    }
                }
                bool ok=GetOverlappedResult(handle,&op,out bytes,false);
                LastError=ok?"bytes "+bytes : "result "+Marshal.GetLastWin32Error();
                // Windows Bluetooth HID can report the padded length (547 for a 78-byte report).
                return ok && bytes>=packet.Length;
            }
        }
        public void Dispose() { handle.Dispose(); done.Dispose(); }
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern SafeFileHandle CreateFile(string path,uint access,uint share,IntPtr sec,uint mode,uint attrs,IntPtr template);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern unsafe bool WriteFile(SafeFileHandle h,byte* buf,int length,out int written,NativeOverlapped* op);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern unsafe bool GetOverlappedResult(SafeFileHandle h,NativeOverlapped* op,out int bytes,bool wait);
        [DllImport("kernel32.dll")]
        static extern unsafe bool CancelIoEx(SafeFileHandle h,NativeOverlapped* op);
    }

    sealed class Device
    {
        internal string Path;
        internal bool Bluetooth;
    }
    readonly Func<string,Port> open;
    readonly AutoResetEvent changed=new AutoResetEvent(false);
    readonly Thread worker;
    readonly object gate=new object();
    volatile Device device;
    volatile bool closing;
    double until;
    byte strength;
    int serial;
    Port output;
    internal volatile bool Failed;
    internal static volatile string LastError;
    internal int Completed;
    internal bool Connected { get { return device!=null; } }

    internal Rumble(Func<string,Port> factory=null)
    {
        open=factory ?? (path=>new HidPort(path));
        worker=new Thread(Pump) { IsBackground=true, Name="DualSense vibration" };
        worker.Start();
    }

    internal void Connect(string path,bool wireless)
    {
        lock(gate)
        {
            if(closing) return;
            until=0;
            ResetTouch();
            Failed=false;
            device=String.IsNullOrEmpty(path) ? null : new Device { Path=path,Bluetooth=wireless };
            changed.Set();
        }
    }

    internal void Pulse(int milliseconds,byte power=75)
    {
        lock(gate)
        {
            if(closing || device==null) return;
            if(milliseconds<=0) ResetTouch();
            else if(touchPending)
            {
                epoch++;
                if(remaining<=192) ResetTouch();
                else milliseconds=Math.Min(milliseconds,35);
            }
            strength=power;
            until=milliseconds<=0 ? 0 : TimerQ.Now+milliseconds*.001;
            changed.Set();
        }
    }

    void ClosePort()
    {
        if(output!=null) output.Dispose();
        output=null;
    }

    bool Write(Device target,bool on,byte power=0)
    {
        bool ok=false;
        for(int i=0;i<3;i++)
        {
            if(on && (target!=device || closing)) return false;
            if(output==null) output=open(target.Path);
            if(output.Send(DualSense.Effect(target.Bluetooth,on,serial++,power)))
            {
                ok=true;
                break;
            }
            ClosePort();
            if(i<2) Thread.Sleep(6);
        }
        if(target==device) Failed=!ok;
        return ok;
    }

    void Pump()
    {
        Device last=null;
        bool playing=false;
        byte current=0;
        try
        {
            while(true)
            {
                Device requested;
                double deadline;
                byte power;
                bool hd;
                lock(gate) { requested=device; deadline=until; power=strength; hd=touchPending; }
                if(last!=requested || closing)
                {
                    if(playing) Write(last,false);
                    CloseUSB();
                    ClosePort();
                    playing=false;
                    last=requested;
                    serial=0;
                }
                if(closing) return;
                if(hd && last!=null && deadline<=TimerQ.Now)
                {
                    if(playing) { Write(last,false); playing=false; }
                    StreamTouch(last);
                    continue;
                }
                double remaining=deadline-TimerQ.Now;
                if(last!=null && remaining>0)
                {
                    if(!playing || current!=power)
                    {
                        if(!Write(last,true,power))
                        {
                            // A failed write is local to this pulse. The next hit retries.
                            lock(gate) if(last==device && until==deadline) until=0;
                            continue;
                        }
                        playing=true;
                        current=power;
                        lock(gate) if(until>0 && last==device) until=Math.Max(until,TimerQ.Now+.032);
                        continue;
                    }
                    changed.WaitOne(Math.Max(1,(int)Math.Ceiling(remaining*1000)));
                }
                else
                {
                    if(playing)
                    {
                        if(Write(last,false)) Interlocked.Increment(ref Completed);
                        else if(last==device && !closing)
                        {
                            // One more bounded retry batch for a lost stop.
                            changed.WaitOne(120);
                            if(Write(last,false)) Interlocked.Increment(ref Completed);
                            playing=false;
                            continue;
                        }
                        playing=false;
                    }
                    if(!hd) changed.WaitOne();
                }
            }
        }
        finally { CloseUSB(); ClosePort(); }
    }

    public void Dispose()
    {
        lock(gate) { closing=true; changed.Set(); }
        if(worker.Join(550)) changed.Dispose();
    }
}
