using System;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using System.Threading;
using System.Collections.Generic;

// Replay exact judgement calls in their original order, including expiry ticks.
// The audio clock only schedules them, so a dropped video frame cannot change a score.
internal sealed class Tape
{
    internal struct Edge { internal byte Code; internal double Time; }
    internal readonly List<Edge> Events=new List<Edge>();
    internal int Shift,Score;
    internal void Add(int code,double time) { Events.Add(new Edge{ Code=(byte)code,Time=time }); }

    internal void Play(Run run,double audio,ref int cursor,ref int held,ref double offset)
    {
        while(cursor<Events.Count)
        {
            var e=Events[cursor];
            if(e.Code!=14 && e.Time+offset>audio) break;
            cursor++;
            int b=e.Code;
            if(b<6) { held|=1<<b; run.Press(b,e.Time,false); }
            else if(b<12) { held&=~(1<<(b-6)); run.Release(b-6,e.Time); }
            else if(b==12) run.Activate(e.Time);
            else if(b==13) run.Expire(e.Time);
            else { offset-=e.Time; run.MoveClock(e.Time); }
        }
    }
}

internal sealed class Package
{
    internal int Lanes,Level,Speed,Count;
    internal Part Part;
    internal bool Adjacent;
    internal string Title,FilePath;
    internal long Frames;
    internal Tape Replay;
    internal readonly List<Note> Notes=new List<Note>();
    const int Magic=0x31535250, AllCharts=0x32535250;
    // 4 parts × 5 difficulties × (two 4-lane layouts, two 5-lane layouts, one 6-lane).
    internal const int VariantCount=100;
    internal bool Video;
    internal string MediaId;
    internal int PartMask;
    internal bool Complete { get { return MediaId!=null; } }
    readonly List<Note>[] variants=new List<Note>[VariantCount];
    internal List<Note> Layout(Part part,int level,int lanes,bool near)
    {
        if(!Complete) return part==Part && level==Level && lanes==Lanes && (lanes==6 || near==Adjacent) ? Notes : null;
        return variants[((int)part*5+level)*5+(lanes-4)*2+(near && lanes<6?1:0)];
    }
    internal static Chart MakeChart(Song song,int lanes,int level,bool near,Part part)
    {
        var saved=song.Package==null?null:song.Package.Layout(part,level,lanes,near);
        return new Chart(song.Music,lanes,level,near,part,saved);
    }

    static string Identity(Stream media,CancellationToken cancel)
    {
        if(media==null) return "DEMO";
        using(var hash=SHA256.Create())
        {
            long start=media.Position;
            byte[] buf=new byte[131072];
            int n;
            while((n=media.Read(buf,0,buf.Length))>0)
            {
                cancel.ThrowIfCancellationRequested();
                hash.TransformBlock(buf,0,n,null,0);
            }
            hash.TransformFinalBlock(buf,0,0);
            media.Position=start;
            return BitConverter.ToString(hash.Hash).Replace("-","");
        }
    }

