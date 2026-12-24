using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Text;

internal sealed class DualSense : NativeWindow, IDisposable
{
    internal const int Down = 6, Cross = 7, L1 = 8, R1 = 9, Options = 10, L2 = 11, R2 = 12;
    internal struct Change { internal int Pressed, Held; internal double When; internal bool Lost; }
    internal readonly ConcurrentQueue<Change> Events = new ConcurrentQueue<Change>();
    internal volatile string Connection = "";
    internal volatile bool Enabled;
    readonly Thread listener;
    readonly Rumble motor = new Rumble();
    volatile bool closing;
    bool bluetooth;
    double nextBind;
    IntPtr active, rejected;
    int previous;
    readonly byte[] raw = new byte[4096];
    readonly byte[] info = new byte[32];

    internal bool FeedbackFailed { get { return motor.Failed; } }
    internal bool FeedbackAvailable { get { return motor.Connected; } }
    internal int FeedbackCount { get { return motor.Completed; } }
    void BindOutput(IntPtr device,bool wireless)
    {
        string path=DevicePath(device);
        if(String.IsNullOrEmpty(path)) return;
        Configure(path,wireless);
    }
    void Configure(string path,bool wireless)
    {
        bluetooth=wireless;
        motor.Connect(path,wireless);
        Connection=wireless ? "DualSense  ·  Bluetooth" : "DualSense  ·  USB";
    }

    internal DualSense()
    {
        listener = new Thread(Listen) { IsBackground = true, Name="DualSense input", Priority=ThreadPriority.AboveNormal };
        listener.SetApartmentState(ApartmentState.STA);
        listener.Start();
    }

    void Listen()
    {
        CreateHandle(new CreateParams { Caption="PianoRush Input", Parent = new IntPtr(-3) });
        var devices = new RawDevice[] {
            new RawDevice { page=1, usage=5, flags=0x2100, window=Handle },
            new RawDevice { page=1, usage=4, flags=0x2100, window=Handle }
        };
        if (!RegisterRawInputDevices(devices,2,(uint)Marshal.SizeOf(typeof(RawDevice)))) Connection="Ошибка Raw Input";
        if (!closing) Application.Run();
        DestroyHandle();
    }

    bool IsSony(IntPtr device)
    {
        uint bytes = (uint)info.Length;
        info[0] = (byte)bytes;
        if (GetRawInputDeviceInfo(device,0x2000000b,info,ref bytes) == uint.MaxValue) return false;
        int vendor = BitConverter.ToInt32(info,8), product = BitConverter.ToInt32(info,12);
        return (vendor & 0xffff) == 0x054c && (product == 0x0ce6 || product == 0x0df2);
    }

    static string DevicePath(IntPtr device)
    {
        uint len = 0;
        GetRawInputDeviceInfo(device,0x20000007,null,ref len);
        if (len == 0 || len > 4096) return "";
        byte[] name = new byte[len*2];
        if (GetRawInputDeviceInfo(device,0x20000007,name,ref len) == uint.MaxValue) return "";
        return Encoding.Unicode.GetString(name).TrimEnd('\0');
    }

    // Decode standard USB, Bluetooth simple (including Windows padding), and extended reports.
    internal static int Decode(byte[] packet, int offset, int size)
    {
        if (size < 10 || offset < 0 || size > packet.Length-offset) return -1;
        int id = packet[offset];
        int b;
        if (id == 0x31 && size >= 12) b = offset+9;
        else if (id == 1) b = offset+((size == 10 || size == 78) ? 5 : 8);
        else return -1;
        int face = packet[b], hat = face & 15, other = packet[b+1];
        int mask = 0;
        if (hat == 5 || hat == 6 || hat == 7) mask |= 1;
        if (hat == 7 || hat == 0 || hat == 1) mask |= 2;
        if (hat == 1 || hat == 2 || hat == 3) mask |= 4;
        if (hat >= 3 && hat <= 5) mask |= 1<<Down;
        if ((face & 16) != 0) mask |= 8;
        if ((face & 128) != 0) mask |= 16;
        if ((face & 64) != 0) mask |= 32;
        if ((face & 32) != 0) mask |= 1<<Cross;
        if ((other & 1) != 0) mask |= 1<<L1;
        if ((other & 2) != 0) mask |= 1<<R1;
        if ((other & 4) != 0) mask |= 1<<L2;
        if ((other & 8) != 0) mask |= 1<<R2;
        if ((other & 32) != 0) mask |= 1<<Options;
        return mask;
    }

