using System;
using System.Collections.Generic;
using System.Threading;
using System.Diagnostics;
using System.IO;

static partial class Checks
{
    internal static void Require(bool ok,string message) { if (!ok) throw new Exception(message); }
    static void CheckSong(Song s)
    {
        Require(s.Music.Failure==null,"Analysis worker: "+s.Music.Failure);
        Console.WriteLine("{0}: {1:0.00}s  BPM {2}  {3} candidates",s.Name,s.Duration,s.Music.Bpm,s.Music.Events.Count);
        for(int p=0;p<4;p++)
        {
            Part part=(Part)p;
            var source=s.Music.Tracks[p];
            for(int lanes=4;lanes<=6;lanes++)
            for(int level=0;level<5;level++)
            {
                var chart=new Chart(s.Music,lanes,level,false,part);
                var game=new Run(chart);
                double[] free={-1,-1};
                foreach(var n in chart.Notes)
                {
                    int hand=n.Button/3;
                    Require(n.Time>=free[hand]-.00001,"impossible chart");
                    free[hand]=n.End+chart.Recovery;
                    Require(n.End<=s.Duration+.00001 && n.Time>=0,"part bounds");
                    Predicate<Analysis.Event> matched=e=>Math.Abs(e.Time-n.Time)<=.052001 && (!n.Long || (e.Sustain>=.35 && Math.Abs(e.Time+e.Sustain-n.End)<1e-6));
                    Require(source.Exists(matched) || part==Part.Rhythm && s.Music.Tracks[2].Exists(matched),"invented onset or hold length");
                    Require(part!=Part.Drums || !n.Long,"hold on percussion");
                    Require(game.Press(n.Button,n.Time),"miss during perfect part playthrough");
                }
                game.Expire(s.Duration+1);
                Require(game.Perfect==chart.Notes.Count && game.Miss==0 && game.Extra==0,"part scoring");
                if(lanes==5 && level==1)
                    Console.WriteLine("  {0}: {1} hits, {2} holds, first {3:0.000} s",part,chart.Notes.Count,game.Held,chart.Notes.Count>0 ? chart.Notes[0].Time : -1);
            }
        }
        for (int lanes = 4; lanes <= 6; lanes++)
        {
            int count = 0;
            for (int d = 0; d < 5; d++)
            {
                Chart c = new Chart(s.Music,lanes,d);
                var other=new Chart(s.Music,lanes,d,true);
                Require(other.Notes.Count==c.Notes.Count,"layout note count");
                for(int i=0;i<c.Notes.Count;i++)
                {
                    var a=c.Notes[i]; var b=other.Notes[i];
                    Require(a.Time==b.Time && a.End==b.End && a.Button/3==b.Button/3 && Array.IndexOf(other.Buttons,b.Button)>=0,"layout changed rhythm");
                }
                Require(c.Notes.Count >= count && c.Notes.Count > 0,"density");
                count = c.Notes.Count;
                double[] last = {-99,-99};
                int[] used = new int[6];
                double gap = 0, prev = -1;
                Run game = new Run(c);
                foreach(var note in c.Notes)
                {
                    Require(note.Time >= prev && note.Time >= 0 && note.Time < s.Duration,"bounds");
                    int side = note.Button/3;
                    Require(note.Time-last[side] >= c.Recovery-.00001,"same hand collision");
                    Require(note.End>=note.Time && note.End<=s.Duration+.00001,"tail bounds");
                    last[side] = note.End;
                    if (prev >= 0) gap = Math.Max(gap,note.Time-prev);
                    prev = note.Time;
                    used[note.Button]++;
                    Require(game.Press(note.Button,note.Time),"perfect hit");
                }
                game.Expire(s.Duration+1);
                Require(game.Perfect == count && game.Best == count && game.Accuracy == 100,"perfect playthrough");
                int holds=c.Notes.FindAll(n=>n.Long).Count;
                Require(game.Held==holds,"hold count");
                if(s.Name=="Neon Steps") Require(holds>=3,"expected holds in demo");
                game = new Run(c);
                game.Expire(s.Duration+1);
                Require(game.Miss == count && game.Accuracy == 0,"miss playthrough");
                foreach (int b in c.Buttons) Require(used[b]>0 || count < 10,"lane coverage");
                if(lanes==5) Console.WriteLine("  level {0}: {1} notes {2:0.000}..{3:0.000} max gap {4:0.000}, lanes {5}, holds {6}",
                    d,count,c.Notes[0].Time,prev,gap,String.Join("/",used),holds);
            }
        }
    }

