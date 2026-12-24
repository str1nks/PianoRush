using System;
using System.Threading;

internal enum Touch { Strike, Silver, Grip, End, Test }

// A bounded ring of actuator forces. Independent left/right spring responses
// overlap for chords. No microphone, speaker, music or game audio is routed here.
internal sealed partial class Rumble
{
    const int Ring=4096, Mask=Ring-1;
    const double Step=32.0/3000;
    readonly int[] forces=new int[Ring*2];
    readonly byte[] block=new byte[142];
    int head,remaining,epoch,counter;
    bool touchPending;
    internal int HDFrames;
    Playback.HapticUSB usb;

    void ResetTouch()
    {
        if(touchPending) Array.Clear(forces,0,forces.Length);
        remaining=0; touchPending=false; epoch++;
    }
    void CloseUSB()
    {
        if(usb!=null) { usb.Dispose(); usb=null; }
    }

    // Impulse response of a damped mass, at the actuator's 3 kHz control rate.
    // Precompute outside the input path; a soft grip has lower spring stiffness.
    static short[] Spring(double stiffness,double drag,int length)
    {
        short[] displacement=new short[length];
        double x=0,velocity=Math.Sqrt(stiffness);
        for(int i=0;i<length;i++)
        {
            velocity-=x*stiffness+velocity*drag;
            x+=velocity;
            displacement[i]=(short)Math.Round(x*110);
        }
        return displacement;
    }
    static readonly short[] snap=Spring(.16,.073,126), thump=Spring(.055,.034,270), soft=Spring(.032,.046,210);

    void Push(int side,short[] motion,int power,int delay=0)
    {
        int start=head+delay;
        for(int i=0;i<motion.Length;i++)
        {
            int value=motion[i]*power/100;
            int k=((start+i)&Mask)*2;
            if(side!=1) forces[k]+=value;
            if(side!=0) forces[k+1]+=value;
        }
        // Drain the receiver with zero force before stopping.
        remaining=Math.Max(remaining,delay+motion.Length+192);
    }
    internal void Feel(Touch effect,int side,int power)
    {
        lock(gate)
        {
            if(closing || device==null) return;
            // Both modes share the actuators. Preserve a brief motor kick on
            // simultaneous hits, then switch back to the pending note.
            if(effect==Touch.Grip && until>TimerQ.Now) return;
            until=Math.Min(until,TimerQ.Now+.035);
            switch(effect)
            {
                case Touch.Strike: Push(side,snap,power); break;
                case Touch.Grip: Push(side,soft,28); break;
                case Touch.End: Push(side,snap,50); break;
                case Touch.Silver: Push(side,snap,95); Push(side,snap,54,112); break;
                case Touch.Test:
                    Push(0,thump,98); Push(1,thump,98,675); Push(2,snap,100,1350); break;
            }
            touchPending=true;
            changed.Set();
        }
    }

    // Bluetooth output 0x32, 32 interleaved pairs per report, signed 8-bit.
    internal static void Header(byte[] data,int seq,int count,byte depth=16)
    {
        data[0]=0x32; data[1]=(byte)((seq&15)<<4);
        data[2]=0x91; data[3]=7; data[4]=0xfe; data[9]=depth;
        data[10]=(byte)count; data[11]=0x92; data[12]=64;
    }
    void StreamTouch(Device target)
    {
        int version;
        lock(gate) { if(!touchPending || target!=device) return; version=epoch; }
        try
        {
            if(output==null) output=open(target.Path);
            var config=DualSense.Effect(target.Bluetooth,false,serial++);
            int offset=target.Bluetooth?3:1;
            // Clear compatibility rumble flags; only update actuator power reduction.
            config[offset]=0; config[offset+1]=0x40;
            if(target.Bluetooth) DualSense.Seal(config);
            if(!output.Send(config)) throw new InvalidOperationException();
            if(!target.Bluetooth && usb==null) usb=new Playback.HapticUSB();
            double due=TimerQ.Now;
            while(!closing && target==device)
            {
                lock(gate)
                {
                    if(version!=epoch) return;
                    if(remaining<=0)
                    {
                        touchPending=false;
                        Interlocked.Increment(ref Completed);
                        return;
                    }
                    for(int i=0;i<64;i++)
                    {
                        int k=(head*2+i)&(Ring*2-1);
                        block[13+i]=unchecked((byte)Math.Max(-115,Math.Min(115,forces[k])));
                        forces[k]=0;
                    }
                    head=(head+32)&Mask;
                    remaining-=32;
                }
                if(target.Bluetooth)
                {
                    Header(block,serial++,counter++);
                    DualSense.Seal(block);
                    if(!output.Send(block)) throw new InvalidOperationException();
                }
                else usb.Submit(block);
                Failed=false;
                Interlocked.Increment(ref HDFrames);
                due+=Step;
                if(TimerQ.Now-due>Step) due=TimerQ.Now;
                while(!closing && target==device)
                {
                    double wait=due-TimerQ.Now;
                    if(wait<=0) break;
                    if(changed.WaitOne(Math.Max(1,(int)Math.Round(wait*1000))))
                        lock(gate) if(epoch!=version) return;
                }
            }
        }
        catch(Exception ex)
        {
            if(ex is System.Runtime.InteropServices.COMException || !target.Bluetooth) LastError=ex.Message;
            ClosePort(); CloseUSB();
            lock(gate) if(target==device && epoch==version) { ResetTouch(); Failed=true; }
        }
        finally { if(usb!=null && !usb.Pause()) CloseUSB(); }
    }
}
