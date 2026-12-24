using System;

internal sealed partial class Game
{
    static readonly int[] handLight={0x87e0d1,0xffb47c};
    static readonly int[] handShade={0x398f87,0xcb693b};
    double lightTime;
    float boost;
    // Effects follow the song clock, including pauses and calibration shifts.
    float MasterLight(double t)
    {
        if(!run.Boosting) return 0;
        float u=(float)Math.Max(0,Math.Min(1,Math.Min((t-run.MasterStart)/.20,run.Charge/.32)));
        return u*u*(3-2*u);
    }

    void Stage(float folded)
    {
        if(playTime<lightTime) boost=0;
        float step=(float)Math.Max(0,playTime-lightTime);
        lightTime=playTime;
        boost=run.BaseMultiplier==6 ? Math.Min(1,boost+step*2.5f) : Math.Max(0,boost-step*3);
        bool movie=video!=null && video.Update(audioTime,view);
        if(movie) view.Picture(video.Portrait,folded);
        else view.Landscape(playTime);
        int i=chart.Grid.Index(playTime);
        double beatTime=chart.Grid.At(i);
        float pulse=chart.Grid.Locked(i) && beatTime>=-.02 && playTime>=beatTime ?
            (float)Math.Exp(-(playTime-beatTime)*8) : 0;
        view.Rect(0,0,1280,720,movie?0:0x10181a,movie ? clipDim*.01f : .12f-boost*.08f);
        if(!movie)
        {
            float warm=.085f*pulse+.12f*boost;
            view.Fade(0,72,1280,328,0xffcd86,0,warm);
            view.Fade(0,400,1280,270,0xffcd86,warm,0);
        }
        float sun=MasterLight(playTime)*(movie ? 1-clipDim*.01f : 1);
        if(sun>0)
        {
            // Leave the clip's black level alone at full dimming.
            view.Fade(0,0,1280,315,0xffb538,.025f*sun,.22f*sun);
            view.Fade(0,315,1280,405,0xffb538,.22f*sun,0);
            view.Glow(640,342,1530,800,0xffedac,sun*(.46f+.06f*pulse));
        }
        view.Fade(0,0,1280,166,0x0b1618,.86f,0);
        view.Fade(0,400,1280,320,0x0b1618,0,.91f);
    }

    void MasterRail(Highway road,float border,int sign,double t,float light)
    {
        double elapsed=Math.Max(0,t-run.MasterStart);
        float top=road.Top;
        float edge=(float)Math.Min(1,run.Charge/.25);
        road.Band(view,border-4,border+4,top,720,Gold,.64f*edge,edge);
        road.Band(view,border-1,border+1,top,720,Light,.77f*edge,edge);
        float outer=border+sign*11;
        road.Band(view,outer-1,outer+1,top,720,Gold,.25f*light,.96f*light);
        if(elapsed<.46)
        {
            float u=(float)(elapsed/.46);
            float y=road.Hit-(road.Hit-top)*u*(2-u);
            view.Glow(road.X(border,y),y,112,185,Gold,.76f*(1-u*u));
        }
        // A few drifting flecks outside the playable lanes. No particles
        // to allocate, update or rewind when the player pauses.
        for(int i=0;i<17;i++)
        {
            float u=(float)((elapsed*(.25+.045*(i%4))+i*.618+sign*.09+.1)%1);
            float y=660-u*410;
            float dx=18+(i*37%61)+u*36;
            float x=road.X(border,y)+sign*dx;
            float a=light*4*u*(1-u);
            float size=1.6f+i%3;
            view.Line(x,y,x+sign*size*.48f,y-size*1.35f,size*.62f,i%3==0?Light:Gold,a);
        }
    }

    struct Highway
    {
        internal float Center,Top,Hit,Width,Step;
        internal double Travel;

        // Both horizontal location and scale follow the same projected depth.
        internal float Scale(float y) { return .515f+.485f*(y-Top)/(Hit-Top); }
        internal float X(float offset,float y) { return Center+offset*Scale(y); }
        internal float Y(double remaining)
        {
            double u=Math.Max(-.125,Math.Min(1,remaining/Travel));
            return Hit-(Hit-Top)*(float)(1.64*u/(1+.64*u));
        }
        internal void Band(Canvas g,float a,float b,float y1,float y2,int c,float hi,float lo)
        {
            g.Strip(y1,y2,X(a,y1),X(b,y1),X(a,y2),X(b,y2),c,hi,lo);
        }
    }

