using System;
using System.Windows.Forms;

internal sealed partial class Game
{
    const int Ink=0x192926, Light=0xfffaeb, Muted=0xd4d3c7, Gold=0xffca75, Panel=0x364743, Pink=0xff9579;
    static readonly int[] colors = { 0x87ddc7,0x87ddc7,0x87ddc7,0xffc580,0x93d9ba,0xff9473 };
    static readonly string[] labels = { "Сложность", "Дорожки", "Кнопки", "Скорость нот", "Громкость музыки", "Звук попадания", "Сдвиг нот", "Вибрация" };

    static string TimeLabel(double t)
    {
        int sec = Math.Max(0,(int)t);
        return (sec/60).ToString()+":"+(sec%60).ToString("00");
    }
    void Render(double now)
    {
        view.Begin(ClientSize.Width,ClientSize.Height);
        view.Rect(0,0,1280,720,Ink);
        if(mode==Mode.Loading)
        {
            view.Landscape(now*.3);
            view.Rect(0,0,1280,720,Ink,.67f);
            view.Box(210,172,860,365,24,Ink,.92f);
            string progress=status;
            view.Text(progress,640,328,32,Light,true,.5f,810);
            view.Rect(420,381,440,4,Panel);
            int pct;
            if(progress.EndsWith("%") && Int32.TryParse(progress.Substring(progress.LastIndexOf(' ')+1).TrimEnd('%'),out pct))
                view.Rect(420,381,4.4f*pct,4,Gold);
            else view.Rect(420+340*(float)(.5+.5*Math.Sin(now*4)),381,100,4,Gold);
            view.Text("Первый разбор занимает время. Игра запомнит ноты для всех партий.",640,240,18,Muted,false,.5f);
            if(song!=null) view.Text("Esc   /   Круг     Отменить",640,442,18,Muted,false,.5f);
            return;
        }
        if(mode==Mode.Menu)
        {
            if(library) { view.Landscape(now); DrawLibrary(); }
            else DrawMenu(now);
            return;
        }
        if(mode==Mode.Calibrate) { DrawCalibration(now); return; }
        DrawPlay(now);
        if(mode==Mode.Pause || mode==Mode.Result) Overlay();
    }
    const int Paper=0xf8f5ed, Slate=0x5c655f, Rail=0xeae7dd, Rust=0xce4626;
    static readonly int[] keysInk={0x1d665e,0xb34624};
    Song waveSong;
    readonly float[] waveform=new float[88];

    void Wave(float x,float y,float width,float height,double portion,int before,int after)
    {
        if(waveSong!=song)
        {
            waveSong=song;
            double high=.000001;
            for(int i=0;i<waveform.Length;i++)
            {
                double sum=0;
                for(int j=0;j<320;j++)
                {
                    long pos=(long)((i+(j+.5)/320)*song.Frames/waveform.Length);
                    int idx=(int)(pos/Song.Rate), f=(int)(pos%Song.Rate)*2;
                    var a=song.Audio[idx];
                    sum+=Math.Abs((int)a[f])+Math.Abs((int)a[f+1]);
                }
                high=Math.Max(high,sum);
                waveform[i]=(float)sum;
            }
            for(int i=0;i<waveform.Length;i++) waveform[i]=(float)Math.Pow(waveform[i]/high,1.35);
        }
        float step=width/waveform.Length;
        for(int i=0;i<waveform.Length;i++)
        {
            float h=2+height*waveform[i];
            view.Rect(x+i*step,y-h/2,step*.59f,h,i<portion*waveform.Length?before:after);
        }
    }