    static void CheckAudio()
    {
        using (var player = new Playback(new Song("Silence")))
        {
            Thread.Sleep(520);
            Console.WriteLine("Audio: {0} started {1}, position {2:F4}", player.Error,player.Started,player.At(TimerQ.Now));
            Require(player.Error == null && player.Started,"audio initialization failed");
            player.Pause(true);
            Thread.Sleep(100);
            double t = player.At(TimerQ.Now);
            Thread.Sleep(150);
            Require(Math.Abs(t-player.At(TimerQ.Now)) < 0.002 && t > -2.25,"pause");
            player.Pause(false);
            Thread.Sleep(350);
            double dt = player.At(TimerQ.Now)-t;
            Console.WriteLine("  elapsed after 350ms: {0:F3}",dt);
            Require(Math.Abs(dt-0.35)<0.054,"resume clock");
        }
    }

    [STAThread] static int Main(string[] args)
    {
        try
        {
            if (args.Length > 0 && args[0]=="--audio") { CheckAudio(); return 0; }
            if (args.Length > 0 && args[0]=="--pad") { CheckHardware(); return 0; }
            if (args.Length > 0 && args[0]=="--hd") { CheckHDHardware(); return 0; }
            if (args.Length > 0 && args[0]=="--video") { Game.TestVideo(args[1]); return 0; }
            if (args.Length > 0 && args[0]=="--views") { Game.TestViews(); return 0; }
            if (args.Length > 0 && args[0]=="--library") { Game.TestLibrary(args.Length>1?args[1]:null); return 0; }
            if (args.Length > 0 && args[0]=="--models") { CheckSignals(true); return 0; }
            if (args.Length > 0 && args[0]=="--cover")
            {
                Require(Clip.Find(Path.GetFullPath(args[1]),CancellationToken.None)==null,"album art detected as a video");
                Console.WriteLine("Album art ignored");
                return 0;
            }
            var watch = Stopwatch.StartNew();
            var song = Song.Load(null, CancellationToken.None, delegate{});
            Console.WriteLine("Demo generated and analyzed in {0}ms",watch.ElapsedMilliseconds);
            CheckSong(song);
            CheckPad();
            CheckRumble();
            CheckSettings();
            CheckSignals();
            CheckHolds(song);
            CheckGrid();
            CheckMaster(song);
            CheckBreaksAndHits(song);
            CheckPreview();
            if(args.Length>0 && args[0]=="--cache")
            {
                foreach(string file in Directory.GetFiles("analysis/cache","*.notes"))
                {
                    var cached=new Song("cached") { Frames=Song.Rate*3600L,Music=new Analysis { Beat=.5 } };
                    Require(Parts.Parse(cached,new List<string>(File.ReadAllLines(file))),"cache parse");
                    var grid=cached.Music.Grid;
                    var chart=new Chart(cached.Music,5,1);
                    int aligned=0;
                    foreach(var n in chart.Notes)
                    {
                        double pos=grid.Position(n.Time)*2;
                        if(Math.Abs(pos-Math.Round(pos))<.045) aligned++;
                    }
                    Console.WriteLine("BPM {0} Normal on beats or eighths {1}/{2}",cached.Music.Bpm,aligned,chart.Notes.Count);
                    for(int d=0;d<5;d++)
                    {
                        var c=new Chart(cached.Music,5,d);
                        var r=new Run(c);
                        foreach(var n in c.Notes) Require(r.Press(n.Button,n.Time),"cached playthrough");
                        r.Expire(cached.Duration);
                        Require(r.Perfect==c.Notes.Count,"cached score");
                        Console.Write("{0} ",c.Notes.Count);
                    }
                    Console.WriteLine();
                }
                return 0;
            }
            if(args.Length>0 && args[0]=="--frames")
            {
                Song imported=args.Length>1 ? Song.Load(args[1],CancellationToken.None,delegate{}) : null;
                if(imported!=null) CheckSong(imported);
                Game.Inspect(song,imported); return 0;
            }
            foreach(string path in args) CheckSong(Song.Load(path,CancellationToken.None,Console.WriteLine));
            Console.WriteLine("OK");
            return 0;
        }
        catch (Exception ex) { Console.WriteLine(ex); return 1; }
    }
}