    void DrawLanes(float x,float top,float width,float target,double t,bool preview)
    {
        var road=new Highway { Center=x+width/2,Top=top,Hit=target,Width=width,Step=width/lanes,Travel=chart.Travel/speeds[speed] };
        float half=width*.5f,step=road.Step,bottom=preview?625:720;
        float split=step*chart.Split-half;
        bool clip=!preview && video!=null;
        float gold=preview?0:MasterLight(t);
        road.Band(view,-half-5,half+5,top,bottom,0x0c1819,.24f,.61f);
        road.Band(view,-half,half,top,bottom,0x152124,clip?.58f:.91f,clip?.78f:.95f);
        road.Band(view,-half,half,target,bottom,0x0b1318,.52f,.8f);
        if(gold>0) road.Band(view,-half,half,target,bottom,Gold,.04f*gold,.21f*gold);
        for(int i=0;i<lanes;i++)
        {
            int side=i<chart.Split ? 0 : 1;
            float a=i*step-half;
            road.Band(view,a,a+step,top,target,handShade[side],.012f,i%2==0?.14f:.08f);
            if(i>0 && i!=chart.Split)
                road.Band(view,a-.85f,a+.85f,top,bottom,Light,.08f,.23f);
        }
        road.Band(view,split-1.6f,split+1.6f,top,bottom,Light,.28f,.48f);
        for(int i=0;i<2;i++)
        {
            float border=i==0?-half:half;
            road.Band(view,border-2,border+2,top,bottom,handLight[i],.42f,.96f);
            if(!preview && run.Boosting) MasterRail(road,border,i==0?-1:1,t,gold);
        }
        var grid=chart.Grid;
        for(int k=grid.Index(t); k<grid.Count && grid.At(k)<t+road.Travel;k++)
        {
            if(grid.At(k)<t) continue;
            float y=road.Y(grid.At(k)-t);
            float len=width*road.Scale(y);
            view.Rect(road.Center-len/2,y,len,(k-1)%4==0?1.8f:1,Light,(k-1)%4==0?.25f:.14f);
        }
        float topWidth=width*road.Scale(top);
        view.Rect(road.Center-topWidth*.5f,top-1,topWidth,2,Light,.45f);
        view.Rect(x,target-1,width,2,Light,.48f);
        view.Rect(x+5,target+(preview?14:19),width-10,1,Light,.22f);

        // Tails lie under the heads. Keep consumed long notes on the highway
        // until their ends reach the strike line, even after First has advanced.
        int start=preview ? 0 : run.First;
        int stop=start;
        while(stop<chart.Notes.Count && chart.Notes[stop].Time<=t+road.Travel) stop++;
        for(int i=start;i<stop;i++)
        {
            Note note=chart.Notes[i];
            if(!note.Long || note.End<=t || (!preview && run.Done[i])) continue;
            Tail(road,note,t,preview && note.Time<=t);
        }
        for(int i=0;i<lanes;i++) DrawReceptor(road,i,t,preview);

        for(int i=stop-1;i>=start;i--)
        {
            Note n=chart.Notes[i];
            if(preview ? n.Time<t : run.Done[i]) continue;
            int lane=Array.IndexOf(chart.Buttons,n.Button),side=lane<chart.Split?0:1;
            float y=road.Y(n.Time-t);
            float scale=road.Scale(y);
            float cx=road.X((lane+.5f)*step-half,y);
            float alpha=Math.Min(1,(y-top+3)/19);
            if(y>target) alpha*=Math.Max(0,1-(y-target)/40);
            float h=(preview?15.5f:19.5f)*scale;
            view.Glow(cx,y+3,step*1.06f*scale,h*2.7f,0x0a1416,.95f*alpha);
            bool silver=n.Phrase!=0 && (preview || run.Special(n));
            view.Gem(cx,y,step*.76f*scale,h,side,false,alpha,silver);
        }
    }

    void Tail(Highway road,Note note,double t,bool held)
    {
        int lane=Array.IndexOf(chart.Buttons,note.Button),side=lane<chart.Split?0:1;
        float offset=(lane+.5f)*road.Step-road.Width*.5f;
        float y1=road.Y(note.End-t),y2=held ? road.Hit : road.Y(note.Time-t);
        if(y2<=y1) return;
        float r=road.Step*.115f;
        bool special=note.Phrase!=0 && (mode==Mode.Menu || run.Special(note));
        int c=held ? Gold : special ? Canvas.Silver : handLight[side];
        int shade=special ? Canvas.SilverEdge : handShade[side];
        road.Band(view,offset-r*1.35f,offset+r*1.35f,y1,y2,shade,.27f,.68f);
        road.Band(view,offset-r,offset+r,y1,y2,c,.44f,.83f);
        road.Band(view,offset-r*.68f,offset+r*.68f,y1,y2,held?0xd99a34:shade,.65f,.73f);
        road.Band(view,offset-r*.10f,offset+r*.10f,y1,y2,Light,.65f,.92f);
        if(note.End-t<=road.Travel)
        {
            float cap=r*road.Scale(y1)*2.65f;
            view.Rect(road.X(offset,y1)-cap*.5f,y1,cap,3,c);
        }
        if(held) view.Glow(road.Center+offset,road.Hit,road.Step,57,c,.88f);
    }
}
