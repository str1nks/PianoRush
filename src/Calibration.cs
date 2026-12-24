using System;
using System.Collections.Generic;

internal sealed class Calibration
{
    internal const int Warmup=3, Goal=12, Beats=Warmup+Goal+4;
    internal const double First=.4, Interval=.8;
    internal const double End=First+(Beats-1)*Interval+.39;
    readonly List<int> times=new List<int>();
    int last=-1;
    internal int Count { get { return times.Count; } }
    internal int Offset, Used;
    internal bool Finished, Valid;

    internal static Song Clicks()
    {
        var song=new Song("Калибровка");
        song.Frames=(long)Math.Ceiling(End*Song.Rate);
        for(long f=0;f<song.Frames;f+=Song.Rate) song.Audio.Add(new short[Song.Rate*2]);
        for(int i=0;i<Beats;i++)
        {
            int start=(int)Math.Round((First+i*Interval)*Song.Rate);
            for(int j=0;j<Song.Rate/20;j++)
            {
                double t=(double)j/Song.Rate;
                short v=(short)(12000*Math.Sin(2*Math.PI*960*t)*Math.Min(1,t*1200)*Math.Exp(-120*t));
                int f=start+j;
                short[] chunk=song.Audio[f/Song.Rate];
                chunk[2*(f%Song.Rate)]=chunk[2*(f%Song.Rate)+1]=v;
            }
        }
        return song;
    }

    internal void Tap(double t)
    {
        int beat=(int)Math.Round((t-First)/Interval);
        if(Finished || Count>=Goal || beat<Warmup || beat>=Beats || beat<=last) return;
        int ms=(int)Math.Round(1000*(t-First-Interval*beat));
        if(Math.Abs(ms)>370) return;
        last=beat;
        times.Add(ms);
    }

    internal static int Median(List<int> data)
    {
        data.Sort();
        return (int)Math.Round((data[(data.Count-1)/2]+data[data.Count/2])*.5);
    }
    internal bool Update(double t)
    {
        if(Finished) return true;
        if(t<End && (Count<Goal || t<First+last*Interval+.13)) return false;
        Finished=true;
        if(Count<8) return true;
        int center=Median(times);
        int deviation=Median(times.ConvertAll(x=>Math.Abs(x-center)));
        int limit=Math.Max(30,Math.Min(90,deviation*3));
        var good=times.FindAll(x=>Math.Abs(x-center)<=limit);
        Used=good.Count;
        if(Used>=8 && deviation<=45)
        {
            Offset=Median(good);
            Valid=Math.Abs(Offset)<=300;
        }
        return true;
    }
}

internal sealed partial class Game
{
    Calibration calibration;

    void BeginCalibration()
    {
        if(volume==0) { selection=4; Notify("Для калибровки увеличь громкость музыки"); return; }
        StopAudio();
        calibration=new Calibration();
        mode=Mode.Calibrate;
        error=notice="";
        audio=new Playback(Calibration.Clicks(),volume,.25);
    }
    void TapCalibration(double when)
    {
        // Raw audio time, independent of any previous correction.
        if(audio!=null) calibration.Tap(audio.At(when));
    }
    void ApplyCalibration()
    {
        if(!calibration.Valid) return;
        shift=calibration.Offset;
        settingsDirty=true;
        OpenMenu();
        Notify("Сдвиг применён    "+Signed(shift)+" мс");
    }
    void DrawCalibration(double now)
    {
        view.Landscape(now*.3);
        view.Rect(0,0,1280,720,Ink,.55f);
        view.Box(246,42,788,630,24,Ink,.98f);
        var c=calibration;
        view.Text("Калибровка задержки",640,108,38,Light,true,.5f);
        view.Text("Текущий сдвиг    "+Signed(shift)+" мс",640,167,20,Muted,false,.5f);
        if(!c.Finished)
        {
            view.Text("Нажимай в такт щелчкам",640,261,27,Light,true,.5f);
            view.Glyph(7,485,326,15,Gold);
            view.Text("на DualSense   /   Пробел",519,325,21,Light,true);
            view.Text("Первые три щелчка для разогрева. Дальше играй на слух.",640,388,19,Muted,false,.5f);
            view.Text(c.Count+"   /   "+Calibration.Goal,640,475,31,Gold,true,.5f);
            for(int i=0;i<Calibration.Goal;i++) view.Rect(403+i*40,518,34,6,i<c.Count?Gold:Panel);
        }
        else
        {
            if(c.Valid)
            {
                view.Text("Новый сдвиг",640,241,22,Light,true,.5f);
                view.Text(Signed(c.Offset)+" мс",640,308,54,Gold,true,.5f);
                view.Text("Учтено нажатий    "+c.Used+" из "+c.Count,640,372,19,Muted,false,.5f);
                view.Box(395,426,490,58,12,Gold);
                view.Text("Применить     Options / Enter",640,455,21,Ink,true,.5f);
            }
            else
            {
                view.Text(c.Count<8 ? "Мало нажатий" : Math.Abs(c.Offset)>300 ? "Сдвиг за пределами ±300 мс" : "Слишком большой разброс",640,288,30,Pink,true,.5f);
                view.Text("Сдвиг сохранён без изменений. Попробуй ещё раз.",640,355,19,Muted,false,.5f);
            }
            view.Box(395,498,490,54,12,Panel);
            view.Glyph(3,431,525,10,colors[3]);
            view.Text("Повторить     R",640,525,20,Light,true,.5f);
        }
        view.Glyph(5,457,618,10,colors[5]);
        view.Text("В меню без изменений     Esc",640,618,19,Muted,true,.5f);
    }
}
