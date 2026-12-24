using System;

internal sealed partial class Game
{
    void DrawReceptor(Highway road,int lane,double t,bool preview)
    {
        int b=chart.Buttons[lane], side=lane<chart.Split?0:1;
        int color=handLight[side];
        float step=road.Step, offset=(lane+.5f)*step-road.Width*.5f;
        float x=road.Center+offset, y=road.Hit;
        if(preview)
        {
            view.Gem(x,y,step*.83f,11,side,true);
            BindingIcon(b,x,y+41,10,color);
            if(pad.Connection=="") view.Text(keys[b].ToString(),x,y+68,14,Muted,true,.5f,56);
            return;
        }

        var signal=run.Signals[b];
        var hold=run.Active[b];
        if(hold!=null) Tail(road,hold,t,true);
        float age=(float)Math.Max(0,t-signal.JudgedAt);
        bool miss=signal.Grade<0;
        int accent=miss ? 0xff7869 : hold!=null || signal.HoldEnd ? Gold :
                   signal.Silver ? Canvas.Silver : color;
        float strength=signal.HoldEnd ? .76f : signal.Grade==1 ? .57f : signal.Grade==2 ? .80f : 1;
        float decay=Math.Max(0,1-age/(miss?.13f:.19f));
        float energy=decay*strength;
        float column=Math.Max(hold!=null?.38f:0,energy*(miss?.26f:.72f));
        if(column>0)
        {
            float height=miss?55:94+64*(1-decay);
            road.Band(view,offset-step*.47f,offset+step*.47f,y-height,y,accent,0,column);
        }

        // Keep the contact line at the true beat position even during impact.
        float kick=miss ? 0 : strength*Math.Max(0,1-age/.095f);
        float w=step*(.83f+.09f*kick), h=15-5*kick;
        view.Gem(x,y,w,h,side,true);
        if(hold!=null || energy>0)
        {
            view.Box(x-w/2,y-h/2,w,h,4,accent,hold!=null?1:Math.Min(1,energy*1.65f));
            if(!miss)
            {
                view.Glow(x,y,step*1.65f,83,accent,energy);
                view.Box(x-w/2+3,y-h/2+2,w-6,h-4,3,0xffffff,Math.Min(1,kick*1.7f));
                if(energy>0) Strike(x,y,step,accent,decay,strength,signal.HoldEnd);
            }
        }

        // All presses depress a key, even when the player was off beat.
        bool down=(((watching?replayHeld:padHeld|keysHeld))&(1<<b))!=0 || hold!=null;
        float push=signal.KeyDepth(t,down);
        float keyY=y+53+5*push;
        int ink=hold!=null ? Gold : miss && energy>0 ? accent : color;
        float keyW=step*.60f;
        view.Box(x-keyW/2,y+36,keyW,45,11,0x080f12);
        view.Box(x-keyW/2,keyY-21,keyW,42,11,ink,.33f+.67f*push);
        view.Box(x-keyW/2+1.5f,keyY-19.5f,keyW-3,39,10,0x192527,1-push);
        BindingIcon(b,x,keyY,13-push,push>.45f?0x112023:color);
        if(hold!=null)
        {
            float progress=(float)Math.Max(0,Math.Min(1,(t-hold.Time)/(hold.End-hold.Time)));
            view.Box(x-step*.395f,y+14,step*.79f,4,2,Gold,.25f);
            view.Box(x-step*.395f,y+14,step*.79f*progress,4,2,Gold);
        }
        if(pad.Connection=="") view.Text(keys[b].ToString(),x,y+95,15,Muted,true,.5f,68);
    }

    void Strike(float x,float y,float step,int color,float decay,float strength,bool holdEnd)
    {
        // Fast launch, then a soft stop. Clip the burst to this lane so
        // simultaneous hits stay distinct and the next note stays readable.
        float travel=1-decay*decay;
        float alpha=decay*strength;
        view.ImpactRing(x,y,step*(.32f+.17f*travel),7+travel*19,2+decay,color,alpha*Math.Min(1,travel*3));
        for(int j=-2;j<=2;j++)
        {
            float spread=j*.5f;
            float lift=holdEnd ? 25 : 53-18*Math.Abs(spread);
            float px=x+step*spread*(.21f+.20f*travel);
            float py=y-9-lift*travel*strength;
            float length=decay*(holdEnd?9:15);
            view.Line(px,py,px+length*spread*.46f,py-length,1.8f+decay,
                      j%2==0?Light:color,Math.Min(1,alpha*1.4f));
        }
    }
}

internal sealed partial class Canvas
{
    internal void ImpactRing(float x,float y,float rx,float ry,float width,int color,float opacity)
    {
        Tint(color,opacity);
        glBegin(8);
        for(int i=0;i<arcX.Length;i++)
        {
            glVertex2f(x+rx*arcX[i],y+ry*arcY[i]);
            glVertex2f(x+(rx-width)*arcX[i],y+(ry-width)*arcY[i]);
        }
        glEnd();
    }
}