    static void WriteVariants(BinaryWriter w,Song song,CancellationToken token)
    {
        for(int i=0;i<VariantCount;i++)
        {
            token.ThrowIfCancellationRequested();
            var c=MakeChart(song,4+i%5/2,i/5%5,i%5%2==1,(Part)(i/25));
            w.Write(c.Notes.Count);
            foreach(var n in c.Notes)
            { w.Write(n.Time); w.Write(n.End); w.Write((byte)n.Button); w.Write(n.Strength); }
        }
    }
    void ReadVariants(BinaryReader r,double duration,CancellationToken token)
    {
        int total=0;
        for(int i=0;i<VariantCount;i++)
        {
            token.ThrowIfCancellationRequested();
            int count=Number(r,0,200000);
            total+=count;
            Check(total<=8000000 && r.BaseStream.Length-r.BaseStream.Position>=18L*count);
            var list=variants[i]=new List<Note>(count);
            int[] buttons=(i%5%2==1?Chart.Near:Chart.Maps)[i%5/2];
            double prev=0;
            for(int j=0;j<count;j++)
            {
                double time=Value(r,prev,duration+.01),end=Value(r,time,duration+1);
                int b=r.ReadByte();
                Check(Array.IndexOf(buttons,b)>=0);
                list.Add(new Note(time,b,end-time){Strength=r.ReadByte()});
                prev=time;
            }
        }
        Check(total>0);
    }
    internal static bool IsPackage(string path)
    {
        var ext=Path.GetExtension(path);
        return String.Equals(ext,".prmap",StringComparison.OrdinalIgnoreCase) ||
               String.Equals(ext,".prreplay",StringComparison.OrdinalIgnoreCase);
    }
    static void Check(bool ok)
    {
        if(!ok) throw new InvalidDataException("Повреждённая или несовместимая карта / запись");
    }
    static int Number(BinaryReader r,int min,int max)
    {
        int n=r.ReadInt32(); Check(n>=min && n<=max); return n;
    }
    static double Value(BinaryReader r,double min,double max)
    {
        double n=r.ReadDouble(); Check(n>=min && n<=max); return n;
    }
    internal static Package Header(string path)
    {
        using(var r=new BinaryReader(File.OpenRead(path))) return ReadHeader(r,path);
    }
    // Old maps have no media ID. Skip their notes and analysis without decoding the song.
    internal string LegacyIdentity()
    {
        using(var r=new BinaryReader(File.OpenRead(FilePath)))
        {
            var old=ReadHeader(r,FilePath);
            Check(!old.Complete && old.Replay==null);
            r.BaseStream.Seek(old.Count*21L+16,SeekOrigin.Current);
            for(int i=0;i<4;i++)
                r.BaseStream.Seek(Number(r,0,200000)*29L,SeekOrigin.Current);
            long size=r.ReadInt64();
            Check(size>=0 && size==r.BaseStream.Length-r.BaseStream.Position);
            return size==0?"DEMO":Identity(r.BaseStream,CancellationToken.None);
        }
    }
    static Package ReadHeader(BinaryReader r,string path)
    {
        int version=r.ReadInt32();
        Check(version==Magic || version==AllCharts);
        var p=new Package{FilePath=path};
        var bytes=r.ReadBytes(Number(r,1,2048));
        p.Title=Encoding.UTF8.GetString(bytes);
        Check(p.Title.Length<=255 && !Array.Exists(p.Title.ToCharArray(),Char.IsControl));
        p.Frames=r.ReadInt64();
        Check(p.Frames>=Song.Rate/4 && p.Frames<=Song.Rate*7200L);
        if(version==AllCharts)
        {
            Check(String.Equals(Path.GetExtension(path),".prmap",StringComparison.OrdinalIgnoreCase));
            p.Video=r.ReadBoolean();
            p.PartMask=Number(r,1,15);
            p.MediaId=Encoding.ASCII.GetString(r.ReadBytes(Number(r,4,64)));
            Check(p.MediaId=="DEMO" || (p.MediaId.Length==64 && Array.TrueForAll(p.MediaId.ToCharArray(),Uri.IsHexDigit)));
            return p;
        }
        p.Lanes=Number(r,4,6); p.Level=Number(r,0,4); p.Speed=Number(r,0,2);
        p.Part=(Part)Number(r,0,3); p.Adjacent=r.ReadBoolean(); p.Count=Number(r,1,200000);
        if(r.ReadBoolean()) p.Replay=new Tape{Shift=Number(r,-300,300),Score=Number(r,0,Int32.MaxValue)};
        Check((p.Replay!=null)==String.Equals(Path.GetExtension(path),".prreplay",StringComparison.OrdinalIgnoreCase));
        return p;
    }
    static void Copy(Stream from,Stream to,CancellationToken cancel)
    {
        byte[] buffer=new byte[131072]; int n;
        while((n=from.Read(buffer,0,buffer.Length))>0)
        {
            cancel.ThrowIfCancellationRequested();
            to.Write(buffer,0,n);
        }
    }
    internal static string Save(string root,Song song,Chart chart,bool adjacent,int speed,Tape tape,CancellationToken token)
    {
        using(var media=song.Source==null?null:File.OpenRead(song.Source))
            return SaveWithMedia(root,song,chart,adjacent,speed,tape,token,media);
    }

