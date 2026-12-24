using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using System.Threading;
using System.Collections.Generic;

static partial class Checks
{
    static void CheckHolds(Song song)
    {
        var c=new Chart(song.Music,5,1);
        foreach(Part part in new[]{Part.Rhythm,Part.Melody,Part.Drums})
        {
            var notes=new Chart(song.Music,5,1,false,part).Notes;
            int quiet=notes.FindAll(n=>n.Strength==0).Count;
            int weak=notes.FindAll(n=>n.Strength>0 && n.Strength<85).Count;
            Require(quiet>0 && weak>0 && quiet+weak<notes.Count,"dynamic range "+part);
            Console.WriteLine("{0}: silent {1}, light {2}, strong {3}",part,quiet,weak,notes.Count-quiet-weak);
        }
        Run streak;
        c.Notes.Clear();
        for(int i=0;i<65;i++) c.Notes.Add(new Note(i,c.Buttons[0]));
        streak=new Run(c);
        for(int i=0;i<62;i++)
        {
            int before=streak.Score;
            streak.Press(c.Buttons[0],i);
            Require(streak.Score-before==5*Math.Min(6,1+(i+1)/10),"combo multiplier");
        }
        streak.Expire(62.5);
        Require(streak.Multiplier==1 && streak.Combo==0,"miss resets boost");
        c=new Chart(song.Music,5,1);
        var hold=c.Notes.Find(n=>n.Long);
        var game=new Run(c);
        int b=hold.Button;
        Require(game.Press(b,hold.Time) && game.Active[b]==hold && game.Held==0,"head");
        Require(!game.Press(b,hold.Time+.03) && game.Extra==0,"repeat");
        game.Release(b,hold.Time+.14);
        game.Expire(hold.End+1);
        Require(game.Broken==1 && game.Held==0 && game.Score==0,"early release");
        game=new Run(c);
        game.Press(b,hold.Time);
        game.Release(b,hold.End-.025);
        game.Release(b,hold.End+.02);
        Require(game.Held==1 && game.Score==7 && game.Active[b]==null,"release tolerance and no double credit");
        var first=c.Notes[0];
        Require(new Run(c).Resolve(3,first.Time)==first.Button,"diagonal");
        var tone=new Song("steady");
        for(int i=0;i<8;i++)
        {
            var data=new short[Song.Rate*2];
            if(i<5) for(int j=0;j<Song.Rate;j++) data[2*j]=data[2*j+1]=(short)(16000*Math.Sin(j*440*Math.PI*2/Song.Rate));
            tone.Audio.Add(data); tone.Frames+=Song.Rate;
        }
        tone.Music=Analysis.Scan(tone,CancellationToken.None,delegate{});
        var sustained=new Chart(tone.Music,4,0);
        Require(sustained.Notes.Count<3,"fallback must not invent a pulse under a steady note");
        Require(!sustained.Notes.Exists(n=>n.End>5.02),"no hold into silence");
    }

