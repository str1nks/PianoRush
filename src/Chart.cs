using System;
using System.Collections.Generic;

internal sealed class Note
{
    internal readonly double Time, End;
    internal readonly int Button;
    internal byte Strength;
    internal int Phrase;
    internal bool Long { get { return End>Time; } }
    internal Note(double time, int button, double length=0) { Time = time; End=time+length; Button = button; }
}

internal sealed partial class Chart
{
    // Physical button IDs remain stable across layouts, including the keyboard fallback.
    internal static readonly int[][] Maps = {
        new[] {0,2,3,5}, new[] {0,2,3,4,5}, new[] {0,1,2,3,4,5}
    };
    internal static readonly int[][] Near = {
        new[] {0,1,3,4}, new[] {0,1,3,4,5}, Maps[2]
    };
    internal readonly int[] Buttons;
    internal readonly List<Note> Notes = new List<Note>();
    internal readonly double Travel, Window;
    internal readonly int Difficulty, Split;
    internal readonly double Recovery;
    internal readonly Part Track;
    internal readonly BeatGrid Grid;
    sealed class Candidate
    {
        internal Analysis.Event Hit;
        internal double Priority;
        internal int Division;
    }

    internal Chart(Analysis music, int lanes, int level, bool adjacent=false, Part part=Part.Rhythm, List<Note> saved=null)
    {
        Track=part;
        Grid=music.Grid;
        Buttons = (adjacent ? Near : Maps)[lanes-4];
        Difficulty = level;
        Split = lanes==6 ? 3 : 2;
        Recovery = new[] {.35,.263,.218,.175,.146}[level];
        Travel = new[] {2.05,1.67,1.45,1.29,1.14}[level];
        Window = new[] {.17,.15,.13,.115,.098}[level];
        if(saved!=null) { UseSavedNotes(saved); return; }
        var candidates=new List<Candidate>();
        AddCandidates(candidates,music.Tracks[(int)part],false,music.Duration);
        if(part==Part.Rhythm) AddCandidates(candidates,music.Tracks[2],true,music.Duration);
        candidates.Sort((a,b)=>{
            int order=b.Priority.CompareTo(a.Priority);
            return order!=0 ? order : a.Hit.Time.CompareTo(b.Hit.Time);
        });
        var chosen=new List<Analysis.Event>();
        double[] buckets=new double[(int)(Grid.At(Grid.Count-1)*20)+4];
        for(int pass=0;pass<=level;pass++)
        foreach(var c in candidates)
        {
            var e=c.Hit;
            int k=Grid.Index(e.Time);
            double beat=Grid.At(k+1)-Grid.At(k);
            double gap=pass==0 ? Math.Min(.70,Math.Max(.39,beat*1.12)) :
                pass==1 ? Math.Max(.19,.45*beat) : pass==2 ? Math.Max(.152,.31*beat) :
                pass==3 ? Math.Max(.112,.22*beat) : .084;
            if(c.Division>pass) gap=Math.Max(gap,pass<2 ? .72 : .38);
            bool taken=false;
            for(int j=Math.Max(0,(int)((e.Time-gap)*20));j<=Math.Min(buckets.Length-1,(int)((e.Time+gap)*20));j++)
                if(buckets[j]!=0 && Math.Abs(buckets[j]-1-e.Time)<gap) { taken=true; break; }
            if(taken) continue;
            chosen.Add(e);
            buckets[(int)(e.Time*20)]=1+e.Time;
        }
        chosen.Sort((a,b) => a.Time.CompareTo(b.Time));
        Arrange(chosen);
        MarkPhrases();
    }

    internal void UseSavedNotes(List<Note> notes)
    {
        Notes.Clear();
        Phrases.Clear();
        foreach(var n in notes) Notes.Add(new Note(n.Time,n.Button,n.End-n.Time){Strength=n.Strength});
        MarkPhrases();
    }

