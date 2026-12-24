using System;
using System.Diagnostics;
using System.Threading;
using System.Runtime.InteropServices;

internal static class TimerQ
{
    internal static double Now { get { return (double)Stopwatch.GetTimestamp()/Stopwatch.Frequency; } }
}

internal sealed partial class Playback : IDisposable
{
    internal const double Lead = 2.4;
    readonly Song song;
    readonly HitVoice hits;
    readonly PreviewLoop preview;
    readonly Thread worker;
    readonly AutoResetEvent wake = new AutoResetEvent(false), ready = new AutoResetEvent(false);
    readonly object sync = new object();
    readonly double lead;
    double position, stamp;
    internal volatile int Volume;
    bool running;
    volatile bool stop, pause;
    internal volatile string Error;
    internal volatile bool Started;
    internal volatile bool Stopped;

    // An event timestamp and a frame can query the same WASAPI clock independently.
    internal double At(double qpc)
    {
        lock (sync) return position + (running ? Math.Min(0.10, qpc-stamp) : 0);
    }
    internal double PreviewAt(double now) { return preview.Time(At(now)); }
    internal Playback(Song song,int volume=100,double lead=Lead,bool loop=false,HitVoice hits=null)
    {
        this.song = song;
        this.hits = hits;
        if(loop) { preview=new PreviewLoop(song); lead=0; }
        Volume=volume;
        this.lead=lead;
        position=-lead;
        worker = new Thread(Pump) { IsBackground = true, Name = hits==null?"PianoRush WASAPI":"PianoRush hits", Priority = ThreadPriority.AboveNormal };
        worker.SetApartmentState(ApartmentState.MTA);
        worker.Start();
    }
    internal void Pause(bool value) { pause = value; wake.Set(); }
    internal void Click()
    {
        if(Volume<=0 || hits==null || Stopped) return;
        hits.Trigger();
        wake.Set();
    }

    // Scale the output copy only. A 5 ms ramp keeps both channels in sync.
    internal static double ApplyVolume(short[] pcm,int frames,double gain,int volume)
    {
        double target=Math.Max(0,Math.Min(100,volume))*.01;
        if(gain==1 && target==1) return gain;
        if(gain==0 && target==0) { Array.Clear(pcm,0,frames*2); return 0; }
        double step=1.0/(Song.Rate/200);
        for(int i=0;i<frames*2;i+=2)
        {
            if(gain<target) gain=Math.Min(target,gain+step);
            else if(gain>target) gain=Math.Max(target,gain-step);
            pcm[i]=(short)(pcm[i]*gain);
            pcm[i+1]=(short)(pcm[i+1]*gain);
        }
        return gain;
    }
    public void Dispose()
    {
        stop = true;
        wake.Set();
        if (worker.Join(900)) { ready.Dispose(); wake.Dispose(); }
    }

