using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using System.Drawing;

internal sealed partial class Game
{
    internal static void TestViews() { using(var g=new Game()) g.CheckDesign(null); }
    internal static void TestVideo(string path) { using(var g=new Game()) g.CheckDesign(Path.GetFullPath(path)); }
    void CheckDesign(string path)
    {
        ClientSize=new Size(1280,720);
        using(pad=new DualSense())
        using(view=new Canvas(Handle))
        {
            pad.Enabled=true;
            song=Song.Load(null,CancellationToken.None,delegate{});
            Rebuild(); OpenMenu();
            if(path==null)
            {
                Render(previewStart+2.35); view.Capture("tests/menu.png");
                CheckDiamondViews();
                run=new Run(chart);
                playTime=audioTime=5.24;
                mode=Mode.Play;
                foreach(var n in chart.Notes) if(n.Time<=playTime) run.Press(n.Button,n.Time+.02);
                run.Expire(playTime);
                Render(TimerQ.Now); view.Capture("tests/scene.png");
                mode=Mode.Pause;
                Render(TimerQ.Now); view.Capture("tests/pause.png");
                mode=Mode.Play;
                int j=0;
                run=new Run(chart);
                while(run.Combo<50 || run.Charge<8)
                {
                    var n=chart.Notes[j++];
                    run.Press(n.Button,n.Time);
                    if(n.Phrase==1 && run.PhraseHits==1)
                    {
                        playTime=n.Time+.062;
                        Render(TimerQ.Now); view.Capture("tests/impact.png");
                    }
                }
                playTime=chart.Notes[j-1].Time;
                Render(TimerQ.Now); view.Capture("tests/ready.png");
                audio=new Playback(song,0,-chart.Notes[j-1].Time);
                int before=shift;
                try { Simulate(1<<DualSense.R2); }
                finally { StopAudio(); }
                Checks.Require(run.Boosting && shift==before,"R2 activates overdrive without changing calibration");
                playTime=chart.Notes[j].Time;
                run.Press(chart.Notes[j].Button,playTime);
                Checks.Require(run.Multiplier==12,"master HUD");
                playTime+=.058;
                run.Expire(playTime);
                Render(TimerQ.Now); view.Capture("tests/master.png");
                string folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,Guid.NewGuid().ToString());
                settingsPath=Path.Combine(folder,"test.settings");
                try
                {
                    LoadRecord();
                    FinishSong();
                    Checks.Require(run.RecordSaved && File.Exists(recordFile),"score save");
                    Render(TimerQ.Now); view.Capture("tests/score.png");
                    int high=run.Score;
                    run=new Run(chart);
                    LoadRecord();
                    Checks.Require(high==run.Record,"score load");
                    run.Score=high-1;
                    SaveRecord();
                    Checks.Require(!run.RecordSaved,"keep best");
                }
                finally
                {
                    if(File.Exists(recordFile)) File.Delete(recordFile);
                    if(Directory.Exists(Path.Combine(folder,"records"))) Directory.Delete(Path.Combine(folder,"records"));
                    if(Directory.Exists(folder)) Directory.Delete(folder);
                    settingsPath=recordFile=null;
                }
                mode=Mode.Calibrate; calibration=new Calibration();
                Render(TimerQ.Now); view.Capture("tests/taps.png");
                song.Imported=true;
                volume=0;
                OpenMenu();
                try
                {
                    Thread.Sleep(260);
                    Checks.Require(audio.Started && audio.PreviewAt(TimerQ.Now)>24,"preview in menu");
                    var loop=audio;
                    Change(1);
                    Checks.Require(loop==audio,"continuous menu preview");
                    Simulate(1<<DualSense.R2);
                    Thread.Sleep(80);
                    double p=audio.PreviewAt(TimerQ.Now);
                    Thread.Sleep(120);
                    Checks.Require(previewMuted && Math.Abs(audio.PreviewAt(TimerQ.Now)-p)<.002,"preview pause");
                    Simulate(1<<DualSense.R2);
                    Thread.Sleep(100);
                    Checks.Require(audio.PreviewAt(TimerQ.Now)>p+.045,"preview resume");
                    Render(TimerQ.Now); view.Capture("tests/listen.png");
                    StartSong();
                    Checks.Require(loop.Stopped && mode==Mode.Play && audio.At(TimerQ.Now)<0,"preview stopped for play");
                    Console.WriteLine("Menu controls, preview transition, score persistence and x12 display OK");
                }
                finally { StopAudio(); }
                return;
            }
            var silent=new Song("Тест видео");
            silent.Decode(path,CancellationToken.None,delegate{});
            silent.Movie=Clip.Find(path,CancellationToken.None);
            Checks.Require(silent.Movie!=null,"missing video");
            Console.WriteLine("Movie: delay {0:F3}, portrait {1}, audio {2:F3}",silent.Movie.Delay,silent.Movie.Portrait,silent.Duration);
            silent.Music=song.Music;
            song=silent;
            shift=183;
            volume=0;
            try
            {
                StartSong();
                var first=video;
                double deadline=TimerQ.Now+9;
                bool paused=false;
                int updates=0, last=-1,lag=0;
                while(TimerQ.Now<deadline && mode==Mode.Play && audioTime<2.6)
                {
                    TickGame(TimerQ.Now);
                    Render(TimerQ.Now); view.Present();
                    Checks.Require(video!=null && !video.Failed,"video decode");
                    if(audioTime>.15+song.Movie.Delay)
                    {
                        if(last!=video.Current) updates++;
                        last=video.Current;
                        lag=Math.Max(lag,(int)((audioTime-song.Movie.Delay)*Video.Fps)-last);
                    }
                    if(audioTime>1.3 && !paused)
                    {
                        PauseGame(); paused=true;
                        double before=audioTime;
                        int index=video.Current;
                        Thread.Sleep(210);
                        TickGame(TimerQ.Now); Render(TimerQ.Now);
                        Checks.Require(before==audioTime && video.Current==index,"pause froze clip");
                        Simulate(4);
                        Checks.Require(mode==Mode.Pause && clipDim==40,"dimming with pad");
                        Render(TimerQ.Now); view.Capture("tests/clip-settings.png");
                        Simulate(1);
                        Checks.Require(clipDim==30,"lower dim");
                        Simulate(16);
                        Checks.Require(!clipEnabled && video==null && first.Ended,"clip off");
                        Simulate(16);
                        Checks.Require(clipEnabled && video!=null,"clip on");
                        double seekLimit=TimerQ.Now+2;
                        while(video.Current<index && TimerQ.Now<seekLimit)
                        {
                            Render(TimerQ.Now); Thread.Sleep(5);
                        }
                        Checks.Require(video.Current==index && audioTime==before,"resume at paused audio frame");
                        PauseGame();
                        Render(TimerQ.Now); view.Capture("tests/movie.png");
                        if(video.Portrait)
                        {
                            view.Begin(ClientSize.Width,ClientSize.Height);
                            Stage(1);
                            view.Capture("tests/release/portrait-rest.png");
                        }
                    }
                    Thread.Sleep(3);
                }
                Console.WriteLine("Frames updated {0}, max lag {1}, last frame {2}",updates,lag,last);
                Checks.Require(paused && updates>=35 && lag<=3,"frame pacing");
                StartSong();
                Checks.Require(first.Ended && video!=first && video.Current<0,"restart decoder");
                OpenMenu();
                Checks.Require(video==null && audio==null,"release playback");
            }
            finally { StopAudio(); }
        }
    }

    void CheckDiamondViews()
    {
        int original=lanes;
        mode=Mode.Play;
        for(lanes=4;lanes<=6;lanes++)
        {
            Rebuild();
            chart.Phrases.Clear();
            chart.Notes.Clear();
            chart.Notes.Add(new Note(12,chart.Buttons[0],1));
            chart.Notes.Add(new Note(33,chart.Buttons[lanes-1]));
            run=new Run(chart,speeds[speed]);
            foreach(double t in new[]{-Playback.Lead,0,8.99,9.45,10.5})
            {
                playTime=audioTime=t;
                Render(TimerQ.Now);
                if(lanes==5 && (t==0 || t==9.45 || t==10.5))
                    view.Capture("tests/intro-"+Math.Round(100*t)+".png");
            }
            run.Press(chart.Buttons[0],12);
            run.Expire(13);
            for(int frame=0;frame<=120;frame++)
            {
                playTime=audioTime=frame<60 ? 13+Intermission.Settle+frame*Intermission.Fold/60 :
                    33-Intermission.Return+(frame-60)*Intermission.Unfold/60;
                run.Expire(playTime);
                Render(TimerQ.Now);
                if(frame==32) view.Capture("tests/diamonds-"+lanes+".png");
                view.Present();
            }
            Checks.Require(run.Press(chart.Buttons[lanes-1],33) && run.Perfect==2,"return after break");
        }
        lanes=original; Rebuild();
        Console.WriteLine("Diamond assembly and return rendered on 4, 5 and 6 lanes");
    }
}