    void Brand(float x,float y)
    {
        view.Dot(x+21,y,21,Rust);
        view.Ring(x+21,y,15,1,Paper,.44f);
        view.Ring(x+21,y,11,1,Paper,.44f);
        view.Dot(x+21,y,7,Paper);
        view.Dot(x+21,y,2,Rust);
        view.Text("PianoRush",x+53,y-1,29,Ink,true);
    }
    void DrawMenu(double now)
    {
        view.Landscape(now);
        view.Rect(0,0,680,720,Paper);
        Brand(64,57);
        string connection=pad.Connection;
        view.Dot(624,57,4.5f,connection==""?0xb5b3aa:0x238572);
        view.Text(connection=="" ? "Подключи DualSense" : connection,607,56,16,Slate,true,1,285);
        view.Rect(64,98,568,1,0xd8d6cb);
        view.Text(song.Name,61,143,34,Ink,true,0,373);
        view.Text(TimeLabel(song.Duration)+"    /    "+song.Music.Bpm+" BPM    /    Нот  "+chart.Notes.Count,63,185,16,Slate,true,0,228);
        bool listening=audio!=null;
        double position=listening?audio.PreviewAt(now):0;
        if(listening)
        {
            view.Box(306,170,57,32,9,Rail);
            if(previewMuted)
            {
                view.Strip(179,186,317,317,317,328,Rust,1,1);
                view.Strip(186,193,317,328,317,317,Rust,1,1);
            }
            else { view.Rect(317,180,3,12,Rust); view.Rect(323,180,3,12,Rust); }
            view.Text("R2",345,185,13,Ink,true,.5f);
        }
        Wave(listening?374:306,186,listening?186:211,15,position/song.Duration,Rust,0xb3ada0);
        view.Text(song.Movie==null?"АУДИО":"КЛИП",632,185,13,Rust,true,1);
        view.Box(450,122,182,46,12,Rail);
        view.Glyph(4,474,146,9,keysInk[0]);
        view.Text("Открыть",498,144,17,Ink,true);
        view.Text("O",610,145,14,Slate,true,.5f);

        for(int i=-1;i<labels.Length;i++)
        {
            float y=i<0?234:MenuTop+RowHeight*(i+.5f);
            bool selected=i==selection;
            if(selected) view.Box(52,y-11,4,22,2,Rust);
            view.Text(i<0?"Партия":labels[i],64,y-1,18,selected?Rust:Ink,selected,0,i<0?107:210);
            if(i<=3)
            {
                int count=i<0 ? 4 : i==0 ? levels.Length : i==2 ? (lanes==6?1:2) : 3;
                float left=i<0?174:282;
                float cell=(636-left)/count;
                int value=i<0?(int)part:i==0?level:i==1?lanes-4:i==2?(lanes==6||!adjacent?0:1):speed;
                for(int j=0;j<count;j++)
                {
                    bool active=value==j;
                    float cx=left+cell*(j+.5f)-2;
                    view.Box(left+cell*j,y-18,cell-4,36,9,active?(selected?Rust:Ink):Rail);
                    if(i==2)
                    {
                        int[] buttons=(j==0 ? Chart.Maps : Chart.Near)[lanes-4];
                        for(int k=0;k<buttons.Length;k++)
                            BindingIcon(buttons[k],cx+(k-(buttons.Length-1)*.5f)*27,y,7.5f,
                                active?(selected?Light:handLight[k<chart.Split?0:1]):Slate);
                    }
                    else
                    {
                        string name=i<0?Parts.Names[j]:i==0?levels[j]:i==1?(4+j).ToString():speeds[j].ToString("0.0")+"×";
                        view.Text(name,cx,y-1,i==0?14:16,active?Light:Slate,true,.5f,cell-7);
                    }
                }
            }
            else if(i==4 || i==5)
            {
                float width=VolumeWidth*(i==4?volume:clickVolume)/100f;
                view.Box(VolumeLeft,y-2,VolumeWidth,5,3,0xd3cfc3);
                view.Box(VolumeLeft,y-2,width,5,3,Rust);
                view.Dot(VolumeLeft+width,y,selected?9:7,Rust);
                view.Dot(VolumeLeft+width,y,2.4f,Paper);
                view.Text(i==4?volume+"%":ClickLabel,624,y-1,17,selected?Rust:Ink,true,1);
            }
            else
            {
                view.Box(282,y-18,157,36,9,selected?Ink:Rail);
                view.Text(i==6?Signed(shift)+" мс":VibrationName,360,y-1,16,selected?Light:Ink,true,.5f,89);
                view.Glyph(0,302,y,6,selected?Light:Slate);
                view.Glyph(2,419,y,6,selected?Light:Slate);
                view.Box(445,y-18,187,36,9,Rail);
                if(i==6) view.Glyph(3,463,y,8,Rust);
                view.Text(i==6?"Калибровка":"Тест     Options",535,y-1,16,Ink,true,.5f);
                view.Text(i==6?"C":"T",612,y-1,14,Slate,true,.5f);
            }
        }
        bool playable=chart.Notes.Count>0;
        view.Box(64,574,568,56,14,playable?Rust:Rail);
        if(playable)
        {
            view.Ring(95,602,12,1.5f,Light,.85f);
            view.Glyph(7,95,602,6.6f,Light);
            view.Text("Играть",348,600,22,Light,true,.5f);
            view.Text("Enter",610,601,15,Light,true,1);
        }
        else view.Text(part==Part.Vocals ? "Вокал не найден" : "Нет нот этой партии",348,601,19,Slate,true,.5f);
        if(now<noticeUntil && notice!="") view.Text(notice,64,667,17,Ink,true,0,568);
        else if(error!="") view.Text(error,64,667,17,Rust,true,0,568);
        else if(vibration!=Vibration.Off && pad.FeedbackFailed) view.Text("Сбой вибрации. Нажми Options для проверки.",64,667,17,Rust,true);
        else if(song.Music.Failure!=null) view.Text("Разделение не удалось. Доступен только ритм.",64,667,17,Rust,true);
        else view.Text("L1 / R1   Партия          O   Музыка или видео          F11   Весь экран",64,667,15,Slate,true,0,568);

        double first=playable?chart.Notes[0].Time:0;
        double spanSeconds=Math.Min(18,song.Duration-first);
        double t=first-1.1+(now-previewStart)%Math.Max(2,spanSeconds+1.1);
        if(listening && !previewMuted) t=position;
        DrawLanes(767,180,426,535,t,true);
        view.Box(708,33,188,56,13,Ink,.96f);
        view.Text("Карты    L2 / F2",802,60,17,Light,true,.5f);
        view.Box(903,33,174,56,13,Ink,.96f);
        view.Text("Рекорды",990,60,17,Light,true,.5f);
        view.Box(1084,33,168,56,13,Ink,.96f);
        view.Text("Управление",1168,60,17,Light,true,.5f);
        view.Box(708,98,544,51,13,Paper,.97f);
        view.Text("Сохранить карту со всеми вариантами",730,123,18,Ink,true,0,456);
        view.Text("F5",1228,123,16,Rust,true,1);
        string hint=listening?"R2 / P     "+(previewMuted?"Продолжить":"Приостановить")+" предпрослушивание":
            !playable?"Выбери другую партию или открой свой трек":
            part==Part.Drums?"Играй короткими нажатиями в ритм ударных":"Удерживай длинные ноты до конца полосы";
        view.Text(hint,980,667,17,Light,false,.5f,550);
    }

