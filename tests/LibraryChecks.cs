using System;
using System.IO;
using System.Threading;
using System.Drawing;
using System.Windows.Forms;

internal sealed partial class Game
{
    internal static void TestLibrary(string videoFile)
    {
        using(var g=new Game()) g.CheckLibrary(videoFile);
    }

    void CheckLibrary(string videoFile)
    {
        string folder=Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"library-"+Guid.NewGuid())).FullName;
        settingsPath=Path.Combine(folder,"preferences");
        ClientSize=new Size(1280,720);
        using(pad=new DualSense())
        using(view=new Canvas(Handle))
        {
            pad.Enabled=true;
            var ct=CancellationToken.None;
            song=Song.Load(null,ct,delegate{});
            level=3; adjacent=true; Rebuild(); OpenMenu();
            ShowTab(3);
            LibraryInput(Keys.Enter,0);
            LibraryInput(Keys.None,1<<DualSense.R2);
            Checks.Require(bindings[0]==12 && bindings[6]==0 && MapPad(4096)==1,"pad swap");
            LibraryInput(Keys.Enter,0); LibraryInput(Keys.M,0);
            SaveSettings();
            item=7; ChooseItem();
            LoadSettings(settingsPath);
            Checks.Require(keys[0]==Keys.M && keys[6]==Keys.A && bindings[6]==0,"saved controls");
            Render(TimerQ.Now); view.Capture("tests/bindings.png");
            item=7; ChooseItem();
            ShowTab(0); Export(false); saving.Wait(); CheckExport();
            Checks.Require(files.Count==1,"map in library");
            var path=files[0].FilePath;
            Render(TimerQ.Now); view.Capture("tests/library.png");
            string key=chart.RecordKey();
            var loaded=Song.Load(path,ct,delegate{});
            song=loaded; Rebuild();
            Checks.Require(chart.RecordKey()==key && song.Package.Complete,"note identity");
            for(int idx=0;idx<4;idx++)
            for(int d=0;d<5;d++)
            for(int l=4;l<=6;l++)
            for(int a=0;a<(l==6?1:2);a++)
            {
                var p=(Part)idx;
                var expected=new Chart(song.Music,l,d,a==1,p);
                var actual=Package.MakeChart(song,l,d,a==1,p);
                Checks.Require(song.Package.Layout(p,d,l,a==1)!=null && expected.RecordKey()==actual.RecordKey(),"stored variant");
            }
            Checks.Require(Package.Save(folder,song,new Chart(song.Music,4,0,false,Part.Drums),false,2,null,ct)==path &&
                Directory.GetFiles(Path.GetDirectoryName(path),"*.prmap").Length==1,"one file per track");
            Console.WriteLine("100 variants round-tripped. Saving other settings reused same file.");
            library=false; volume=0; clickVolume=0;
            StartSong();
            StopAudio();
            double clock=-1;
            foreach(var n in chart.Notes)
            {
                while(clock<n.Time-.02)
                {
                    run.Recording.Add(13,clock); run.Expire(clock);
                    clock+=.017;
                }
                run.Press(n.Button,n.Time+.002);
                if(!n.Long) run.Release(n.Button,n.Time+.009);
                if(run.Charge>0 && !run.Boosting) run.Activate(n.Time+.01);
            }
            run.Recording.Add(13,49); run.Expire(49);
            FinishSong();
            int final=run.Score;
            Checks.Require(run.MasterPoints>0 && run.Held>0,"holds + overdrive");
            Export(true); saving.Wait(); CheckExport();
            Render(TimerQ.Now); view.Capture("tests/replay-save.png");
            OpenMenu();
            ShowTab(2);
            Checks.Require(scores.Count==1,"score table");
            Render(TimerQ.Now); view.Capture("tests/ranking.png");
            ShowTab(1);
            Checks.Require(files.Count==1 && files[0].Replay.Score==final,"replay metadata");
            Render(TimerQ.Now); view.Capture("tests/replays.png");
            ChooseItem(); loading.Wait(); TickGame(TimerQ.Now);
            Checks.Require(watching && mode==Mode.Play,"auto replay");
            StopAudio();
            for(double t=-2;t<50;t+=.037) song.Package.Replay.Play(run,t,ref cursor,ref replayHeld,ref replayOffset);
            Checks.Require(run.Score==final && run.MasterPoints>0,"replay score");
            FinishSong();
            ReadScores(); Checks.Require(scores.Count==1,"watching cannot rank");
            Console.WriteLine("Map, controls, score table and replay OK. Score "+final);
            if(videoFile!=null)
            {
                string input=Path.GetFullPath(videoFile);
                var sample=new Song("Тест видео"){Source=input,Imported=true};
                sample.Decode(input,ct,delegate{});
                sample.Movie=Clip.Find(input,ct);
                sample.Music=new Analysis{Beat=.5,Duration=sample.Duration};
                sample.Music.Events.Add(new Analysis.Event{Time=1,Weight=1});
                var shortChart=new Chart(sample.Music,5,0);
                var map=Package.Save(folder,sample,shortChart,false,1,null,ct);
                var output=Package.Load(map,ct,delegate{});
                try
                {
                    Checks.Require(output.Package.Video && output.Movie!=null && output.Frames==sample.Frames && output.Source!=input,"embedded mp4");
                    using(var clip=new Video(output.Movie))
                    {
                        Thread.Sleep(850);
                        Checks.Require(!clip.Failed,"video decode");
                    }
                }
                finally { Package.Cleanup(output); }
                Checks.Require(!File.Exists(output.Source),"clean temp");
                Console.WriteLine("Embedded video and cleanup OK");
            }
        }
        Directory.Delete(folder,true);
    }
}