    void AddCandidates(List<Candidate> list,List<Analysis.Event> source,bool drumLayer,double duration)
    {
        bool pitched=Track==Part.Melody || Track==Part.Vocals;
        foreach(var e in source)
        {
            int k=Grid.Index(e.Time);
            double step=Grid.At(k+1)-Grid.At(k);
            double t=e.Time;
            int division=1;
            if(Grid.Locked(k))
            {
                division=4;
                double offbeat=Grid.Offbeat(k);
                for(int d=1;d<=4;d*=2)
                {
                    double unit=step/d;
                    double n=Math.Round((t-Grid.At(k))/unit);
                    double snapped=Grid.At(k)+n*unit;
                    if(d==2) snapped=Grid.At(k)+step*offbeat;
                    if(d==4 && offbeat>.62) snapped=Grid.At(k)+step/3;
                    double limit=Math.Min(unit*.27,pitched ? .026 : d==1 ? .052 : .036);
                    if(Math.Abs(snapped-t)>limit) continue;
                    // Keep the measured release, including a real vocal or guitar tail.
                    t=Math.Max(0,snapped);
                    if(Math.Abs(t-e.Time)<.001 || duration>0 && t>=duration) t=e.Time;
                    division=d==1 ? 0 : d==2 ? 2 : 3;
                    break;
                }
            }
            if(pitched) division=Math.Min(division,2);
            if(division==2 && (e.Weight>=.95 || e.Sustain>.35 || (k&1)==0)) division=1;
            double priority=e.Weight+(e.Sustain>=.35 ? .36 : 0)+(drumLayer ? .22 : 0);
            if(!pitched) priority+=division==0 ? 1.6 : division<=2 ? .68 : 0;
            if(e.Weight<.18) division=4;
            var hit=new Analysis.Event { Time=t, Weight=e.Weight, Key=e.Key, Accent=e.Accent,
                Sustain=e.Sustain>0 ? Math.Max(0,e.Time+e.Sustain-t) : 0 };
            list.Add(new Candidate { Hit=hit,Priority=priority,Division=division });
        }
    }

    // Compute once per chart, never on the input thread. Rank accents within
    // this part so even quiet mixes have a useful range of motor strengths.
    byte[] Dynamics(List<Analysis.Event> events)
    {
        double[] salience=new double[events.Count];
        int previousKey=0;
        for(int i=0;i<events.Count;i++)
        {
            var e=events[i];
            double beat=Grid.Position(e.Time);
            double distance=Math.Abs(beat-Math.Round(beat))*Grid.Period;
            int position=(int)Math.Round(beat)&3;
            double pulse=distance<.05 ? (position==0 ? .25 : position==3 ? .16 : .1) : 0;
            double emphasis=0;
            if(Track==Part.Drums || (Track==Part.Rhythm && e.Accent && e.Key<=46))
                emphasis=e.Key==36 ? .22 : e.Key==38 ? .08 : -.12;
            else if(e.Key>0)
            {
                if(previousKey>0) emphasis=.018*Math.Min(10,Math.Abs(e.Key-previousKey));
                previousKey=e.Key;
            }
            salience[i]=Math.Min(1.3,e.Weight)+pulse+emphasis+(e.Accent ? .18 : 0)+Math.Min(.2,e.Sustain*.25);
        }
        var sorted=(double[])salience.Clone();
        Array.Sort(sorted);
        var rank=new Dictionary<double,double>();
        for(int i=0;i<sorted.Length;)
        {
            int end=i+1;
            while(end<sorted.Length && sorted[end]==sorted[i]) end++;
            rank[sorted[i]]=(i+end)*.5/sorted.Length;
            i=end;
        }
        var result=new byte[events.Count];
        for(int i=0;i<events.Count;i++)
        {
            double power=.72*rank[salience[i]]+.28*Math.Min(1,salience[i]/1.4);
            if(power>=.38 && salience[i]>.18)
                result[i]=(byte)(34+190*(power-.38));
        }
        return result;
    }