    static void CheckPad()
    {
        foreach (int kind in new int[]{64,10,78,79})
        {
            bool extended = kind==79;
            int p = extended ? 9 : kind==64 ? 8 : 5;
            byte[] buf = new byte[extended?78:kind];
            buf[0]=(byte)(extended ? 0x31 : 1);
            int[] face = { 6,0,2,24,136,72,4,40,8,8,8,8,8 };
            for(int j=0; j<face.Length; j++)
            {
                buf[p]=(byte)face[j];
                buf[p+1]=(byte)(j==8?1:j==9?2:j==10?32:j==11?4:j==12?8:0);
                Require(DualSense.Decode(buf,0,buf.Length)==1<<j,"button "+j);
            }
            buf[p]=0x17; buf[p+1]=0;
            Require(DualSense.Decode(buf,0,buf.Length)==11,"diagonal/chord");
            buf[p]=8;
            Require(DualSense.Decode(buf,0,buf.Length)==0,"neutral");
        }
        byte[] report=DualSense.Effect(true,true);
        Require(report[0]==0x31 && report.Length==78 && report[3]==3 && report[5]==75,"bluetooth rumble");
        byte[] wired=DualSense.Effect(false,false);
        Require(wired.Length==48 && wired[0]==2 && wired[1]==3 && wired[3]==0 && wired[4]==0,"stop rumble");
        Console.WriteLine("DualSense button reports OK");
    }
    static void CheckSignals(bool models=false)
    {
        var song=new Song("pulses");
        int rate=Song.Rate;
        for(int i=0;i<32;i++)
        {
            var data=new short[rate*2];
            if (i>=2 && i<31 && (i<11 || i>=19))
            {
                for(int f=0;f<rate;f++)
                {
                    int j=f%(rate/2);
                    short v=(short)(Math.Exp(-j/4200.0)*Math.Sin(j*0.058)*21000);
                    data[f*2]=data[f*2+1]=v;
                }
            }
            song.Audio.Add(data); song.Frames+=rate;
        }
        song.Music=Analysis.Scan(song,CancellationToken.None,delegate{});
        if(models)
        {
            Parts.Analyze(song,CancellationToken.None,Console.WriteLine);
            Require(song.Music.Failure==null,"model pipeline "+song.Music.Failure);
        }
        var c=new Chart(song.Music,6,1);
        if(c.Notes.Count!=42) Console.WriteLine(String.Join(" ",c.Notes.ConvertAll(n=>n.Time.ToString("0.000"))));
        Require(c.Notes.Count==42,"onsets around silence, expected 42 got "+c.Notes.Count);
        for(int i=0;i<c.Notes.Count;i++)
        {
            double expected=2+i*.5+(i<18?0:8);
            Require(Math.Abs(expected-c.Notes[i].Time)<.018,"pulse off beat");
        }
        var game=new Run(c);
        Require(game.Press(c.Notes[0].Button,2.01),"first hit");
        Require(!game.Press(c.Notes[0].Button,2.012) && game.Extra==1,"double tap rejected");
        Require(!game.Press(c.Notes[1].Button,2.79) && game.Miss==1,"late hit");
        var late=new Run(c);
        double after=c.Notes[0].Time+c.Window+.015;
        late.Expire(after);
        Require(!late.Press(c.Notes[0].Button,after) && late.Miss==1 && late.Extra==0,"one slip, one penalty");
        late.Press(c.Notes[0].Button,after+.015);
        Require(late.Extra==1,"second unrelated input");
        short[] output = new short[1000];
        song.Fill(2*rate-50,output,500);
        Require(output[98]==0 && output[102]!=0,"audio chunk boundary");
        song.Fill(song.Frames,output,500);
        Require(output[102]==0,"clear tail");
        Console.WriteLine("Pulse train and silence OK");
    }
}

