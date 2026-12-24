using System;
using System.Collections.Generic;
using System.Threading;

internal sealed class Analysis
{
    internal sealed class Event
    {
        internal double Time, Weight, Sustain;
        internal int Voice, Key;
        internal bool Accent;
    }

    const int N = 1024, Hop = 192, Hz = 125;
    internal double Beat, Phase;
    internal double Duration;
    BeatGrid grid;
    internal void BuildGrid(CancellationToken token) { grid=new BeatGrid(this,token); }
    internal BeatGrid Grid { get { return grid ?? (grid=new BeatGrid(this)); } }
    internal int Bpm { get { return (int)Math.Round(60 / Grid.Period); } }
    internal static List<Event>[] NewParts()
    {
        return new[] {new List<Event>(),new List<Event>(),new List<Event>(),new List<Event>()};
    }
    internal List<Event>[] Tracks=NewParts();
    internal List<Event> Events { get { return Tracks[0]; } }
    internal string Failure;
    internal void SetParts(List<Event>[] parts)
    {
        foreach(var list in parts) list.Sort((a,b)=>{
            int order=b.Weight.CompareTo(a.Weight);
            return order!=0 ? order : a.Time.CompareTo(b.Time);
        });
        Tracks=parts;
        grid=null;
    }

    sealed class Spectrum
    {
        readonly float[] re = new float[N], im = new float[N], window = new float[N];
        readonly float[] sin = new float[N/2], cos = new float[N/2], prev = new float[N/2];
        readonly int[] reversal = new int[N], band = new int[N/2];
        readonly float[] novelty = new float[6];

        internal Spectrum()
        {
            for (int j = 0; j < N; j++)
            {
                double angle = 2*Math.PI*j/N;
                window[j] = (float)(0.5-0.5*Math.Cos(angle));
                reversal[j] = (reversal[j>>1] >> 1) | ((j & 1)*(N/2));
                if (j >= N/2) continue;
                sin[j] = (float)-Math.Sin(angle);
                cos[j] = (float)Math.Cos(angle);
                band[j] = j < 6 ? 0 : j < 14 ? 1 : j < 36 ? 2 : j < 87 ? 3 : j < 200 ? 4 : 5;
            }
        }

        // Half-wave rectified spectral flux, compressed separately in six frequency ranges.
        internal float Flux(float[] samples, out int voice)
        {
            for (int j = 0; j < N; j++) re[reversal[j]] = samples[j]*window[j];
            Array.Clear(im,0,N);
            for (int size = 2; size <= N; size <<= 1)
            {
                int half = size/2, step = N/size;
                for (int j = 0; j < N; j += size)
                {
                    for (int a = j, k = 0; a < j+half; a++, k += step)
                    {
                        int b = a+half;
                        float x = re[b]*cos[k] - im[b]*sin[k], y = re[b]*sin[k] + im[b]*cos[k];
                        re[b] = re[a]-x; im[b] = im[a]-y;
                        re[a] += x; im[a] += y;
                    }
                }
            }
            Array.Clear(novelty,0,6);
            float energy=0;
            for (int j = 1; j < N/2; j++)
            {
                float power = re[j]*re[j]+im[j]*im[j];
                float mag = (float)Math.Sqrt(power);
                // Square-root compression keeps softer percussion audible in the detector.
                float diff = mag - prev[j];
                float compressed=1/(float)Math.Sqrt(.04f+mag);
                if (diff > 0) novelty[band[j]] += diff*compressed;
                energy+=mag*compressed;
                prev[j] = mag;
            }
            float total = 0, best = 0;
            voice = 0;
            for (int i = 0; i < 6; i++)
            {
                float value = novelty[i] / (1 + 0.44f*i + 0.12f*i*i);
                if (value > best) { best = value; voice = i; }
                total += value;
            }
            // A stable tone still produces tiny numerical peaks. Do not rank
            // those as beats solely because its local noise floor is very low.
            return total>.008f*energy ? total : 0;
        }
    }

    internal static Analysis Scan(Song song, CancellationToken token, Action<string> status)
    {
        Analysis analysis = new Analysis { Duration=song.Duration };
        int n = (int)((song.Frames + 2*Hop-1)/(2*Hop));
        float[] flux = new float[n], rms = new float[n], buffer = new float[N];
        int[] voices = new int[n];
        Spectrum fft = new Spectrum();
        float loud = 0;
        song.Mono(0, buffer, N/2, N/2);
        for (int i = 0; i < n; i++)
        {
            if ((i & 255) == 0)
            {
                token.ThrowIfCancellationRequested();
                status("Определение темпа");
            }
            flux[i] = fft.Flux(buffer, out voices[i]);
            float power = 0;
            for (int j = N/2; j < N/2+Hop; j++) power += buffer[j]*buffer[j];
            rms[i] = (float)Math.Sqrt(power / Hop);
            loud = Math.Max(loud, rms[i]);
            Array.Copy(buffer, Hop, buffer, 0, N-Hop);
            song.Mono((long)i*Hop*2+N, buffer, N-Hop, Hop);
        }
        if (loud < 0.00005) throw new InvalidOperationException("В файле не слышно музыки");
        status("Подбор нот");
        analysis.Pick(flux, rms, loud, voices, token);
        return analysis;
    }