    // Reserve each thumb until a hold ends and it has time to move.
    void Arrange(List<Analysis.Event> chosen)
    {
        byte[] strength=Dynamics(chosen);
        var pitches=chosen.FindAll(e=>e.Key>0).ConvertAll(e=>e.Key);
        pitches.Sort();
        int low=pitches.Count==0 ? 0 : pitches[pitches.Count/10];
        int high=pitches.Count==0 ? 0 : pitches[pitches.Count*9/10];
        double[] free={-10,-10}, lastEnd={-10,-10};
        int[] index={0,0}, direction={1,1}, repeats={0,0};
        int previous=1;
        double nextHold=0, nextPair=2;
        for(int i=0;i<chosen.Count;i++)
        {
            var e=chosen[i];
            double t=e.Time;
            int desired=-1;
            if((Track==Part.Melody || Track==Part.Vocals) && high>low && e.Key>0)
                desired=Math.Max(0,Math.Min(Buttons.Length-1,(int)Math.Round((e.Key-low)*(Buttons.Length-1.0)/(high-low))));
            if(Track==Part.Drums)
                desired=e.Key==36 ? 0 : e.Key==38 ? Split : e.Key==42 ? Split-1 : Buttons.Length-1;
            int hand=desired<0 ? 1-previous : desired<Split ? 0 : 1;
            if(t<free[hand]) hand=1-hand;
            if(t<free[hand]) continue;
            bool available=t>=free[1-hand];
            double length=0;
            if(Track!=Part.Drums && t>=nextHold && e.Sustain>=.35)
            {
                // A hold ends at the measured pitch release. Never round it to a
                // beat subdivision or shorten it just because the difficulty changed.
                length=e.Sustain;
                nextHold=t+length;
            }
            // While one thumb is holding, favour the next strong beat over
            // an immediately preceding off-beat that the free thumb can't play too.
            if(!available && length==0 && i+1<chosen.Count && chosen[i+1].Time<free[1-hand] &&
               chosen[i+1].Time-t<Recovery && chosen[i+1].Weight>e.Weight+.13) continue;
            bool pair=(Track==Part.Rhythm || Difficulty==4 && Track==Part.Drums) && Difficulty>=2 &&
                length==0 && available && (e.Accent || Difficulty>=3 && e.Weight>=.68 || Difficulty==4 && e.Weight>=.52) && t>=nextPair &&
                (i+1==chosen.Count || chosen[i+1].Time-t>=Recovery);
            if(pair) nextPair=t+(Difficulty==2 ? 3.0 : Difficulty==3 ? 1.85 : .72);

            for(int j=0;j<(pair?2:1);j++)
            {
                int side=hand^j;
                int count=side==0 ? Split : Buttons.Length-Split;
                int first=side==0 ? 0 : Split;
                // Walk adjacent buttons, returning via the middle on a three-button side.
                // For close repeated strikes keep the thumb in place.
                if(desired>=first && desired<first+count)
                {
                    int move=desired-first-index[side];
                    if(t-lastEnd[side]<.45 && Math.Abs(move)>1) move=Math.Sign(move);
                    index[side]+=move;
                    if(move!=0) repeats[side]=0;
                }
                else if(lastEnd[side]>=0 && (t-lastEnd[side]>=(Difficulty>=3 ? .28 : count==2 ? .445 : .34) || repeats[side]>=(Difficulty>=3 ? 1 : 2)))
                {
                    if(index[side]+direction[side]>=count || index[side]+direction[side]<0)
                        direction[side]*=-1;
                    index[side]+=direction[side];
                    repeats[side]=0;
                }
                repeats[side]++;
                int b=Buttons[first+index[side]];
                Notes.Add(new Note(t,b,length) { Strength=strength[i] });
                lastEnd[side]=t+length;
                free[side]=lastEnd[side]+Recovery;
            }
            previous=hand;
        }
    }
}

internal sealed partial class Run
{
    internal readonly Chart Chart;
    internal readonly TimingAdvice Timing;
    internal readonly bool[] Done;
    internal readonly Note[] Active=new Note[6];
    readonly double[] errorAtHead=new double[6];
    readonly double[] missedAt={-10,-10,-10,-10,-10,-10};
    internal int First, Perfect, Good, Ok, Miss, Extra, Combo, Best, Score, Held, Broken;
    internal byte HitStrength;
    internal Action OnHit;
    internal Action<Note,bool> Contact;
    internal Tape Recording;
    double lastSoundAt=double.NegativeInfinity;
    internal string Verdict = "";
    internal int Grade;
    internal double LastChange = -10, Delta;
    // A quick tap can be pressed and released between frames. Keep the input
    // edge separate from judgement (a missed note has no input edge at all).
    internal struct LaneSignal
    {
        internal double PressedAt, ReleasedAt, JudgedAt;
        internal int Grade;
        internal bool Silver, HoldEnd;

        internal float KeyDepth(double t,bool down)
        {
            if(down) return 1;
            double up=Math.Max(PressedAt+.060,ReleasedAt);
            float remaining=(float)Math.Min(1,Math.Max(0,1-(t-up)/.072));
            return remaining*remaining;
        }
    }
    internal readonly LaneSignal[] Signals = new LaneSignal[6];
    internal double Accuracy {
        get { return (Perfect*100.0+Good*75+Ok*45)/Math.Max(1,Perfect+Good+Ok+Miss+Extra); }
    }

    internal Run(Chart chart,double scrollSpeed=1)
    {
        Chart=chart;
        LocateRests(chart.Travel/scrollSpeed);
        for(int b=0;b<Signals.Length;b++)
            Signals[b].PressedAt=Signals[b].ReleasedAt=Signals[b].JudgedAt=double.NegativeInfinity;
        Timing=new TimingAdvice(chart.Notes.Count);
        Done=new bool[chart.Notes.Count];
    }

    void Feedback(int b,double now,int grade,string verdict)
    {
        Grade=grade;
        Signals[b].Grade=grade;
        Signals[b].HoldEnd=false;
        Signals[b].JudgedAt=LastChange=now;
        Verdict=verdict;
    }

