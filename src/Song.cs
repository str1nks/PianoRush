using System;
using System.IO;
using System.Diagnostics;
using System.Threading;
using System.Collections.Generic;

internal sealed class Song
{
    internal const int Rate = 48000;
    internal readonly string Name;
    // One-second chunks keep long imports off the contiguous-array allocation path.
    internal readonly List<short[]> Audio = new List<short[]>();
    internal long Frames;
    internal double Duration { get { return (double)Frames / Rate; } }
    internal Analysis Music;
    internal Clip Movie;
    internal bool Imported;
    internal string Source;
    internal Package Package;
    internal List<Analysis.Event>[] Score;

    internal Song(string name) { Name = name; }

    internal static Song Load(string path, CancellationToken token, Action<string> status)
    {
        if(Package.IsPackage(path)) return Package.Load(path,token,status);
        Song song;
        if (path == null)
        {
            status("Подготовка демотрека");
            song = Demo.Compose(token);
        }
        else
        {
            if (!File.Exists(path)) throw new IOException("Файл не найден");
            song = new Song(Path.GetFileNameWithoutExtension(path)) { Imported=true };
            path=Path.GetFullPath(path);
            song.Source=path;
            song.Decode(path, token, status);
            song.Movie=Clip.Find(path,token);
        }
        token.ThrowIfCancellationRequested();
        if (song.Frames < Rate / 4) throw new InvalidDataException("Слишком короткий аудиофайл");
        song.Music = Analysis.Scan(song, token, status);
        if(path==null) song.Music.SetParts(song.Score);
        else Parts.Analyze(song,token,status);
        token.ThrowIfCancellationRequested();
        status("Проверка ритма");
        song.Music.BuildGrid(token);
        return song;
    }

    internal void Decode(string path, CancellationToken token, Action<string> status)
    {
        status("Чтение аудио");
        var info = new ProcessStartInfo {
            FileName = Clip.Tool("ffmpeg"),
            Arguments = "-nostdin -loglevel error -xerror -protocol_whitelist file,pipe "+Clip.SafeInput(path)+"-i \"" +
                path + "\" -map 0:a:0 -vn -ac 2 -ar 48000 -f s16le pipe:1",
            RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true
        };
        using (var proc = new Process { StartInfo = info })
        {
            try { proc.Start(); }
            catch (System.ComponentModel.Win32Exception) {
                throw new IOException("Нужен ffmpeg.exe в PATH или рядом с игрой");
            }
            proc.BeginErrorReadLine();
            Action stop = delegate { try { if (!proc.HasExited) proc.Kill(); } catch (InvalidOperationException) {} catch (System.ComponentModel.Win32Exception) {} };
            using (token.Register(stop))
            {
                try
                {
                    var stream = proc.StandardOutput.BaseStream;
                    byte[] data = new byte[Rate * 4];
                    while (true)
                    {
                        token.ThrowIfCancellationRequested();
                        int bytes = 0, n;
                        while (bytes < data.Length && (n = stream.Read(data, bytes, data.Length - bytes)) != 0)
                            bytes += n;
                        if (bytes == 0) break;
                        short[] chunk = new short[Rate * 2];
                        Buffer.BlockCopy(data, 0, chunk, 0, bytes);
                        Audio.Add(chunk);
                        Frames += bytes / 4;
                        if(Package!=null && Frames>Package.Frames+Rate) throw new InvalidDataException("Длина записи не совпадает с картой");
                        if (Audio.Count % 10 == 0) status("Чтение аудио   " + Audio.Count + " с");
                        if (bytes < data.Length) break;
                    }
                    proc.WaitForExit();
                    token.ThrowIfCancellationRequested();
                    if (proc.ExitCode != 0 || Frames == 0)
                        throw new InvalidDataException("Нет доступной аудиодорожки. Выбери музыку или видео со звуком.");
                }
                finally { stop(); }
            }
        }
    }

    // Returns a 24 kHz analysis signal without making a second copy of the track.
    internal void Mono(long start, float[] dest, int offset, int count)
    {
        while (count > 0)
        {
            if (start >= Frames) { Array.Clear(dest, offset, count); break; }
            int pos = (int)(start % Rate);
            int pairs = (int)(Math.Min(Frames - start, Rate - pos) / 2);
            if (pairs == 0) { Array.Clear(dest, offset, count); break; }
            int take = Math.Min(pairs, count);
            short[] data = Audio[(int)(start / Rate)];
            int p = pos * 2;
            for (int j = 0; j < take; j++, p += 4)
                dest[offset++] = ((data[p] + data[p+2]) * 0.55f + (data[p+1] + data[p+3]) * 0.45f) / 65536;
            start += take * 2;
            count -= take;
        }
    }

    internal void Fill(long start, short[] dest, int frames,int p=0)
    {
        if (start < 0)
        {
            int blank = (int)Math.Min(-start, frames);
            Array.Clear(dest, p, blank * 2);
            start += blank; frames -= blank; p += blank * 2;
        }
        while (frames > 0 && start < Frames)
        {
            int index = (int)(start % Rate);
            int take = (int)Math.Min(Frames - start, Math.Min(frames, Rate - index));
            Array.Copy(Audio[(int)(start / Rate)], index * 2, dest, p, take * 2);
            start += take; p += take * 2; frames -= take;
        }
        if (frames > 0) Array.Clear(dest, p, frames * 2);
    }
}