    void DrawPlay(double now)
    {
        double t=playTime;
        var rest=run.RestAt(t);
        Stage(rest==null?0:Smooth(rest.Progress(t)));
        float width=lanes*91+94;
        DrawPlayfield(width,t,rest);
        if(watching)
        {
            view.Box(37,95,134,37,9,Ink,.93f);
            view.Text("РЕПЛЕЙ",104,113,16,Gold,true,.5f);
        }
        view.Text(song.Name,38,38,22,Light,true,0,383);
        view.Text(Parts.Names[(int)part]+"   ·   "+levels[level]+"   ·   "+lanes,38,70,16,Light,true);
        view.Box(1082,24,158,40,12,Ink,.72f);
        view.Rect(1097,38,4,13,Light); view.Rect(1105,38,4,13,Light);
        view.Text("Options  /  Esc",1222,43,15,Light,true,1);
        double elapsed=Math.Max(0,Math.Min(song.Duration,audio==null?t:audioTime));
        view.Text(TimeLabel(elapsed),484,44,16,Light,true,1);
        view.Text(TimeLabel(song.Duration),796,44,16,Light,true);
        Wave(502,45,276,24,elapsed/song.Duration,Gold,0xaaa99f);

        view.Text("СЧЁТ",49,555,16,Muted,true);
        if(run.Record>0) view.Text("Рекорд  "+run.Record.ToString("N0"),119,555,15,Muted,true,0,157);
        view.Text(run.Score.ToString("N0"),44,598,42,Light,true,0,235);
        view.Text("Точность   "+run.Accuracy.ToString("0.0")+"%",48,642,18,Muted,true);
        int multiplier=run.Multiplier;
        view.Text("СЕРИЯ",1232,555,16,Muted,true,1);
        view.Text("×"+multiplier,1100,602,36,run.Boosting || multiplier==6?Gold:Light,true,1);
        for(int i=0;i<10;i++)
            view.Rect(1034+20*i,634,16,3,run.BaseMultiplier==6 || i<run.Combo%10 ? Gold : 0x66716b);
        view.Text(run.Combo.ToString(),1235,602,48,Light,true,1,124);
        if(mode==Mode.Play && chart.Phrases.Count>0) DrawMaster(t);
        if(now<noticeUntil) view.Text(notice,1232,667,17,Light,true,1,248);

        float age=(float)(t-run.LastChange);
        if(mode==Mode.Play && age>=0 && age<.62f)
        {
            float alpha=Math.Min(1,(.62f-age)*4);
            int c=run.Grade==3 ? Gold : run.Grade<0 ? Pink : Light;
            float anchor=640-width*.47f-28;
            view.Box(anchor-166,473,180,42,12,Ink,.85f*alpha);
            view.Text(run.Verdict,anchor-76,493,21,c,true,.5f,158,alpha);
        }
        if(t<-.02 && rest==null)
            view.Text(Math.Ceiling(-t).ToString(),640,354,68,Light,true,.5f,90,.85f);
        else if(rest==null && run.First<chart.Notes.Count && chart.Notes[run.First].Time-t>3 &&
                !Array.Exists(run.Active,n=>n!=null))
            view.Text("До ноты "+(int)Math.Ceiling(chart.Notes[run.First].Time-t)+" с",640,356,18,Muted,true,.5f,250);
    }

