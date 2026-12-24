using System;
using System.IO;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Runtime.InteropServices;

// A real video stream, excluding album art, thumbnails and attached pictures.
internal sealed class Clip
{
    internal string Path;
    internal double Delay;
    internal bool Portrait;
    internal static string SafeInput(string path)
    {
        return path.EndsWith(".prmedia",StringComparison.OrdinalIgnoreCase)
            ? "-format_whitelist mp3,wav,flac,ogg,mov,mp4,m4a,3gp,3g2,mj2,matroska,webm,asf,avi,aac,aiff,mpeg,mpegts,flv " : "";
    }

    internal static string Tool(string name)
    {
#if PORTABLE
        return System.IO.Path.Combine(Bundle.Root,name+".exe");
#else
        string local=System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,name+".exe");
        return File.Exists(local) ? local : name+".exe";
#endif
    }
    internal static void Stop(Process p)
    {
        try { if(!p.HasExited) p.Kill(); }
        catch(InvalidOperationException) {}
        catch(System.ComponentModel.Win32Exception) {}
    }
    static string Probe(string path,string stream,CancellationToken cancel)
    {
        var info=new ProcessStartInfo {
            FileName=Tool("ffprobe"),
            Arguments="-v error -protocol_whitelist file,pipe "+SafeInput(path)+"-select_streams "+stream+
                " -show_entries stream=index,start_time,width,height:stream_side_data=rotation -of default=nw=1 \""+path+"\"",
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true
        };
        using(var proc=Process.Start(info))
        using(cancel.Register(()=>Stop(proc)))
        {
            proc.BeginErrorReadLine();
            var output=proc.StandardOutput.ReadToEndAsync();
            if(!proc.WaitForExit(7000)) { Stop(proc); throw new IOException(); }
            cancel.ThrowIfCancellationRequested();
            if(proc.ExitCode!=0) throw new IOException();
            return output.GetAwaiter().GetResult();
        }
    }
    static double Value(string data,string key)
    {
        foreach(var line in data.Split('\n'))
        {
            double value;
            if(line.StartsWith(key+"=",StringComparison.Ordinal) &&
                double.TryParse(line.Substring(key.Length+1),NumberStyles.Float,CultureInfo.InvariantCulture,out value) &&
                !double.IsInfinity(value) && !double.IsNaN(value)) return value;
        }
        return 0;
    }
    internal static Clip Find(string path,CancellationToken cancel)
    {
        try
        {
            string v=Probe(path,"V:0",cancel);
            if(!v.Contains("index=")) return null;
            string a=Probe(path,"a:0",cancel);
            bool rotated=Math.Abs(Value(v,"rotation"))%180==90;
            double w=Value(v,"width"),h=Value(v,"height");
            return new Clip {Path=path,Delay=Value(v,"start_time")-Value(a,"start_time"),
                Portrait=rotated ? w>h : h>w};
        }
        catch(System.ComponentModel.Win32Exception) {}
        catch(IOException) {}
        cancel.ThrowIfCancellationRequested();
        // FFmpeg can still decode ordinary video files on a machine without ffprobe.
        string ext=System.IO.Path.GetExtension(path).ToLowerInvariant();
        return ext.Length>1 && "|.mp4|.mkv|.mov|.webm|.avi|.m4v|.wmv|.mpg|.mpeg|.ts|.m2ts|.flv|".Contains("|"+ext+"|")
            ? new Clip { Path=path } : null;
    }
}

internal sealed class Video : IDisposable
{
    internal const int Width=960, Height=540, Fps=30;
    const int Capacity=5;
    readonly byte[][] buffers=new byte[Capacity][];
    readonly Thread worker;
    readonly object gate=new object();
    readonly Clip clip;
    readonly int firstFrame;
    Process process;
    volatile bool stopped;
    int read, written;
    internal volatile bool Failed, Ended;
    int displayed=-1;
    internal int Current { get { return displayed<0 ? -1 : displayed+firstFrame; } }
    internal bool Portrait { get { return clip.Portrait; } }

    internal Video(Clip source,double startTime=0)
    {
        clip=source;
        // When the user turns the clip back on, start close to the frozen
        // audio position. Decode a few frames of preroll before displaying it.
        firstFrame=Math.Max(0,(int)((startTime-clip.Delay)*Fps)-3);
        worker=new Thread(Decode) { Name="PianoRush video",IsBackground=true,Priority=ThreadPriority.BelowNormal };
        worker.Start();
    }

