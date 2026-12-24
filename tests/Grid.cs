using System;
static partial class Checks
{
    static void CheckGrid()
    {
        var m=new Analysis { Beat=.5 };
        var random=new Random(412);
        for(int i=0;i<96;i++)
        {
            double t=.15+(i<48 ? i*.5 : 24+(i-48)*.4);
            double jitter=(random.NextDouble()-.5)*.032;
            m.Events.Add(new Analysis.Event { Time=t+jitter,Weight=.96,Accent=true });
            m.Events.Add(new Analysis.Event { Time=t+(i<48?.25:.2)+jitter,Weight=.61 });
        }
        var chart=new Chart(m,5,1);
        double error=0;
        int count=0;
        foreach(var note in chart.Notes)
        {
            if(Math.Abs(note.Time-24.15)<3) continue;
            double unit=note.Time<24?.25:.2;
            double offset=(note.Time-.15)/unit;
            error+=Math.Abs(offset-Math.Round(offset))*unit;
            count++;
        }
        Console.WriteLine("120 to 150 BPM: {0} events, mean grid deviation {1:F2} ms",count,error*1000/count);
        Require(count>=78 && error/count<.007,"local beat tracking");
        // A sparse shuffle plus straight eighths in the second phrase. The two
        // subdivisions must not be forced into the same timing pattern.
        var shuffle=new Analysis { Beat=.55 };
        for(int i=0;i<64;i++)
        {
            double t=.17+i*.55;
            shuffle.Events.Add(new Analysis.Event { Time=t, Weight=1.1 });
            shuffle.Events.Add(new Analysis.Event { Time=t+.55*(i<32?2.0/3:.5)+(i%2==0?.011:-.011),Weight=.68 });
        }
        var varied=new Chart(shuffle,5,2);
        int swing=0,even=0;
        double off=0;
        foreach(var n in varied.Notes)
        {
            double pos=(n.Time-.17)/.55;
            int beat=(int)Math.Floor(pos+.05);
            if(Math.Abs(pos-beat)<.1 || Math.Abs(beat-32)<4) continue;
            if(beat<32) swing++; else even++;
            off+=.55*Math.Abs(pos-beat-(beat<32?2.0/3:.5));
        }
        Console.WriteLine("Shuffle {0}, straight {1}, mean error {2:F2} ms",swing,even,off*1000/(swing+even));
        Require(swing>23 && even>23 && off/(swing+even)<.006,"shuffle and straight timing");
    }
}