    void Read(IntPtr input)
    {
        double when = TimerQ.Now;
        uint length = (uint)raw.Length;
        int header = IntPtr.Size*2 + 8;
        uint read = GetRawInputData(input,0x10000003,raw,ref length,(uint)header);
        if (read == uint.MaxValue || read < header+8 || raw[0] != 2) return;
        IntPtr device = new IntPtr(BitConverter.ToInt64(raw,8));
        if (device == rejected || (active != IntPtr.Zero && active != device)) return;
        if (active == IntPtr.Zero)
        {
            if (!IsSony(device)) { rejected = device; return; }
            active = device;
        }
        int size = BitConverter.ToInt32(raw,header), count = BitConverter.ToInt32(raw,header+4);
        int start = header+8;
        if (size < 10 || count < 1 || (long)size*count > read-start) return;
        for (int j = 0; j < count; j++, start += size)
        {
            int held = Decode(raw,start,size);
            if (held < 0) continue;
            bool bt = size == 10 || size == 78 || raw[start] == 0x31;
            if ((motor.Connected && bluetooth!=bt) || (!motor.Connected && when>=nextBind))
            {
                nextBind=when+.5;
                BindOutput(device,bt);
            }
            if (held == previous) continue;
            if (Enabled) Events.Enqueue(new Change { Pressed=held & ~previous, Held=held, When=when });
            previous = held;
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0xff) Read(m.LParam);
        if (m.Msg == 0xfe)
        {
            rejected = IntPtr.Zero;
            if (m.WParam.ToInt32() == 1 && active == IntPtr.Zero && IsSony(m.LParam))
            {
                active = m.LParam;
                Connection = "DualSense";
                string path=DevicePath(active);
                if(path.Length>0) Configure(path,path.IndexOf("00001124",StringComparison.OrdinalIgnoreCase)>=0 ||
                                               path.IndexOf("VID&0002054C",StringComparison.OrdinalIgnoreCase)>=0);
            }
            if (m.WParam.ToInt32() == 2 && m.LParam == active)
            {
                active = IntPtr.Zero;
                motor.Connect(null,false);
                nextBind=0;
                previous = 0;
                Connection = "";
                Events.Enqueue(new Change { Lost=true, When=TimerQ.Now });
            }
        }
        if (m.Msg == 0x8001) { Application.ExitThread(); return; }
        base.WndProc(ref m);
    }

    internal void Hit(int milliseconds=46,byte strength=75) { motor.Pulse(milliseconds,strength); }
    internal void Feel(Touch effect,int side=2,int power=100) { motor.Feel(effect,side,power); }
    internal int HDFrames { get { return motor.HDFrames; } }

    // Short, optional emulated motor pulse. Output never blocks input or the render loop.
    internal static byte[] Effect(bool bt, bool on,int sequence=0,byte strength=75)
    {
        byte[] packet = new byte[bt ? 78 : 48];
        packet[0] = (byte)(bt ? 0x31 : 2);
        if (bt) { packet[1]=(byte)((sequence&15)<<4); packet[2] = 0x10; }
        int p = bt ? 3 : 1;
        // Keep motor control valid on stop and explicitly set both motors to zero.
        packet[p]=3;
        if (on) { packet[p+2]=strength; packet[p+3]=(byte)(strength*strength/175); }
        if(bt) Seal(packet);
        return packet;
    }

    internal static void Seal(byte[] packet)
    {
        int end=packet.Length-4;
        {
            uint crc = 0xffffffff;
            for (int i = -1; i < end; i++)
            {
                crc ^= i < 0 ? 0xa2u : packet[i];
                for (int j=0; j<8; j++) crc = (crc>>1) ^ ((crc&1) != 0 ? 0xedb88320u : 0u);
            }
            crc=~crc;
            for(int i=0;i<4;i++) packet[end+i]=(byte)(crc>>(i*8));
        }
    }

    internal void Silence() { motor.Pulse(0); }

    public void Dispose()
    {
        closing = true;
        if (Handle != IntPtr.Zero) PostMessage(Handle,0x8001,IntPtr.Zero,IntPtr.Zero);
        listener.Join(300);
        motor.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    struct RawDevice { internal ushort page,usage; internal uint flags; internal IntPtr window; }
    [DllImport("user32.dll")] static extern bool RegisterRawInputDevices(RawDevice[] devices,uint count,uint size);
    [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr h,uint command,[Out] byte[] bytes,ref uint length,uint header);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint GetRawInputDeviceInfo(IntPtr device,uint command,[In,Out] byte[] bytes,ref uint length);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h,int id,IntPtr w,IntPtr l);
}