    void Decode()
    {
        // CFR conversion uses source timestamps, including variable frame rates.
        // Let FFmpeg autorotate the picture before fitting it into the viewport.
        string filters="setpts=PTS-STARTPTS,fps=30,scale=960:540:force_original_aspect_ratio=decrease:"+
            "force_divisible_by=2:flags=fast_bilinear,pad=960:540:(ow-iw)/2:(oh-ih)/2,setsar=1";
        string seek=firstFrame==0 ? "" : " -ss "+(firstFrame/(double)Fps+Math.Max(0,clip.Delay)).ToString("F6",CultureInfo.InvariantCulture);
        var info=new ProcessStartInfo { FileName=Clip.Tool("ffmpeg"),
            Arguments="-nostdin -loglevel error -protocol_whitelist file,pipe -threads 3 -filter_threads 2"+seek+" "+Clip.SafeInput(clip.Path)+"-i \""+
                clip.Path+"\" -map 0:V:0 -an -sn -dn -vf "+filters+" -threads 1 -pix_fmt bgra -f rawvideo pipe:1",
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true };
        try
        {
            using(var p=new Process {StartInfo=info})
            {
                if(stopped) return;
                p.Start();
                try
                {
                    lock(gate) { if(stopped) return; process=p; }
                    p.BeginErrorReadLine();
                    var pipe=p.StandardOutput.BaseStream;
                    while(!stopped)
                    {
                        lock(gate)
                        {
                            while(!stopped && written-read>=Capacity) Monitor.Wait(gate);
                            if(stopped) return;
                        }
                        int slot=written%Capacity;
                        byte[] data=buffers[slot] ?? (buffers[slot]=new byte[Width*Height*4]);
                        int filled=0;
                        while(filled<data.Length)
                        {
                            int n=pipe.Read(data,filled,data.Length-filled);
                            if(n==0)
                            {
                                if(!stopped) Failed=written==0 || filled!=0 || !p.WaitForExit(500) || p.ExitCode!=0;
                                return;
                            }
                            filled+=n;
                        }
                        lock(gate) written++;
                    }
                }
                finally
                {
                    lock(gate) process=null;
                    Clip.Stop(p);
                    p.WaitForExit(400);
                }
            }
        }
        catch(Exception) { if(!stopped) Failed=true; }
        finally { Ended=true; }
    }

    // Only the renderer consumes frames. Keep the chosen slot reserved until
    // OpenGL has copied it, without holding the decoder lock over the upload.
    internal bool Update(double audioTime,Canvas view)
    {
        double local=Math.Max(0,audioTime)-clip.Delay;
        if(local<0 || Failed) return false;
        int target=(int)Math.Floor(local*Fps+.00001)-firstFrame;
        int index;
        lock(gate) index=Math.Min(target,written-1);
        if(index>displayed)
        {
            view.UploadFrame(buffers[index%Capacity]);
            displayed=index;
            lock(gate) { read=index+1; Monitor.Pulse(gate); }
        }
        return displayed>=0 && (!Ended || target<=displayed+1);
    }
    public void Dispose()
    {
        lock(gate)
        {
            stopped=true;
            Monitor.PulseAll(gate);
            if(process!=null) Clip.Stop(process);
        }
        worker.Join(450);
    }
}

internal sealed partial class Canvas
{
    uint videoTexture;
    internal unsafe void UploadFrame(byte[] pixels)
    {
        if(videoTexture==0)
        {
            glGenTextures(1,out videoTexture);
            glBindTexture(Texture2D,videoTexture);
            glTexParameteri(Texture2D,10241,9729);
            glTexParameteri(Texture2D,10240,9729);
            glTexParameteri(Texture2D,10242,33071);
            glTexParameteri(Texture2D,10243,33071);
            glTexImage2D(Texture2D,0,6407,Video.Width,Video.Height,0,32993,5121,IntPtr.Zero);
        }
        glBindTexture(Texture2D,videoTexture);
        fixed(byte* ptr=pixels)
            glTexSubImage2D(Texture2D,0,0,0,Video.Width,Video.Height,32993,5121,(IntPtr)ptr);
    }
    internal void Picture(bool portrait,float folded)
    {
        if(portrait && folded<1)
        {
            // Place tall footage on both sides so it isn't hidden behind the lanes.
            for(int i=0;i<2;i++)
            {
                float x=i==0 ? 0 : 820;
                glEnable(Texture2D); glBindTexture(Texture2D,videoTexture);
                Tint(0xffffff,1); glBegin(7);
                glTexCoord2f(.32f,0); glVertex2f(x,0);
                glTexCoord2f(.68f,0); glVertex2f(x+460,0);
                glTexCoord2f(.68f,1); glVertex2f(x+460,720);
                glTexCoord2f(.32f,1); glVertex2f(x,720);
                glEnd(); glDisable(Texture2D);
            }
        }
        // The full texture already contains the uncropped portrait frame
        // with side padding. Bring it to the centre as the highway retracts.
        Sprite(videoTexture,640,360,1280,720,0xffffff,portrait?folded:1);
    }
    [DllImport(GL)] static extern void glTexSubImage2D(int target,int level,int x,int y,int width,int height,int format,int type,IntPtr data);
}
