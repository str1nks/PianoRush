using System;
using System.Collections.Generic;

// Fit local pulse and phase from the actual attacks, including cached imports.
// The same clock drives chart placement, bar lines, lights and motor accents.
internal sealed class BeatGrid
{
    readonly List<double> beats=new List<double>();
    readonly List<bool> locked=new List<bool>();
    readonly double[] offbeats;
    internal double Offbeat(int index) { return offbeats[index]; }
    readonly double prior;
    internal double Period;
    struct Fit { internal double Step,Anchor; internal bool Valid; }

    Fit Estimate(List<Analysis.Event> hits,int left,int right,double at,double previous)
    {
        var best=new Fit { Step=previous, Anchor=at };
        if(right-left<5) return best;
        double total=0, maximum=0;
        double[] hist=new double[48];
        for(int i=left;i<right;i++) total+=hits[i].Weight;
        for(int ms=334;ms<=856;ms+=2)
        {
            double step=ms*.001;
            Array.Clear(hist,0,48);
            for(int i=left;i<right;i++)
            {
                double phase=(hits[i].Time-at)/step;
                int k=(int)((phase-Math.Floor(phase))*48+.5)%48;
                hist[k]+=hits[i].Weight;
            }
            double preference=1+.14*Math.Exp(-Math.Abs(step-previous)*28)+.09*Math.Exp(-Math.Abs(step-prior)*18);
            for(int k=0;k<48;k++)
            {
                double main=hist[k]+.86*(hist[(k+47)%48]+hist[(k+1)%48])+
                    .48*(hist[(k+46)%48]+hist[(k+2)%48]);
                int h=(k+24)%48;
                double straight=hist[h]+.8*(hist[(h+47)%48]+hist[(h+1)%48]);
                // Fit the beat before classifying swing. Rewarding triplets here
                // can reinterpret a straight sixteenth pattern at 4/3 tempo.
                double score=(main+.32*straight)*preference;
                if(score<=maximum) continue;
                maximum=score;
                best.Step=step;
                best.Anchor=at+k*step/48;
                best.Valid=main>=total*.205 && main>=1.15;
            }
        }
        if(!best.Valid) return new Fit { Step=previous,Anchor=at };
        // Weighted linear regression removes histogram rounding and accumulative drift.
        double w=0,x=0,y=0,xx=0,xy=0;
        for(int i=left;i<right;i++)
        {
            var e=hits[i];
            double n=Math.Round((e.Time-best.Anchor)/best.Step);
            double d=e.Time-best.Anchor-n*best.Step;
            double a=e.Weight*Math.Max(0,1-Math.Abs(d)/.045);
            w+=a; x+=a*n; y+=a*d; xx+=a*n*n; xy+=a*n*d;
        }
        if(w*xx-x*x>.01)
        {
            double slope=(w*xy-x*y)/(w*xx-x*x);
            best.Step+=slope;
            best.Anchor+=(y-slope*x)/w;
        }
        return best;
    }

    internal BeatGrid(Analysis music,System.Threading.CancellationToken token=default(System.Threading.CancellationToken))
    {
        prior=music.Beat>0 ? music.Beat : .5;
        var hits=new List<Analysis.Event>();
        double end=music.Duration;
        foreach(var track in music.Tracks)
            foreach(var e in track) end=Math.Max(end,e.Time+e.Sustain);
        foreach(var e in music.Events)
            hits.Add(new Analysis.Event { Time=e.Time,Weight=Math.Max(.05,e.Weight) });
        foreach(var e in music.Tracks[2])
            hits.Add(new Analysis.Event { Time=e.Time,Weight=e.Weight*(e.Key==36 || e.Key==38 ? 2 : 1.1) });
        hits.Sort((a,b)=>a.Time.CompareTo(b.Time));
        int left=0,right=0;
        double next=music.Phase, step=prior;
        var periods=new List<double>();
        for(double at=0;at<end+5;at+=2)
        {
            token.ThrowIfCancellationRequested();
            while(left<hits.Count && hits[left].Time<at-4) left++;
            while(right<hits.Count && hits[right].Time<at+6) right++;
            Fit f=Estimate(hits,left,right,at,step);
            step=f.Step;
            if(f.Valid) periods.Add(step);
            if(at==0)
            {
                if(f.Valid) next=f.Anchor;
                next-=Math.Round(next/step)*step;
                next-=step;
            }
            while(next<at+2)
            {
                if(f.Valid)
                {
                    double target=f.Anchor+Math.Round((next-f.Anchor)/step)*step;
                    double correction=Math.Min(step*.17,Math.Max(-step*.17,target-next));
                    next+=correction;
                }
                beats.Add(next);
                locked.Add(f.Valid);
                next+=step;
            }
        }
        periods.Sort();
        Period=periods.Count==0?prior:periods[periods.Count/2];
        offbeats=FindOffbeats(hits);
    }

    // One vote per beat: the same hit can occur in both mix and drums.
    double[] FindOffbeats(List<Analysis.Event> hits)
    {
        double[] positions=new double[Count], weights=new double[Count], result=new double[Count];
        foreach(var hit in hits)
        {
            int i=Index(hit.Time);
            if(!locked[i]) continue;
            double pos=(hit.Time-beats[i])/(beats[i+1]-beats[i]);
            if(pos<.425 || pos>.715 || hit.Weight<=weights[i]) continue;
            weights[i]=hit.Weight;
            positions[i]=pos;
        }
        for(int i=0;i<Count;i++)
        {
            result[i]=.5;
            double sum=0;
            int votes=0, straight=0;
            int first=Math.Max(0,i-4), last=Math.Min(i+4,Count-1);
            for(int j=first;j<=last;j++)
            {
                if(positions[j]==0) continue;
                if(positions[j]<.565) straight++;
                else { votes++; sum+=positions[j]; }
            }
            if(votes<3 || votes<=straight) continue;
            double center=sum/votes;
            double spread=0;
            for(int j=first;j<=last;j++)
                if(positions[j]>=.565) spread+=Math.Abs(positions[j]-center);
            if(spread/votes<.042) result[i]=Math.Abs(center-2.0/3)<.016 ? 2.0/3 : center;
        }
        return result;
    }

    internal int Index(double t)
    {
        int i=beats.BinarySearch(t);
        return Math.Max(0,Math.Min(beats.Count-2,i<0 ? ~i-1 : i));
    }
    internal double At(int i) { return beats[i]; }
    internal int Count { get { return beats.Count; } }
    internal bool Locked(int i) { return locked[i]; }
    internal double Position(double t)
    {
        int i=Index(t);
        return i-1+(t-beats[i])/(beats[i+1]-beats[i]);
    }
}