    void Overlay()
    {
        bool paused=mode==Mode.Pause;
        if(!paused || song.Movie==null) view.Rect(0,0,1280,720,0x081211,.62f);
        view.Box(304,63,672,617,24,Ink,.98f);
        if(paused) PauseSettings(); else ResultStats();
        view.Box(418,412,444,60,14,Gold);
        view.Glyph(7,452,442,11,Ink);
        view.Text(paused?"Продолжить":watching?"Смотреть ещё раз":"Ещё раз",640,441,21,Ink,true,.5f);
        view.Text("Enter",839,442,16,Ink,true,1);
        view.Box(418,478,444,52,12,Panel);
        view.Glyph(5,452,504,10,colors[5]);
        view.Text("В меню",640,502,19,Light,true,.5f);
        view.Text("Esc",839,504,16,Muted,true,1);
        if(paused)
        {
            view.Glyph(3,452,560,10,colors[3]);
            view.Text("Начать заново",640,559,19,Light,true,.5f);
            view.Text("R",839,560,16,Muted,true,1);
        }
        else if(!watching)
        {
            view.Box(418,536,444,36,10,Panel);
            view.Text("Сохранить реплей     R2 / F5",640,553,17,Gold,true,.5f);
            DrawAdvice();
            if(message!="") view.Text(message,640,661,14,Gold,true,.5f,613);
        }
    }
}
