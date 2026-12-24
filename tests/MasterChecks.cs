using System;
using System.IO;
using System.Threading;
using System.Drawing;
using System.Windows.Forms;

static partial class Checks
{
    static void CheckMaster(Song song)
    {
        for(int d=0;d<5;d++)
        {
            var chart=new Chart(song.Music,5,d);
            Require(chart.Phrases.Count>=2,"missing master groups");
            for(int i=1;i<chart.Notes.Count;i++)
            {
                var a=chart.Notes[i-1]; var b=chart.Notes[i];
                if(a.Time==b.Time) Require(a.Phrase==b.Phrase,"chord split across phrase");
            }
            var run=new Run(chart);
            int starts=0,breaks=0;
            run.Milestone=activation=>{ if(activation) starts++; else breaks++; };
            Require(!run.Activate(0),"empty activation");
            foreach(var n in chart.Notes) run.Press(n.Button,n.Time);
            run.Expire(song.Duration);
            Require(run.Collected==chart.Phrases.Count && run.Charge==8 && starts+breaks==0,"charge and cap");
            run=new Run(chart);
            int missed=0;
            foreach(var n in chart.Notes)
            {
                if(n.Phrase==1 && missed++==0) continue;
                run.Press(n.Button,n.Time);
            }
            run.Expire(song.Duration);
            Require(run.Collected==chart.Phrases.Count-1,"failed phrase & recovery");
        }
        var c=new Chart(song.Music,6,2);
        var r=new Run(c);
        int activated=0,lost=0;
        r.Milestone=a=>{ if(a) activated++; else lost++; };
        int j=0;
        while(r.Combo<50 || r.Charge<8)
        {
            var n=c.Notes[j++];
            r.Press(n.Button,n.Time);
        }
        double t=c.Notes[j-1].Time;
        Require(r.Activate(t) && r.Multiplier==12 && !r.Activate(t) && activated==1,"x12 and no retrigger");
        var next=c.Notes[j];
        r.Press(next.Button,next.Time);
        Require(r.LastMultiplier==12 && r.LastPoints==r.LastBase*12 && r.MasterPoints>0,"double score");
        r.Expire(t+2);
        Require(lost==1 && Math.Abs(r.Charge-6)<.00001,"one break pulse and drain");
        r.Expire(t+8);
        Require(lost==1 && !r.Boosting && r.Charge==0 && r.Multiplier==1,"timeout");
        foreach(int count in new[]{24,25})
        {
            var copy=new Chart(song.Music,4,0);
            copy.Notes.Clear();
            for(int i=0;i<30;i++) copy.Notes.Add(new Note(i,0));
            r=new Run(copy); lost=0;
            r.Milestone=a=>lost++;
            for(int i=0;i<count;i++) r.Press(0,i);
            r.Expire(32);
            Require(lost==(count==25?1:0),"threshold and consecutive misses");
        }
        // A held master note contributes only on successful release.
        var h=new Chart(song.Music,5,1);
        h.Notes.Clear(); h.Phrases.Clear();
        h.Phrases.Add(new Chart.Phrase {Start=0,End=2,Size=2});
        h.Notes.Add(new Note(0,0,2){Phrase=1});
        h.Notes.Add(new Note(1,3){Phrase=1});
        h.Notes.Add(new Note(4,3));
        for(int i=0;i<3;i++)
        {
            r=new Run(h);
            r.Press(0,0);
            if(i==2) r.Press(3,.5);
            r.Press(3,1);
            Require(r.Charge==0,"pending sustain");
            r.Release(0,i==1?1.1:2);
            Require(r.Charge==(i==0?4:0),"sustain, extra, break");
            if(i==0)
            {
                Require(r.Activate(2) && r.Charge==4,"half activation");
                r.Expire(3); r.Expire(3);
                Require(r.Charge==3,"paused song clock");
            }
        }
        Console.WriteLine("Silver phrases, holds, x12, half/full meter and 25-hit break threshold OK");
        CheckLaneSignals(song);
    }

    static void CheckLaneSignals(Song song)
    {
        var c=new Chart(song.Music,6,2);
        c.Notes.Clear(); c.Phrases.Clear();
        c.Phrases.Add(new Chart.Phrase {Start=1,End=1,Size=2});
        c.Notes.Add(new Note(1,0){Phrase=1});
        c.Notes.Add(new Note(1,5){Phrase=1});
        c.Notes.Add(new Note(2,1,1));
        c.Notes.Add(new Note(4,4));
        var r=new Run(c);
        var s=r.Signals;
        Require(s[0].KeyDepth(0,false)==0,"no effect before first press");
        r.Press(0,1); r.Release(0,1.002);
        r.Press(5,1.003); r.Release(5,1.004);
        Require(s[0].KeyDepth(1.05,false)==1 && s[5].KeyDepth(1.05,false)==1 &&
                s[0].Silver && s[5].Silver && s[0].Grade==3 && s[5].Grade==3,"fast silver chord");
        Require(s[0].KeyDepth(1.2,false)==0 && r.Activate(1.2),"tap release and master");
        r.Press(1,2);
        Require(!s[1].Silver && !s[1].HoldEnd && s[1].KeyDepth(2.9,true)==1,"hold contact");
        r.Release(1,3);
        Require(s[1].HoldEnd && s[1].KeyDepth(3.025,false)>0 && s[1].KeyDepth(3.1,false)==0,"hold release");
        r.MoveClock(.05);
        Require(Math.Abs(r.MasterStart-1.25)<.00001 && Math.Abs(s[1].JudgedAt-3.05)<.00001 &&
                s[1].KeyDepth(3.075,false)>0,"shift preserves animation timing");
        r.Press(2,3.5);
        Require(s[2].Grade<0 && s[2].KeyDepth(3.51,false)==1,"wrong key still responds");
        r.Expire(4.5);
        Require(s[4].Grade<0 && s[4].KeyDepth(4.5,false)==0,"miss without phantom press");
        Console.WriteLine("Tap, chord, sustain, miss and shifted visual timing OK");
    }

    static void CheckPreview()
    {
        var test=new Song("PCM buffer");
        for(int i=0;i<48;i++)
        {
            var block=new short[Song.Rate*2];
            for(int j=0;j<block.Length;j+=2)
            { block[j]=(short)((i+1)*100); block[j+1]=(short)-block[j]; }
            test.Audio.Add(block); test.Frames+=Song.Rate;
        }
        var loop=new PreviewLoop(test);
        Require(loop.Time(0)==24 && loop.Time(21)==25,"preview midpoint and wrap");
        var pcm=new short[Song.Rate*2];
        loop.Fill(loop.Length-Song.Rate/2,pcm,Song.Rate);
        Require(pcm[0]==4400 && pcm[1]==-4400 && pcm[Song.Rate]==0 && pcm[Song.Rate-2]==0 &&
                pcm[pcm.Length-2]==2500 && pcm[pcm.Length-1]==-2500,"fade and split loop buffer");
        Require(test.Audio[24][0]==2500,"unchanged PCM");
        Console.WriteLine("Menu loop, midpoint and stereo fades OK");
    }
}