    void Pick(float[] flux, float[] rms, float loud, int[] voices, CancellationToken token)
    {
        int n = flux.Length;
        var rhythm = new float[n];
        var strength = new float[n];
        float quiet = loud * 0.003f;
        double[] sum = new double[n+1];
        for (int i = 0; i < n; i++) sum[i+1] = sum[i]+flux[i];
        var peaks = new List<int>();
        for (int i = 0; i < n; i++)
        {
            int left = Math.Max(0, i-22), right = Math.Min(n, i+23);
            double mean = (sum[right]-sum[left])/(right-left);
            double above = Math.Max(0, flux[i]-mean*1.25);
            rhythm[i] = (float)Math.Sqrt(above);
            if (above <= 0 || (i > 0 && flux[i] <= flux[i-1]) || (i+1 < n && flux[i] < flux[i+1])) continue;
            float local = 0, top = 0;
            for (int j = Math.Max(0,i-3); j <= Math.Min(n-1,i+4); j++) local = Math.Max(local, rms[j]);
            if (local < quiet) continue;
            for (int j = Math.Max(0,i-62); j <= Math.Min(n-1,i+62); j++) top = Math.Max(top,flux[j]);
            double s = 0.62*above/(top+0.001) + 0.38*Math.Min(1, above/(mean*4+0.01));
            if (s < 0.085) continue;
            strength[i] = (float)s;
            peaks.Add(i);
        }
        FindPulse(rhythm,token);
        foreach (int i in peaks)
        {
            double t = (i+0.70)/Hz;
            // Keep the measured onset. The beat estimate affects priority, not the timestamp.
            double phase = (t-Phase)/Beat;
            double beatError = Math.Abs(phase-Math.Round(phase));
            double halfError = Math.Abs(phase*2-Math.Round(phase*2));
            double bonus = 0.32*Math.Max(0,1-beatError*8)+0.13*Math.Max(0,1-halfError*6);
            if (strength[i] < 0.14 && bonus < 0.04) continue;
            int k = i;
            // Refine sharp attacks using the leading edge of the energy rise.
            float rise = 0;
            for (int j = Math.Max(i-2,0); j < Math.Min(n,i+4); j++)
            {
                float e = rms[j] - (j == 0 ? 0 : rms[j-1]);
                if (e > rise && e > rms[j]*0.26) { rise = e; k = j; }
            }
            if (rise > 0) t = (k+0.4)/Hz;
            t = Math.Min(t,(n-1.0)/Hz);
            // A hard cut also creates broadband flux. Reject it if the signal ends
            // at the candidate and no new sound appeared in the analysis window.
            if (rise == 0 && (k+1>=n || (rms[k+1]<=quiet && (k+2>=n || rms[k+2]<=quiet)))) continue;
            Events.Add(new Event { Time=t, Weight=strength[i]+bonus, Voice=voices[i],
                                   Accent=strength[i] > 0.53 && (beatError < 0.16 || strength[i] > 0.77) });
        }
        Events.Sort(delegate(Event a, Event b) {
            int cmp = b.Weight.CompareTo(a.Weight);
            return cmp != 0 ? cmp : a.Time.CompareTo(b.Time);
        });
    }

    void FindPulse(float[] rhythm, CancellationToken token)
    {
        int n = rhythm.Length;
        double[] cor = new double[231];
        for (int lag = 36; lag < cor.Length && lag < n; lag++)
        {
            token.ThrowIfCancellationRequested();
            double value = 0;
            for (int i = lag; i < n; i++) value += rhythm[i]*rhythm[i-lag];
            cor[lag] = value / (n-lag*0.5);
        }
        double best = 0, period = Hz*0.5;
        for (int lag = 41; lag <= 110; lag++)
        {
            double score = (cor[lag] + 0.35*(cor[lag-1]+cor[lag+1]) + 0.42*cor[lag*2]
                           + 0.18*(cor[lag*2-1] + cor[lag*2+1])) * (1-0.17*Math.Abs(lag-62)/48.0);
            if (score <= best) continue;
            best = score;
            double denom = 2*(2*cor[lag]-cor[lag-1]-cor[lag+1]);
            period = lag + (denom > 0 ? Math.Max(-0.5,Math.Min(0.5,(cor[lag+1]-cor[lag-1])/denom)) : 0);
        }
        // Refine tempo over longer distances, so rounding a lag to 8 ms doesn't accumulate.
        int bpm10 = (int)Math.Round(600.0*Hz/period);
        double max = -1;
        double[] hist = new double[64];
        for (int trial = bpm10-22; trial <= bpm10+22; trial++)
        {
            Array.Clear(hist,0,hist.Length);
            for (int j = 0; j < n; j++)
            {
                if (rhythm[j] == 0) continue;
                int bin = (int)((j+0.70)*trial*64/(600*Hz)) & 63;
                hist[bin] += rhythm[j];
            }
            for (int k = 0; k < 64; k++)
            {
                double score = hist[k]+0.82*(hist[(k+1)&63]+hist[(k+63)&63])
                          +0.48*(hist[(k+2)&63]+hist[(k+62)&63])+0.13*hist[(k+32)&63];
                if (score > max)
                {
                    max = score;
                    Beat = 600.0 / trial;
                    Phase = Beat*(k+0.5)/64;
                }
            }
        }
        if (best == 0) { Beat = 0.5; Phase = 0; }
    }
}