    static string SaveWithMedia(string root,Song song,Chart chart,bool adjacent,int speed,Tape tape,CancellationToken token,FileStream media)
    {
        Check((tape==null || chart.Notes.Count>0) && song.Frames<=Song.Rate*7200L);
        string dir=Directory.CreateDirectory(Path.Combine(root,tape==null?"Maps":"Replays")).FullName;
        string title=song.Name;
        foreach(char c in Path.GetInvalidFileNameChars()) title=title.Replace(c,'_');
        string id=tape==null?Identity(media,token):null;
        if(tape==null)
        {
            foreach(var path in Directory.EnumerateFiles(dir,"*.prmap"))
            {
                token.ThrowIfCancellationRequested();
                try { if(Header(path).MediaId==id) return path; }
                catch(InvalidDataException) {}
                catch(IOException) {}
            }
        }
        var key=tape!=null?chart.RecordKey().Substring(0,10):id.Substring(0,Math.Min(12,id.Length));
        string name=title.Substring(0,Math.Min(60,title.Length))+" - "+key;
        string output=Path.Combine(dir,name+(tape==null?"":DateTime.Now.ToString(" - yyyyMMdd-HHmmss-fff"))+
            (tape==null?".prmap":".prreplay"));
        string tmp=Path.Combine(dir,Guid.NewGuid()+".partial");
        try
        {
            using(var w=new BinaryWriter(new FileStream(tmp,FileMode.CreateNew,FileAccess.Write)))
            {
                w.Write(tape==null?AllCharts:Magic);
                byte[] text=Encoding.UTF8.GetBytes(song.Name);
                w.Write(text.Length); w.Write(text); w.Write(song.Frames);
                var m=song.Music;
                if(tape==null)
                {
                    int mask=0;
                    for(int i=0;i<4;i++) if(m.Tracks[i].Count>0) mask|=1<<i;
                    Check(mask!=0);
                    w.Write(song.Movie!=null); w.Write(mask); w.Write(id.Length); w.Write(Encoding.ASCII.GetBytes(id));
                    WriteVariants(w,song,token);
                }
                else
                {
                    w.Write(chart.Buttons.Length); w.Write(chart.Difficulty); w.Write(speed);
                    w.Write((int)chart.Track); w.Write(adjacent); w.Write(chart.Notes.Count);
                    w.Write(true); w.Write(tape.Shift); w.Write(tape.Score);
                    foreach(var n in chart.Notes)
                    { w.Write(n.Time); w.Write(n.End); w.Write(n.Button); w.Write(n.Strength); }
                }
                w.Write(m.Beat); w.Write(m.Phase);
                foreach(var track in m.Tracks)
                {
                    w.Write(track.Count);
                    foreach(var e in track)
                    {
                        w.Write(e.Time); w.Write(e.Sustain); w.Write(e.Weight); w.Write(e.Key); w.Write(e.Accent);
                    }
                }
                if(tape!=null)
                {
                    w.Write(tape.Events.Count);
                    foreach(var e in tape.Events) { w.Write(e.Code); w.Write(e.Time); }
                }
                // Demo is built into the game. Imported media is embedded without absolute paths.
                if(media==null) w.Write(0L);
                else
                {
                    Check(media.Length>0 && media.Length<=8589934592L);
                    w.Write(media.Length);
                    Copy(media,w.BaseStream,token);
                }
            }
            token.ThrowIfCancellationRequested();
            if(File.Exists(output)) output=Path.Combine(dir,name+" - "+Guid.NewGuid().ToString("N").Substring(0,8)+Path.GetExtension(output));
            File.Move(tmp,output);
            return output;
        }
        finally { if(File.Exists(tmp)) File.Delete(tmp); }
    }

    internal static Song Load(string path,CancellationToken token,Action<string> progress)
    {
        progress("Открываю карту");
        using(var r=new BinaryReader(File.OpenRead(path)))
        {
            var p=ReadHeader(r,path);
            double duration=p.Frames/(double)Song.Rate;
            if(p.Complete) p.ReadVariants(r,duration,token);
            else
            {
                int[] buttons=(p.Adjacent?Chart.Near:Chart.Maps)[p.Lanes-4];
                double prev=0;
                for(int i=0;i<p.Count;i++)
                {
                    double time=Value(r,prev,duration+.01), end=Value(r,time,duration+1);
                    int b=Number(r,0,5);
                    Check(Array.IndexOf(buttons,b)>=0);
                    p.Notes.Add(new Note(time,b,end-time){Strength=r.ReadByte()});
                    prev=time;
                }
            }
            var music=new Analysis{Duration=duration,Beat=Value(r,.1,2),Phase=Value(r,-2,2)};
            foreach(var track in music.Tracks)
            {
                int count=Number(r,0,200000);
                for(int i=0;i<count;i++)
                    track.Add(new Analysis.Event{Time=Value(r,0,duration+.01),Sustain=Value(r,0,duration+1),
                        Weight=Value(r,0,100),Key=Number(r,0,127),Accent=r.ReadBoolean()});
            }
            if(p.Replay!=null)
            {
                int count=Number(r,0,4000000);
                double shift=p.Replay.Shift*.001;
                for(int i=0;i<count;i++)
                {
                    int code=r.ReadByte(); Check(code<=14);
                    double t=Value(r,-10,duration+8);
                    if(code==14) { shift-=t; Check(Math.Abs(shift)<.301); }
                    p.Replay.Add(code,t);
                }
            }
            long size=r.ReadInt64();
            Check(size>=0 && size<=8589934592L && size==r.BaseStream.Length-r.BaseStream.Position);
            music.BuildGrid(token);
            Song song;
            if(size==0) song=Song.Load(null,token,progress);
            else
            {
                string dir=Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Data","Media")).FullName;
                string file=Path.Combine(dir,Guid.NewGuid()+".prmedia");
                song=new Song(p.Title){Source=file,Imported=true,Package=p};
                try
                {
                    using(var f=new FileStream(file,FileMode.CreateNew,FileAccess.Write)) Copy(r.BaseStream,f,token);
                    song.Decode(file,token,progress);
                    Check(Math.Abs(song.Frames-p.Frames)<=4800);
                    song.Movie=Clip.Find(file,token);
                    token.ThrowIfCancellationRequested();
                }
                catch { Cleanup(song); throw; }
            }
            song.Package=p;
            song.Music=music;
            return song;
        }
    }
    internal static void Cleanup(Song song)
    {
        if(song==null || song.Package==null || song.Source==null) return;
        for(int i=0;i<6;i++)
        {
            try { File.Delete(song.Source); return; }
            catch(IOException) { Thread.Sleep(40); }
            catch(UnauthorizedAccessException) { return; }
        }
    }
}
