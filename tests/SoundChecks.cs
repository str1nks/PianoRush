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