    void Finish(Note note,double now,double delta,bool sustain)
    {
        int b=note.Button;
        double best=Math.Abs(delta);
        Delta=delta;
        if(best<=Chart.Window*.33) { Perfect++; Feedback(b,now,3,"ИДЕАЛЬНО"); }
        else if(best<=Chart.Window*.67) { Good++; Feedback(b,now,2,"ОТЛИЧНО"); }
        else { Ok++; Feedback(b,now,1,delta<0 ? "РАНО" : "ПОЗДНО"); }
        if(sustain)
        {
            Held++;
            if(Contact!=null) Contact(note,true);
            Signals[b].HoldEnd=true;
            Verdict="УДЕРЖАНО";
            Active[b]=null;
        }
        Best=Math.Max(Best,++Combo);
        LastBase=(Grade==3 ? 5 : Grade==2 ? 3 : 1)+(sustain ? 2 : 0);
        LastMultiplier=Multiplier;
        LastPoints=LastBase*LastMultiplier;
        Score+=LastPoints;
        if(Boosting) MasterPoints+=LastPoints/2;
        Collect(note,now);
    }

    internal void Release(int b,double now)
    {
        if(Recording!=null) Recording.Add(6+b,now);
        if(Signals[b].PressedAt>Signals[b].ReleasedAt) Signals[b].ReleasedAt=now;
        var note=Active[b];
        if(note==null) return;
        Advance(now);
        // A little release tolerance is allowed. Holding past the cap is always safe.
        if(now>=note.End-Chart.Window*.65) Finish(note,now,errorAtHead[b],true);
        else
        {
            Active[b]=null;
            BreakCombo(now,note); Miss++; Broken++;
            Feedback(b,now,-1,"ОТПУЩЕНО");
        }
    }

    internal void Expire(double now)
    {
        Advance(now);
        for(int b=0;b<6;b++)
            if(Active[b]!=null && Active[b].End<=now) Finish(Active[b],now,errorAtHead[b],true);
        while(First<Done.Length)
        {
            Note note=Chart.Notes[First];
            if(!Done[First])
            {
                if(note.Time+Chart.Window>=now) break;
                Miss++; BreakCombo(now,note); Done[First]=true;
                missedAt[note.Button]=note.Time+Chart.Window;
                Feedback(note.Button,now,-1,"ПРОПУСК");
            }
            First++;
        }
    }

    // A diagonal can set two D-pad bits in one HID report. Judge one edge per hand.
    internal int Resolve(int mask,double now)
    {
        int fallback=-1;
        foreach(int b in Chart.Buttons)
            if((mask & (1<<b))!=0) { fallback=b; break; }
        if(fallback<0) return -1;
        int first=(fallback/3)*3;
        for(int b=first;b<first+3;b++) if(Active[b]!=null) return -1;
        for(int i=First;i<Done.Length;i++)
        {
            Note note=Chart.Notes[i];
            if(note.Time>now+Chart.Window) break;
            if(!Done[i] && (mask & (1<<note.Button))!=0 && note.Time>=now-Chart.Window) return note.Button;
        }
        return fallback;
    }

    internal bool Press(int button,double now,bool measure=true)
    {
        if(Recording!=null) Recording.Add(button,now);
        Expire(now);
        Signals[button].PressedAt=now;
        if(Active[button]!=null) return false;
        int target=-1;
        double best=Chart.Window+.000001;
        for(int i=First;i<Done.Length;i++)
        {
            Note note=Chart.Notes[i];
            if(note.Time>now+Chart.Window) break;
            if(Done[i] || note.Button!=button) continue;
            double error=Math.Abs(now-note.Time);
            if(error<best) { best=error; target=i; }
        }
        if(target<0)
        {
            if(now < -Chart.Window || First==Done.Length) return false;
            var rest=RestAt(now);
            if(rest!=null && rest.Progress(now)>0) return false;
            // A slightly late press can arrive after Expire already charged
            // a miss for this note. Do not penalize the same slip twice.
            if(now>=missedAt[button] && now-missedAt[button]<=.045)
            {
                missedAt[button]=-10;
                return false;
            }
            Extra++; BreakCombo(now,null);
            Feedback(button,now,-1,"МИМО");
            return false;
        }
        Done[target]=true;
        var hit=Chart.Notes[target];
        if(Contact!=null) Contact(hit,false);
        // The two hands of a chord share a chart timestamp even when their
        // physical edges arrive on different frames. Only sound the attack.
        if(hit.Time!=lastSoundAt && OnHit!=null)
        {
            lastSoundAt=hit.Time;
            OnHit();
        }
        Signals[button].Silver=Special(hit);
        if(measure) Timing.Record(hit.Time,now);
        HitStrength=hit.Strength;
        if(hit.Long)
        {
            Active[button]=hit;
            errorAtHead[button]=now-hit.Time;
            Feedback(button,now,0,"ДЕРЖИ");
        }
        else Finish(hit,now,now-hit.Time,false);
        return true;
    }
}
