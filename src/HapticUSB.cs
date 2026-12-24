using System;
using System.Runtime.InteropServices;
using System.Threading;

internal sealed partial class Playback
{
    [ComImport,Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDeviceList
    {
        [PreserveSig] int Count(out int count);
        [PreserveSig] int Item(int index,out IDevice device);
    }
    [StructLayout(LayoutKind.Sequential)] struct Key { internal Guid Format; internal int Id; }
    [StructLayout(LayoutKind.Explicit,Size=24)] struct Value
    {
        [FieldOffset(0)] internal ushort Type;
        [FieldOffset(8)] internal IntPtr Data;
    }
    [ComImport,Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IProperties
    {
        [PreserveSig] int Count(out int count);
        [PreserveSig] int At(int index,out Key key);
        [PreserveSig] int Get(ref Key key,out Value value);
    }
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref Value value);

    internal sealed class HapticUSB : IDisposable
    {
        IClient client;
        IRender render;
        int capacity;
        bool started;
        readonly float[] buffer=new float[512*4];

        static bool IsPad(IDevice endpoint)
        {
            IProperties bag=null;
            Value value=new Value();
            try
            {
                var key=new Key {Format=new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"),Id=14};
                if(endpoint.Properties(0,out bag)<0 || bag.Get(ref key,out value)<0 || value.Type!=31) return false;
                string name=Marshal.PtrToStringUni(value.Data);
                return name!=null && (name.IndexOf("DualSense",StringComparison.OrdinalIgnoreCase)>=0 ||
                    name.IndexOf("Wireless Controller",StringComparison.OrdinalIgnoreCase)>=0);
            }
            finally { PropVariantClear(ref value); Free(bag); }
        }
        internal HapticUSB()
        {
            IDevices devices=null;
            IDeviceList endpoints=null;
            IntPtr format=IntPtr.Zero;
            try
            {
                devices=(IDevices)new DeviceEnumerator();
                Check(devices.Enum(0,1,out endpoints));
                int total;
                Check(endpoints.Count(out total));
                object obj;
                Guid id=typeof(IClient).GUID;
                for(int i=0;i<total;i++)
                {
                    IDevice d=null;
                    try
                    {
                        Check(endpoints.Item(i,out d));
                        if(!IsPad(d)) continue;
                        if(client!=null) throw new InvalidOperationException("Несколько аудиоустройств DualSense");
                        Check(d.Activate(ref id,23,IntPtr.Zero,out obj));
                        client=(IClient)obj;
                    }
                    finally { Free(d); }
                }
                if(client==null) throw new InvalidOperationException("Включи аудиоустройство DualSense");
                Check(client.GetMixFormat(out format));
                if(Marshal.ReadInt16(format)!=-2 || Marshal.ReadInt16(format,16)!=22)
                    throw new InvalidOperationException("Недоступен четырёхканальный режим");
                Wave w=(Wave)Marshal.PtrToStructure(format,typeof(Wave));
                if(w.Channels!=4 || w.Rate!=48000 || w.Bits!=32 || w.Align!=16 ||
                    w.Subformat!=new Guid("00000003-0000-0010-8000-00aa00389b71"))
                    throw new InvalidOperationException("Для DualSense нужны 4 канала, 48 кГц");
                Check(client.Initialize(0,0,350000,0,ref w,IntPtr.Zero));
                Check(client.GetBufferSize(out capacity));
                if(capacity<512) throw new InvalidOperationException("Короткий буфер DualSense");
                id=typeof(IRender).GUID;
                Check(client.GetService(ref id,out obj));
                render=(IRender)obj;
            }
            catch { Dispose(); throw; }
            finally { Marshal.FreeCoTaskMem(format); Free(endpoints); Free(devices); }
        }

        // First two channels are never driven. Only the rear pair goes to the actuators.
        internal static void Expand(byte[] packet,float[] samples)
        {
            for(int i=0;i<32;i++)
            for(int side=0;side<2;side++)
            {
                int k=i*2+13+side;
                int a=unchecked((sbyte)packet[k]);
                int b=i==31?a:unchecked((sbyte)packet[k+2]);
                for(int j=0;j<16;j++) samples[(16*i+j)*4+2+side]=(a+(b-a)*j/16f)/128f;
            }
        }
        internal void Submit(byte[] packet)
        {
            Expand(packet,buffer);
            double until=TimerQ.Now+.06;
            while(true)
            {
                int queued;
                Check(client.GetCurrentPadding(out queued));
                if(queued+512<=capacity) break;
                if(TimerQ.Now>until) throw new TimeoutException();
                Thread.Sleep(1);
            }
            IntPtr dst;
            Check(render.GetBuffer(512,out dst));
            Marshal.Copy(buffer,0,dst,buffer.Length);
            Check(render.ReleaseBuffer(512,0));
            if(!started) { Check(client.Start()); started=true; }
        }
        internal bool Pause()
        {
            if(!started) return true;
            started=false;
            return client.Stop()>=0 && client.Reset()>=0;
        }
        public void Dispose()
        {
            if(started) client.Stop();
            Free(render); Free(client);
        }
    }
}
