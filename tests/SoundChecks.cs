using System;
using System.Threading;
using System.Collections.Generic;

static partial class Checks
{
    static void CheckSettings()
    {
        var advice=new TimingAdvice(40);
        foreach(int bias in new[]{-46,32,8})
        {
            advice.Reset();
            for(int i=0;i<24;i++)
            {
                double hit=i+(i%6==0 ? -2*bias : bias)*.001;
                advice.Record(i,hit-.003);
                advice.Record(i,hit+.003);
                if(i==14) { advice.Evaluate(-79); Require(!advice.Available,"small sample"); }
            }
            advice.Evaluate(-79);
            Require(advice.Count==24 && advice.Available==(bias!=8),"timing trend");
            if(advice.Available) Require(advice.Proposed==-79+bias,"relative offset");
        }
        advice.Reset();
        for(int i=0;i<20;i++) advice.Record(i,i+(i<15?.05:-.05));
        advice.Evaluate(0);
        Require(!advice.Available,"reversed timing trend");
        advice.Reset();
        for(int i=0;i<20;i++) advice.Record(i,i+.025);
        advice.Evaluate(290);
        Require(advice.Available && advice.Proposed==300,"offset cap");
        Console.WriteLine("Timing advice, chord weighting, outliers, sign and bounds OK");
        var clicks=Calibration.Clicks();
        short[] pcm=new short[1024];
        for(int i=0;i<Calibration.Beats;i++)
        {
            long start=(long)Math.Round(Song.Rate*(.4+i*.8));
            clicks.Fill(start-200,pcm,512);
            for(int j=0;j<400;j++) Require(pcm[j]==0,"no early click");
            Require(pcm[412]!=0 && pcm[412]==pcm[413],"click starts on beat");
        }
        short[] halves=(short[])pcm.Clone();
        Playback.ApplyVolume(halves,512,.5,50);
        for(int j=0;j<pcm.Length;j++) Require(halves[j]==pcm[j]/2,"stereo gain");
        double g=Playback.ApplyVolume(halves,512,.5,0);
        Require(g==0 && halves[412]==0,"mute ramp");
        Playback.ApplyVolume(halves,512,0,0);
        Require(Array.TrueForAll(halves,v=>v==0),"mute");
        clicks.Fill((int)Math.Round((.4+(Calibration.Beats-1)*.8)*Song.Rate)-200,halves,512);
        Playback.ApplyVolume(halves,512,1,100);
        for(int j=0;j<pcm.Length;j++) Require(halves[j]==pcm[j],"full volume and unchanged source");
        foreach(int delay in new[]{-289,-39,0,86,273,335})
        {
            var c=new Calibration();
            for(int i=0;i<3;i++) c.Tap(.4+i*.8);
            Require(c.Count==0,"warmup");
            for(int i=3;i<16;i++)
            {
                if(i==6) continue;
                double t=.4+i*.8+(i==8 ? (delay>0?-.2:.2) : delay*.001);
                c.Tap(t); c.Tap(t+.014);
            }
            Require(c.Count==12 && c.Update(13) && c.Used==11 && c.Offset==delay && c.Valid==(delay<=300),"tap estimate "+delay);
        }
        var unstable=new Calibration();
        for(int i=3;i<15;i++) unstable.Tap(.4+i*.8+(i%2==0?.12:-.12));
        Require(unstable.Update(Calibration.End) && !unstable.Valid,"unstable timing");
        var empty=new Calibration();
        Require(!empty.Update(5) && empty.Update(Calibration.End) && !empty.Valid,"no input timeout");
        Console.WriteLine("Calibration, outliers, timing bounds and stereo gain OK");
    }

    static void CheckHDHardware()
    {
        using(var controller=new DualSense())
        {
            Require(SpinWait.SpinUntil(()=>controller.FeedbackAvailable,3000),"Connect DualSense");
            Console.WriteLine(controller.Connection);
            double start=TimerQ.Now;
            controller.Feel(Touch.Test);
            bool ok=SpinWait.SpinUntil(()=>controller.FeedbackCount>0,2000);
            Console.WriteLine("HD frames {0}, elapsed {1:0.000}, completed {2}, error {3}, last HID {4}",
                controller.HDFrames,TimerQ.Now-start,ok,controller.FeedbackFailed,Rumble.LastError);
            Require(ok && controller.HDFrames==53 && !controller.FeedbackFailed,"HD write");
        }
    }

