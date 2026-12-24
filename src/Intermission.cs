using System;
using System.Collections.Generic;

// Times are in song seconds. The playfield must be fully open before even
// the slowest setting brings the next note onto the screen (2.5625 s).
internal sealed class Intermission
{
    internal const double Minimum=10, Settle=.36, Fold=.92, Unfold=.92, Return=4, IntroLead=3;
    internal readonly double Start, Next, OpenAt, OpenDuration;
    internal bool Intro { get { return double.IsNegativeInfinity(Start); } }
    internal bool Outro { get { return double.IsPositiveInfinity(Next); } }
    internal Intermission(double start,double next,double travel=0)
    {
        Start=start; Next=next;
        OpenAt=next-(Intro?IntroLead:Return);
        // On very slow scroll the first note enters early. Shorten only the
        // reveal so the whole lane is ready before the note reaches the top.
        OpenDuration=Intro?Math.Min(Unfold,IntroLead-travel-.05):Unfold;
    }

    internal float Progress(double t)
    {
        double close=(t-Start-Settle)/Fold;
        double open=1-(t-OpenAt)/OpenDuration;
        return (float)Math.Max(0,Math.Min(1,Math.Min(close,open)));
    }
}

internal sealed partial class Run
{
    readonly List<Intermission> rests=new List<Intermission>();
    internal double LastEnd { get; private set; }

    void LocateRests(double travel)
    {
        bool intro=true;
        foreach(var n in Chart.Notes)
        {
            if(intro)
            {
                if(n.Time>=Intermission.IntroLead-Playback.Lead)
                    rests.Add(new Intermission(double.NegativeInfinity,n.Time,travel));
            }
            else if(n.Time-LastEnd>=Intermission.Minimum-.000001)
                rests.Add(new Intermission(LastEnd,n.Time));
            LastEnd=Math.Max(LastEnd,n.End);
            intro=false;
        }
        rests.Add(new Intermission(LastEnd,double.PositiveInfinity));
    }

    internal Intermission RestAt(double t)
    {
        int lo=0, hi=rests.Count;
        while(lo<hi)
        {
            int mid=(lo+hi)/2;
            if(rests[mid].Next<=t) lo=mid+1; else hi=mid;
        }
        return lo<rests.Count && t>=rests[lo].Start ? rests[lo] : null;
    }
}

internal sealed partial class Game
{
    static float Smooth(float u)
    {
        u=Math.Min(1,Math.Max(0,u));
        return u*u*(3-2*u);
    }

    void DrawPlayfield(float width,double t,Intermission rest)
    {
        float p=rest==null?0:rest.Progress(t);
        if(p<=0)
        {
            DrawLanes(640-width/2,126,width,570,t,false);
            return;
        }
        if(p<1) DrawDiamondTransition(width,t,1-p);
        if(rest.Outro || p<.75f) return;
        float show=Smooth((p-.75f)/.25f);
        double left=rest.Next-t;
        float radius=20+13*show;
        float y=616+14*(1-show);
        int color=left<=6?Gold:Canvas.Silver;
        view.Dot(640,y,radius+4,Ink,.92f*show);
        view.Ring(640,y,radius,3,Light,.15f*show);
        double from=Math.Max(0,rest.Start);
        float fraction=(float)Math.Min(1,left/(rest.Next-from));
        view.TimerArc(640,y,radius,3,fraction,color,show);
        view.Text(Math.Ceiling(left).ToString(),640,y-1,24,color,true,.5f,49,show);
        view.Text(rest.Intro?"До первой ноты":"До следующей ноты",640,y+54,16,Light,true,.5f,230,show);
    }
}

internal sealed partial class Canvas
{
    internal void TimerArc(float x,float y,float radius,float thickness,float fraction,int c,float opacity)
    {
        Tint(c,opacity);
        glBegin(8);
        for(int i=0;i<=64;i++)
        {
            double angle=fraction*i*Math.PI/32;
            float dx=(float)Math.Sin(angle),dy=-(float)Math.Cos(angle);
            glVertex2f(x+radius*dx,y+radius*dy);
            glVertex2f(x+(radius-thickness)*dx,y+(radius-thickness)*dy);
        }
        glEnd();
    }
}
