using System;

static partial class Checks
{
    static void CheckIntros(Song song)
    {
        for(int difficulty=0;difficulty<5;difficulty++)
        {
            var chart=new Chart(song.Music,5,difficulty);
            chart.Notes.Clear(); chart.Phrases.Clear();
            chart.Notes.Add(new Note(0,0));
            Require(new Run(chart).RestAt(-Playback.Lead)==null,"immediate first note keeps count-in");
            foreach(double first in new double[]{3,5,10,12,15,19.99,20,45})
            foreach(double speed in new double[]{.8,1,1.2})
            {
                chart.Notes[0]=new Note(first,0);
                var run=new Run(chart,speed);
                var intro=run.RestAt(-Playback.Lead);
                Require(intro!=null && intro.Intro && intro.Progress(-Playback.Lead)==1 &&
                        intro.Progress(0)==1 && intro.Progress(first-3)==1,"no lane flash on intro");
                Require(intro.Progress(first-2.95)<1 && intro.Progress(first-2.95)>0 &&
                        intro.Progress(first-chart.Travel/speed)==0,"3 second reveal before first note");
                Require(!run.Press(0,first-3) && run.Extra==0,"hidden intro ignores presses");
                Require(run.Press(0,first) && run.Perfect==1,"first note playable");
            }
        }
        Console.WriteLine("Delayed first note and immediate start OK at all difficulties and speeds");
    }

    static void CheckBreaksAndHits(Song song)
    {
        CheckIntros(song);
        var c=new Chart(song.Music,6,0);
        c.Notes.Clear();
        c.Phrases.Clear();
        c.Notes.Add(new Note(20,0,3));
        c.Notes.Add(new Note(20,3));
        c.Notes.Add(new Note(22,4));
        c.Notes.Add(new Note(42.99,2));
        c.Notes.Add(new Note(62.99,5,1));
        var r=new Run(c);
        int sounds=0;
        r.OnHit=delegate { sounds++; };
        Require(r.RestAt(0).Progress(0)==1 && r.RestAt(18).Progress(18)==0,"intro returns before travel");
        Require(r.Press(0,20) && r.Press(3,20.027) && sounds==1,"one click for a chord");
        Require(r.Press(4,22) && sounds==2,"tap while holding");
        r.Release(0,23);
        Require(sounds==2 && r.RestAt(22.8)==null && r.RestAt(30)==null,"no click on release or fold for 19.99s");
        r.Press(2,42.99);
        var rest=r.RestAt(44);
        Require(rest!=null && rest.Progress(43.1)==0 && rest.Progress(44.5)==1,"fold on exact 20s");
        double begin=rest.Start+Intermission.Settle, back=rest.Next-Intermission.Return;
        for(int i=0;i<=60;i++)
        {
            double f=i/60.0;
            float leaving=rest.Progress(begin+Intermission.Fold*f);
            float returning=rest.Progress(back+Intermission.Unfold*(1-f));
            Require(Math.Abs(leaving-f)<.00001 && Math.Abs(leaving-returning)<.00001,"reversible transition");
        }
        Require(rest.Progress(rest.Next-c.Travel/.8)==0,"slowest scroll fully visible");
        Require(!r.Press(2,47) && r.Extra==0 && sounds==3,"rest preserves combo and stays silent");
        Require(rest.Progress(59.3)>0 && rest.Progress(60.12)==0,"return fully before first note");
        Require(r.Press(5,62.99) && sounds==4 && r.RestAt(63.5)==null,"final hold stays visible");
        r.Expire(64);
        Require(sounds==4 && r.RestAt(65).Outro && r.RestAt(65.5).Progress(65.5)==1,"outro");
        r=new Run(c);
        r.OnHit=delegate { sounds++; };
        r.Press(1,20.01);
        r.Expire(22.5);
        Require(sounds==4,"misses and wrong presses silent");

        var voice=new HitVoice();
        short[] pcm=new short[6000];
        voice.Trigger(); voice.Fill(pcm,3000,100);
        int peak=0,at=0;
        for(int i=0;i<3000;i++)
        {
            Require(pcm[i*2]==pcm[i*2+1],"click stereo");
            int a=Math.Abs((int)pcm[i*2]);
            if(a>peak) { peak=a; at=i; }
        }
        Require(peak>15000 && peak<31000 && at<480 && pcm[5998]==0,"attack in first 10ms and short tail");
        voice.Trigger(); voice.Fill(pcm,3000,50);
        Require(Math.Abs((int)pcm[2*at])==peak/2,"independent click level");
        voice.Trigger(); voice.Fill(pcm,3000,0);
        Require(!Array.Exists(pcm,v=>v!=0),"muted");
        Console.WriteLine("20 s breaks, outro, hold and chord clicks, independent gain OK");
    }
}