internal sealed partial class Game
{
    internal static void Inspect(Song demo,Song imported)
    {
        Application.EnableVisualStyles();
        timeBeginPeriod(1);
        try { using (var form=new Game()) form.CheckViews(demo,imported); }
        finally { timeEndPeriod(1); }
    }
    void CheckViews(Song demo,Song imported)
    {
        ClientSize=new Size(1280,720);
        using (pad=new DualSense())
        using (view=new Canvas(Handle))
        {
            pad.Enabled=true;
            song=demo; Rebuild(); OpenMenu();
            view.Begin(1280,720);
            Render(previewStart+2.35);
            view.Capture("tests/menu.png");
            view.Present();
            Simulate(8);
            Checks.Require(mode==Mode.Calibrate && audio!=null,"open calibration");
            Simulate(32);
            Checks.Require(mode==Mode.Menu && shift==0 && audio==null,"cancel calibration");
            shift=-85;
            Simulate(8);
            audio.Volume=0; // Exercise the real playback clock without audible test clicks.
            int beats=0;
            double limit=TimerQ.Now+17;
            while(mode==Mode.Calibrate && audio!=null && TimerQ.Now<limit)
            {
                if(audio.At(TimerQ.Now)>=.4+beats*.8+.073)
                {
                    Simulate(1<<DualSense.Cross);
                    beats++;
                }
                TickGame(TimerQ.Now);
                Thread.Sleep(1);
            }
            Checks.Require(mode==Mode.Calibrate && audio==null && calibration.Valid,"calibration playback "+error);
            Render(TimerQ.Now); view.Capture("tests/calibration.png"); view.Present();
            Simulate(1<<DualSense.Options);
            Console.WriteLine("Simulated +73 ms, accepted {0} ms, previous -85 ms",shift);
            Checks.Require(mode==Mode.Menu && Math.Abs(shift-73)<8,"accept calibration");
            shift=0;
            OnMouseDown(new MouseEventArgs(MouseButtons.Left,1,398,432,0));
            OnMouseUp(new MouseEventArgs(MouseButtons.Left,1,398,432,0));
            Checks.Require(volume==40,"volume slider");
            Simulate(4);
            Checks.Require(volume==45,"volume step");
            SetVolume(0); Simulate(8);
            Checks.Require(mode==Mode.Menu && selection==4,"muted calibration");
            SetVolume(75);
            OnMouseDown(new MouseEventArgs(MouseButtons.Left,1,300,471,0));
            OnMouseUp(new MouseEventArgs(MouseButtons.Left,1,300,471,0));
            Checks.Require(selection==5 && clickVolume==0 && volume==75 && clickPlayer==null,"mute hits only");
            Simulate(4);
            Thread.Sleep(150);
            Checks.Require(clickVolume==5 && clickPlayer.Started && clickPlayer.Error==null,"short WASAPI hit");
            Simulate(1);
            Checks.Require(clickPlayer==null && clickVolume==0,"disable from menu");
            vibration=Vibration.Normal; selection=7; Simulate(4);
            Checks.Require(vibration==Vibration.Dynamic,"dynamic mode");
            Simulate(1);
            Checks.Require(vibration==Vibration.Normal,"normal mode");
            string temp=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,Guid.NewGuid()+".settings");
            try
            {
                settingsPath=temp; shift=-57; vibration=Vibration.Off; SaveSettings();
                shift=0; vibration=Vibration.Normal; volume=100; clickVolume=50; LoadSettings(temp);
                Checks.Require(volume==75 && clickVolume==0 && vibration==Vibration.Off && shift==-57,"saved audio settings");
                vibration=Vibration.Events; clipDim=70; clipEnabled=false; settingsDirty=true; SaveSettings();
                vibration=Vibration.Normal; clipDim=30; clipEnabled=true; LoadSettings(temp);
                Checks.Require(vibration==Vibration.Events && clipDim==70 && !clipEnabled,"saved video and event mode");
                clipDim=30; clipEnabled=true;
            }
            finally { settingsPath=null; File.Delete(temp); }
            shift=0; vibration=Vibration.Normal; notice="";
            Simulate(1<<DualSense.R1);
            Checks.Require(chart.Track==Part.Melody && chart.Notes.Count>0,"melody selector");
            Simulate(4);
            Checks.Require(chart.Track==Part.Drums && !chart.Notes.Exists(n=>n.Long),"percussion selector");
            Simulate(4);
            Checks.Require(chart.Track==Part.Vocals && chart.Notes.Count==0,"instrumental should have no vocals");
            Simulate(1<<DualSense.Cross);
            Checks.Require(mode==Mode.Menu,"empty chart should stay in menu");
            Simulate(1<<DualSense.R1); Simulate(1<<DualSense.Down);
            Checks.Require(chart.Track==Part.Rhythm && selection==0,"rhythm and settings");
            Console.WriteLine("Raw Input connection: "+pad.Connection);
            level=2; lanes=6; Rebuild();
            mode=Mode.Play; run=new Run(chart);
            playTime=22.6;
            foreach(var note in chart.Notes) if(note.Time<=playTime) run.Press(note.Button,note.Time+.01);
            Render(TimerQ.Now);
            Checks.Require(run.Multiplier==6 && boost==1,"stage at max combo");
            view.Capture("tests/play.png"); view.Present();
            var timer=System.Diagnostics.Stopwatch.StartNew();
            for(int j=0;j<90;j++)
            {
                playTime+=.004;
                Render(TimerQ.Now); view.Present();
            }
            Console.WriteLine("90 frames in {0} ms",timer.ElapsedMilliseconds);
            mode=Mode.Pause;
            Render(TimerQ.Now); view.Capture("tests/pause.png");
            shift=-79;
            run=new Run(chart);
            foreach(var note in chart.Notes) run.Press(note.Button,note.Time+.034);
            playTime=song.Duration+.7;
            run.Expire(playTime);
            recordFile=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,Guid.NewGuid()+".score");
            try { FinishSong(); }
            finally { File.Delete(recordFile); recordFile=null; }
            Checks.Require(run.Timing.Available && shift==-79,"advice requires confirmation");
            Render(TimerQ.Now); view.Capture("tests/advice.png"); view.Present();
            Simulate(16);
            Checks.Require(shift==-45 && mode==Mode.Result,"apply with triangle");
            Simulate(16);
            Checks.Require(shift==-79,"undo with triangle");
            Adjust(1);
            Checks.Require(!run.Timing.Available && run.Timing.Count==0,"reset after manual adjustment");
            shift=0;
            lanes=5; level=1; Rebuild(); mode=Mode.Play;
            foreach(double point in new[]{4.17,5.25})
            {
                playTime=point; run=new Run(chart);
                foreach(var n in chart.Notes) if(n.Time<=point) run.Press(n.Button,n.Time);
                run.Expire(point);
                Render(TimerQ.Now); view.Capture(point<5?"tests/long.png":"tests/held.png"); view.Present();
            }
            if(imported!=null)
            {
                song=imported; level=1; lanes=5; OpenMenu(); ChoosePart(3);
                Render(previewStart+1.6); view.Capture("tests/parts.png"); view.Present();
                ChoosePart(0); selection=0; mode=Mode.Play;
                song=imported; lanes=4; level=2; adjacent=true; Rebuild(); run=new Run(chart);
                Note next=chart.Notes.Find(n=>n.Long && n.Time>6 && n.End-n.Time>.7);
                playTime=next==null ? song.Duration*.5 : next.Time-.57;
                foreach(var n in chart.Notes) if(n.Time<=playTime) run.Press(n.Button,n.Time);
                run.Expire(playTime);
                Render(TimerQ.Now); view.Capture("tests/preview.png"); view.Present();
            }
            lanes=6; level=1; adjacent=false; OpenMenu();
            var old=Handle;
            ToggleFullscreen(); ToggleFullscreen();
            Checks.Require(Handle==old,"context changed");
            OpenMenu();
            // The sound test uses silent PCM, with the demo chart to exercise normal scoring.
            song=new Song("silent integration track");
            song.Audio.Add(new short[Song.Rate*2]);
            song.Audio.Add(new short[Song.Rate*2]);
            song.Frames=Song.Rate*2;
            song.Music=demo.Music;
            Rebuild();
            Simulate(1<<DualSense.Down);
            Simulate(1);
            Checks.Require(lanes==5,"pad menu");
            Simulate(1<<DualSense.Down); Simulate(4);
            Checks.Require(adjacent && chart.Buttons[1]==1,"adjacent layout");
            Simulate(1<<DualSense.Down); Simulate(1);
            Checks.Require(speed==0,"note speed");
            chart.Notes.RemoveAll(n=>n.End>song.Duration);
            vibration=Vibration.Off;
            Simulate(1<<DualSense.Cross);
            try
            {
                Thread.Sleep(260);
                TickGame(TimerQ.Now);
                Checks.Require(mode==Mode.Play && audio.Error==null,"game audio: "+error);
                Simulate(1<<DualSense.L2);
                Checks.Require(audio.Volume==70 && volume==70,"live gain");
                Simulate(1<<DualSense.Options);
                Checks.Require(mode==Mode.Pause,"pause");
                Simulate(1<<DualSense.R1);
                Checks.Require(clickVolume==5 && shift==0 && volume==70 && !run.Boosting,"separate pause controls");
                Simulate(1<<DualSense.L1);
                Checks.Require(clickVolume==0 && clickPlayer==null,"mute click on pause");
                Simulate(2);
                Checks.Require(shift==5,"increase paused offset");
                Simulate(1<<DualSense.Down);
                Checks.Require(shift==0,"restore paused offset");
                Simulate(1<<DualSense.R2);
                Checks.Require(audio.Volume==75 && volume==75,"paused gain");
                Thread.Sleep(100);
                Simulate(1<<DualSense.Cross);
                int hits=0;
                bool pausedHold=false;
                double deadline=TimerQ.Now+8;
                while(mode==Mode.Play && TimerQ.Now<deadline)
                {
                    Application.DoEvents();
                    int held=0;
                    for(int i=0;i<hits;i++) if(chart.Notes[i].End>playTime) held|=1<<chart.Notes[i].Button;
                    if(padHeld!=held) Feed(held);
                    if(held!=0 && !pausedHold)
                    {
                        Simulate(1<<DualSense.Options);
                        Checks.Require(mode==Mode.Pause,"pause in hold");
                        Feed(0); Thread.Sleep(60); Simulate(1<<DualSense.Cross);
                        Feed(held); pausedHold=true;
                    }
                    if(hits<chart.Notes.Count && playTime>=chart.Notes[hits].Time)
                    {
                        var note=chart.Notes[hits];
                        if(note.Long) Feed(held|(1<<note.Button));
                        else Simulate(1<<note.Button);
                        hits++;
                    }
                    TickGame(TimerQ.Now);
                    if((int)(playTime*1000)%5==0) { Render(TimerQ.Now); view.Present(); }
                    Thread.Sleep(1);
                }
                Console.WriteLine("Playthrough {0}: hit {1}/{2}, held {3}, broken {4}, extra {5}, input {6}",mode,run.Perfect,hits,run.Held,run.Broken,run.Extra,pad.Connection);
                Checks.Require(mode==Mode.Result && hits==chart.Notes.Count && run.Perfect==hits && run.Extra==0 && pausedHold && run.Held>0,"end of track");
                Simulate(32);
                Checks.Require(mode==Mode.Menu,"back");
                Console.WriteLine("Integration OK: {0} successful hits",hits);
            }
            finally { StopAudio(); }
        }
    }

    void Simulate(int pressedBits)
    {
        int previous=padHeld;
        Feed(previous|pressedBits);
        Feed(previous);
    }

    void Feed(int bits)
    {
        pad.Events.Enqueue(new DualSense.Change { When=TimerQ.Now, Held=bits, Pressed=bits&~padHeld });
        Drain();
    }
}