    static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }
    static void Free(object o) { if (o != null) Marshal.ReleaseComObject(o); }

    void Pump()
    {
        IDevices devices = null;
        IDevice device = null;
        IClient client = null;
        IRender render = null;
        IClock clock = null;
        bool playing = false;
        IntPtr mmcss = IntPtr.Zero;
        try
        {
            uint task = 0;
            mmcss = AvSetMmThreadCharacteristics("Pro Audio", ref task);
            devices = (IDevices)new DeviceEnumerator();
            Check(devices.Default(0,1,out device));
            Guid id = typeof(IClient).GUID;
            object service;
            Check(device.Activate(ref id,23,IntPtr.Zero,out service));
            client = (IClient)service;
            var format = new Wave { Tag=1, Channels=2, Rate=Song.Rate, Bytes=Song.Rate*4, Align=4, Bits=16 };
            // Shared, event-driven WASAPI. Request conversion if the endpoint is not stereo/48 kHz.
            // Ask for the minimum shared buffer for live hits. The song keeps
            // its larger queue and its own clock even while we preview a hit.
            Check(client.Initialize(0,0x88040000,hits==null?400000:0,0,ref format,IntPtr.Zero));
            Check(client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle()));
            int capacity;
            Check(client.GetBufferSize(out capacity));
            id = typeof(IRender).GUID;
            Check(client.GetService(ref id,out service));
            render = (IRender)service;
            id = typeof(IClock).GUID;
            Check(client.GetService(ref id,out service));
            clock = (IClock)service;
            ulong hz;
            Check(clock.GetFrequency(out hz));

            WaitHandle[] handles = { ready, wake };
            short[] pcm = new short[capacity * 2];
            long cursor = -(long)(lead*Song.Rate);
            double gain=0;
            double lastAdvance = TimerQ.Now;
            ulong previous = 0;
            while (!stop)
            {
                if (pause && playing)
                {
                    Check(client.Stop());
                    playing = false;
                }
                ulong pos, qpc;
                Check(clock.GetPosition(out pos,out qpc));
                double now = TimerQ.Now;
                double clockStamp = qpc/10000000.0;
                if (Math.Abs(now-clockStamp) > 0.1 || pos == 0) clockStamp = now;
                double p = pos/(double)hz-lead;
                lock (sync)
                {
                    // Smooth small driver quantization errors, but follow a real discontinuity immediately.
                    double estimate = position + clockStamp-stamp;
                    if (playing && running && pos != 0 && Math.Abs(estimate-p) < 0.008)
                        p = estimate*0.78 + p*0.22;
                    position = p; stamp = clockStamp; running = playing && pos != 0;
                }
                if (!playing || pos != previous) lastAdvance = now;
                else if (now-lastAdvance > 2) throw new InvalidOperationException("Звуковое устройство не отвечает");
                previous = pos;
                if (!playing && pause)
                {
                    wake.WaitOne();
                    continue;
                }
                int queued;
                Check(client.GetCurrentPadding(out queued));
                int frames = capacity-queued;
                if (frames > 0)
                {
                    if(hits!=null) hits.Fill(pcm,frames,Volume);
                    else
                    {
                        if(preview==null) song.Fill(cursor,pcm,frames);
                        else preview.Fill(cursor,pcm,frames);
                        gain=ApplyVolume(pcm,frames,gain,Volume);
                    }
                    IntPtr ptr;
                    Check(render.GetBuffer(frames,out ptr));
                    Marshal.Copy(pcm,0,ptr,frames*2);
                    Check(render.ReleaseBuffer(frames,0));
                    cursor += frames;
                }
                if (!playing)
                {
                    Check(client.Start());
                    Started = playing = true;
                }
                WaitHandle.WaitAny(handles,25);
            }
        }
        catch (Exception ex) { Error = "Ошибка аудиовыхода  0x" + ex.HResult.ToString("X8"); }
        finally
        {
            if (playing && client != null) client.Stop();
            Free(clock); Free(render); Free(client); Free(device); Free(devices);
            if (mmcss != IntPtr.Zero) AvRevertMmThreadCharacteristics(mmcss);
            Stopped = true;
        }
    }

    [DllImport("avrt.dll",CharSet=CharSet.Unicode)]
    static extern IntPtr AvSetMmThreadCharacteristics(string task, ref uint index);
    [DllImport("avrt.dll")]
    static extern bool AvRevertMmThreadCharacteristics(IntPtr handle);

    [StructLayout(LayoutKind.Sequential, Pack=2)]
    struct Wave
    {
        public ushort Tag, Channels;
        public int Rate, Bytes;
        public ushort Align, Bits, Extra, ValidBits;
        public uint ChannelMask;
        public Guid Subformat;
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class DeviceEnumerator {}
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevices
    {
        [PreserveSig] int Enum(int flow,int mask,out IDeviceList list);
        [PreserveSig] int Default(int flow,int role,out IDevice device);
    }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int flags, IntPtr parameters,[MarshalAs(UnmanagedType.IUnknown)] out object service);
        [PreserveSig] int Properties(int mode,out IProperties bag);
    }
    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IClient
    {
        [PreserveSig] int Initialize(int mode,uint flags,long length,long period,ref Wave format,IntPtr session);
        [PreserveSig] int GetBufferSize(out int frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out int frames);
        [PreserveSig] int IsFormatSupported(int mode, IntPtr format, IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long normal, out long minimum);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid iid,[MarshalAs(UnmanagedType.IUnknown)] out object service);
    }
    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IRender
    {
        [PreserveSig] int GetBuffer(int frames,out IntPtr p);
        [PreserveSig] int ReleaseBuffer(int frames,int flags);
    }
    [ComImport, Guid("CD63314F-3FBA-4A1B-812C-EF96358728E7"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IClock
    {
        [PreserveSig] int GetFrequency(out ulong frequency);
        [PreserveSig] int GetPosition(out ulong position,out ulong qpc);
    }
}
