using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading;

internal enum Part { Rhythm, Melody, Drums, Vocals }

internal static class Parts
{
    internal static readonly string[] Names={"Ритм","Мелодия","Ударные","Вокал"};

    static string DirectoryPath()
    {
#if PORTABLE
        return Path.Combine(Bundle.Root,"analysis");
#else
        string root=AppDomain.CurrentDomain.BaseDirectory;
        if(!Directory.Exists(Path.Combine(root,"analysis")) &&
           String.Equals(new DirectoryInfo(root).Name,"tests",StringComparison.OrdinalIgnoreCase))
            root=Directory.GetParent(root.TrimEnd('\\')).FullName;
        return Path.Combine(root,"analysis");
#endif
    }

    static void Blocks(Song song,CancellationToken cancel,Action<byte[],int> feed)
    {
        byte[] buffer=new byte[Song.Rate*4];
        long left=song.Frames*4;
        foreach(var chunk in song.Audio)
        {
            cancel.ThrowIfCancellationRequested();
            int bytes=(int)Math.Min(left,buffer.Length);
            Buffer.BlockCopy(chunk,0,buffer,0,bytes);
            feed(buffer,bytes);
            left-=bytes;
        }
    }

    static string Cache(Song song,string root,CancellationToken cancel)
    {
        using(var hash=SHA256.Create())
        {
            foreach(var name in new[]{"separate.py","transcribe.py"})
            {
                var src=File.ReadAllBytes(Path.Combine(root,name));
                hash.TransformBlock(src,0,src.Length,null,0);
            }
            Blocks(song,cancel,(data,n)=>hash.TransformBlock(data,0,n,null,0));
            hash.TransformFinalBlock(new byte[0],0,0);
            return Path.Combine(root,"cache",BitConverter.ToString(hash.Hash).Replace("-","")+".notes");
        }
    }

    internal static bool Parse(Song song,List<string> lines)
    {
        if(lines.Count==0 || lines[lines.Count-1]!="OK") return false;
        var parts=Analysis.NewParts();
        for(int i=0;i<lines.Count-1;i++)
        {
            var tokens=lines[i].Split(' ');
            int p,weight,key;
            long time,length;
            if(tokens.Length!=6 || tokens[0]!="E" || !Int32.TryParse(tokens[1],out p) || p<0 || p>3 ||
               !Int64.TryParse(tokens[2],out time) || time<0 || time/1e6>=song.Duration ||
               !Int64.TryParse(tokens[3],out length) || length<0 || length/1e6>song.Duration-time/1e6+.001 ||
               !Int32.TryParse(tokens[4],out weight) || weight<0 || weight>2000 ||
               !Int32.TryParse(tokens[5],out key) || key<0 || key>127) return false;
            parts[p].Add(new Analysis.Event {
                Time=time/1e6, Sustain=p==2 ? 0 : Math.Min(length/1e6,song.Duration-time/1e6),
                Weight=weight/1000.0, Key=key, Accent=weight>=790
            });
        }
        // Unpitched material may have no separated events: retain detected real mix attacks.
        if(parts[0].Count==0) parts[0]=song.Music.Events;
        song.Music.SetParts(parts);
        return true;
    }

    internal static void Analyze(Song song,CancellationToken cancel,Action<string> status)
    {
        try
        {
            string root=DirectoryPath();
            string cache=Cache(song,root,cancel);
            if(File.Exists(cache) && Parse(song,new List<string>(File.ReadAllLines(cache)))) return;
            status("Подготовка разделения партий");
#if PORTABLE
            string python=Path.Combine(Bundle.Root,"python","python.exe");
#else
            string python=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                       @"Programs\Python\Python311\python.exe");
#endif
            var cfg=new ProcessStartInfo {
                FileName=File.Exists(python) ? python : "python.exe",
                Arguments="-I -B -u \""+Path.Combine(root,"transcribe.py")+"\"",
                WorkingDirectory=root, UseShellExecute=false, CreateNoWindow=true,
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true
            };
            var lines=new List<string>();
            using(var proc=new Process {StartInfo=cfg})
            {
                string diagnostic="";
                proc.ErrorDataReceived+=(sender,e)=>{ if(!String.IsNullOrEmpty(e.Data)) diagnostic=e.Data; };
                proc.Start();
                proc.BeginErrorReadLine();
                Action stop=delegate {
                    try { if(!proc.HasExited) proc.Kill(); }
                    catch(InvalidOperationException) {}
                    catch(System.ComponentModel.Win32Exception) {}
                };
                using(cancel.Register(stop))
                {
                    try
                    {
                        using(Stream stream=proc.StandardInput.BaseStream)
                            Blocks(song,cancel,(data,n)=>stream.Write(data,0,n));
                        string line;
                        while((line=proc.StandardOutput.ReadLine())!=null)
                        {
                            cancel.ThrowIfCancellationRequested();
                            int progress;
                            if(line.StartsWith("P ") && Int32.TryParse(line.Substring(2),out progress))
                            {
                                string label=progress<76 ? "Разделение партий" : progress<88 ? "Мелодия" : "Вокал";
                                status(label+"   "+progress+"%");
                            }
                            else if(line.StartsWith("E ") || line=="OK") lines.Add(line);
                        }
                        proc.WaitForExit();
                        cancel.ThrowIfCancellationRequested();
                        if(proc.ExitCode!=0 || !Parse(song,lines)) throw new InvalidDataException(diagnostic);
                    }
                    finally { stop(); }
                }
            }
            // Never store the audio or separated tracks. A partial write is ignored on next load.
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(cache));
                File.WriteAllLines(cache,lines,Encoding.ASCII);
            }
            catch(IOException) {}
            catch(UnauthorizedAccessException) {}
        }
        catch(Exception ex)
        {
            cancel.ThrowIfCancellationRequested();
            song.Music.Failure=ex.Message;
        }
    }
}