internal static class Demo
{
    const int Beat = Song.Rate / 2, Length = 96 * Beat;
    const double Tau = Math.PI * 2;
    static readonly float[] sine = new float[16384];
    static Demo() { for (int i = 0; i < sine.Length; i++) sine[i] = (float)Math.Sin(Tau*i / sine.Length); }
    static float Sin(double phase) { return sine[(int)(phase * 16384) & 16383]; }

    static void Tone(float[] mix, int t, int key, double length, double level, bool bass)
    {
        double f = 440 * Math.Pow(2, (key - 69) / 12.0) / Song.Rate;
        double decay = Math.Exp(-(bass ? 2 : 4.1) / Song.Rate);
        int end = Math.Min(Length - t, (int)(Song.Rate * length));
        for (int i = 0; i < end; i++, level *= decay)
        {
            double phase = i * f;
            double tone = Sin(phase) + 0.38 * Sin(phase * 2.001) + (bass ? 0.16 : 0.32) * Sin(phase * 3.004);
            mix[t+i] += (float)(tone * level * Math.Min(1, i / 160.0) * Math.Min(1, (end-i)/1400.0));
        }
    }

    internal static Song Compose(CancellationToken token)
    {
        Song song = new Song("Neon Steps");
        song.Score=Analysis.NewParts();
        float[] mix = new float[Length];
        int[][] harmony = { new[]{45,52,57,60,64,71}, new[]{41,48,57,60,64,69},
                            new[]{48,55,59,64,67,72}, new[]{43,50,59,62,67,69} };
        int[] hook = { 2, 3, 4,-1, 5, 4, 3,-1, 2,-1, 4, 3, 5,-1, 4, 1 };
        var rng = new Random(87);
        for (int b = 0; b < 96; b++)
        {
            token.ThrowIfCancellationRequested();
            int[] chord = harmony[b/4 % 4];
            int t = b * Beat;
            double at=b*.5;
            bool full = b >= 8 && (b < 48 || b >= 56) && b < 92;
            if (b % 4 == 0 || (full && b % 4 == 2))
            {
                for (int k = 1; k < 5; k++) Tone(mix, t, chord[k], 1.65, 0.066, false);
                Tone(mix, t, chord[0]-12, 0.94, 0.32, true);
                if(b%4==0) song.Score[0].Add(new Analysis.Event { Time=at,Weight=1.2,Key=chord[0]-12,Sustain=.91,Accent=true });
            }
            for (int j = 0; j < 2; j++)
            {
                int h = hook[(2*b+j+(b/16 % 2)*4) % 16];
                if (b >= 92) h = b == 92 && j == 0 ? 2 : -1;
                if (h >= 0 && (j == 0 || full))
                {
                    Tone(mix,t+j*Beat/2,chord[h]+12,0.77,0.18,false);
                    var melody=new Analysis.Event { Time=at+j*.25, Weight=.76,Key=chord[h]+12 };
                    song.Score[1].Add(melody);
                    song.Score[0].Add(melody);
                }
                if (full && b % 8 == 7)
                {
                    Tone(mix,t+j*Beat/2+Beat/4,chord[3+j]+12,0.22,0.11,false);
                    var extra=new Analysis.Event { Time=at+j*.25+.125,Weight=.6,Key=chord[3+j]+12 };
                    song.Score[1].Add(extra);
                    song.Score[0].Add(extra);
                }
            }
            if (b >= 92) continue;
            bool snare = (b & 1) != 0;
            var drum=new Analysis.Event { Time=at, Weight=.96, Key=snare ? 38 : 36, Accent=true };
            song.Score[0].Add(drum);
            song.Score[2].Add(drum);
            if(full)
            {
                var hat=new Analysis.Event { Time=at+.25, Weight=.54,Key=46 };
                song.Score[0].Add(hat);
                song.Score[2].Add(hat);
            }
            for (int i = 0; i < 14500; i++)
            {
                double x = i / (double)Song.Rate;
                double sound = (!snare || (full && b >= 32)) ? 0.56 * Sin(53*x + 2.2*(1-Math.Exp(-57*x))) * Math.Exp(-15*x) : 0;
                if (snare) sound += (0.32*(rng.NextDouble()*2-1)+0.21*Sin(184*x))*Math.Exp(-22*x);
                mix[t+i] += (float)sound;
            }
            if (full)
                for (int i = 0; i < 4100; i++)
                    mix[t+Beat/2+i] += (float)((rng.NextDouble()-0.5)*0.34*Math.Exp(-i/1250.0));
        }
        // The synthesized lead is known exactly. Sustain only the exposed
        // phrase endings; its quieter decay underneath the next note is not a hold.
        var lead=song.Score[1];
        for(int i=0;i<lead.Count;i++)
        {
            double next=i+1<lead.Count ? lead[i+1].Time : Length/(double)Song.Rate;
            if(lead[i].Weight>.7 && next-lead[i].Time>=.5)
                lead[i].Sustain=Math.Min(.56,next-lead[i].Time);
        }
        for (int i = 0; i < Length; i++)
        {
            if (i % Song.Rate == 0) song.Audio.Add(new short[Song.Rate*2]);
            int pos = 2 * (i % Song.Rate);
            short[] chunk = song.Audio[i / Song.Rate];
            double v = mix[i] + (i >= 18000 ? mix[i-18000]*0.115 : 0);
            chunk[pos] = chunk[pos+1] = (short)(28000*v/(1+Math.Abs(v)*0.68));
        }
        song.Frames = Length;
        return song;
    }
}