    static void CheckHardware()
    {
        using(var controller=new DualSense())
        {
            SpinWait.SpinUntil(()=>controller.FeedbackAvailable,1800);
            Console.WriteLine("Controller: {0}, output: {1}",controller.Connection,controller.FeedbackAvailable);
            if(!controller.FeedbackAvailable) return;
            for(int i=1;i<=3;i++)
            {
                controller.Hit(30+12*i,(byte)(40*i));
                bool ok=SpinWait.SpinUntil(()=>controller.FeedbackCount>=i,600);
                Console.WriteLine("Pulse {0}: start/stop writes {1}, failed {2}, {3}",i,ok,controller.FeedbackFailed,Rumble.LastError);
                if(!ok) throw new Exception("Controller output unavailable");
                Thread.Sleep(150);
            }
        }
    }

    sealed class FakePort : Rumble.Port
    {
        readonly Func<byte[],bool> send;
        internal FakePort(Func<byte[],bool> f) { send=f; }
        public bool Send(byte[] packet) { return send(packet); }
        public void Dispose() {}
    }

    static void CheckRumble()
    {
        var silent=new byte[142];
        Rumble.Header(silent,0,0,255);
        DualSense.Seal(silent);
        Require(BitConverter.ToUInt32(silent,138)==0x26e20c96,"HD protocol test vector");
        var hd=new List<byte[]>();
        using(var controller=new Rumble(path=>new FakePort(p=>{hd.Add((byte[])p.Clone());return true;})))
        {
            controller.Connect("test",true);
            controller.Feel(Touch.Test,2,100);
            Require(SpinWait.SpinUntil(()=>controller.Completed>0,2000),"HD completion");
            Require(hd.Count==54 && hd[0][3]==0 && hd[0][4]==64,"HD mode select");
            int left=0,right=0,both=0;
            for(int i=1;i<hd.Count;i++)
            {
                var p=hd[i];
                Require(p.Length==142 && p[0]==50 && p[1]==(i%16)*16 && p[9]==16 && p[10]==i-1,"HD continuity");
                var samples=new float[2048];
                Playback.HapticUSB.Expand(p,samples);
                for(int j=0;j<samples.Length;j+=4)
                    Require(samples[j]==0 && samples[j+1]==0 && Math.Abs(samples[j+2])<=1 && Math.Abs(samples[j+3])<=1,"silent USB front channels");
                for(int j=13;j<77;j+=2)
                {
                    if(p[j]!=0 && p[j+1]==0) left++;
                    if(p[j+1]!=0 && p[j]==0) right++;
                    if(p[j]!=0 && p[j+1]!=0) both++;
                    if(i>=50) Require(p[j]==0 && p[j+1]==0,"HD tail at rest");
                }
            }
            Require(left>60 && right>60 && both>30,"independent actuators");
            controller.Feel(Touch.Silver,0,100);
            Require(SpinWait.SpinUntil(()=>controller.HDFrames>53,500),"HD resume");
            controller.Pulse(0);
            controller.Pulse(60);
            Require(SpinWait.SpinUntil(()=>controller.Completed==2,500),"HD to normal");
            int before=hd.Count;
            controller.Pulse(165,145);
            controller.Feel(Touch.Strike,1,100);
            Require(SpinWait.SpinUntil(()=>controller.Completed==3,650),"normal to HD");
            Require(hd[before][3]==3 && hd[before][5]==145 && hd[hd.Count-1][0]==50,"motor kick before HD note");
        }
        Console.WriteLine("HD left, right, chord, USB isolation, Bluetooth sequence and cancellation OK");
        int opens=0, writes=0, stops=0;
        var packets=new List<byte[]>();
        using(var r=new Rumble(path=>{
            opens++;
            return new FakePort(p=>{
                packets.Add(p);
                if(++writes<=3) return false;
                if(p[p.Length==78?5:3]==0 && ++stops==1) return false;
                return true;
            });
        }))
        {
            r.Connect("bt",true); r.Pulse(60);
            Require(SpinWait.SpinUntil(()=>r.Failed,500),"HID failure");
            r.Pulse(60);
            Require(SpinWait.SpinUntil(()=>r.Completed==1,700) && !r.Failed && opens>=5,"retry after failure");
            for(int i=0;i<packets.Count;i++)
                Require(packets[i][1]==(i%16)*16,"BT sequence");
            r.Connect(null,false);
            r.Connect("usb",false); r.Pulse(50,120);
            Require(SpinWait.SpinUntil(()=>r.Completed==2,700),"plug in USB");
            Require(packets[packets.Count-1].Length==48,"switched output");
            Require(packets[packets.Count-2][3]==120 && packets[packets.Count-2][4]>32,"motor strength");
        }
        Console.WriteLine("Recovery after failed starts, dropped stop and BT to USB reconnect OK");
    }
}
