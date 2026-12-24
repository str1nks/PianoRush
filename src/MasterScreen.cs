using System;

internal sealed partial class Game
{
    void Diamond(float x,float y,float r,int color,float opacity=1)
    {
        view.Strip(y-r,y,x,x,x-r,x+r,color,opacity,opacity);
        view.Strip(y,y+r,x-r,x+r,x,x,color,opacity,opacity);
    }

    void DrawMaster(double t)
    {
        const int x=980;
        var phrase=run.CurrentPhrase;
        bool series=phrase!=null && t>=phrase.Start-chart.Travel/speeds[speed] && t<=phrase.End+chart.Window;
        bool charged=run.Charge>0;
        int accent=run.Boosting?Gold:Canvas.Silver;
        if(run.Boosting) view.Box(x-2,416,272,118,17,Gold,.92f);
        view.Box(x,418,268,114,15,run.Boosting?0x352a1b:Ink,run.Boosting?1:.9f);
        Diamond(x+24,443,9,accent);
        Diamond(x+24,443,4,Ink);
        view.Text(run.Boosting?"ОВЕРДРАЙВ  ×2":"ОВЕРДРАЙВ",x+42,443,16,accent,true);
        string time=run.Boosting?Math.Ceiling(run.Charge)+" с":run.Charge.ToString("0.#")+" / 8 с";
        view.Text(time,x+250,443,16,accent,true,1);
        for(int i=0;i<2;i++)
        {
            float left=x+17+119*i;
            float fill=(float)Math.Max(0,Math.Min(1,run.Charge/Run.Reward-i));
            view.Box(left,463,115,12,6,run.Boosting?0x735734:0x516070);
            if(fill<=0) continue;
            float w=115*fill;
            view.Box(left,463,w,12,6,run.Boosting?0xd59338:Canvas.SilverEdge);
            view.Box(left,463,w,10,5,accent);
            view.Box(left+3,464,w-6,2,1,0xffffff,.56f);
        }
        if(series)
        {
            view.Text("Серия овердрайва",x+17,501,16,Canvas.Silver,true);
            view.Text(run.PhraseHits+" / "+phrase.Size,x+249,501,16,Light,true,1);
        }
        else if(run.MasterMessage!="" && t<run.MessageUntil && (!charged || run.Boosting))
            view.Text(run.MasterMessage,x+134,501,16,Light,true,.5f,241);
        else if(run.Boosting)
            view.Text("Очки удвоены",x+134,501,17,Gold,true,.5f);
        else if(charged)
        {
            view.Box(x+17,490,34,22,6,accent);
            view.Text("R1",x+34,500,14,Ink,true,.5f);
            view.Ring(x+71,501,11,1.5f,accent);
            view.Glyph(7,x+71,501,6,accent);
            view.Text("Удвоить очки",x+94,500,16,Light,true);
            view.Text("M",x+247,500,15,Muted,true,1);
        }
        else view.Text("Собери серебряные ноты",x+134,501,16,Muted,false,.5f,239);
    }

    void PauseSettings()
    {
        view.Text("Пауза",640,114,37,Light,true,.5f);
        view.Text(song.Name,640,165,20,Muted,false,.5f,590);
        view.Text("Идеально  5     ·     Отлично  3     ·     Рано / поздно  1     ·     Зажим  +2",640,208,16,Light,true,.5f,590);
        Diamond(380,254,9,Canvas.Silver);
        Diamond(380,254,4,Ink);
        view.Text("Серия без ошибок  +4 с",399,253,16,Canvas.Silver,true);
        view.Text("R1 /",622,253,16,Gold,true);
        view.Glyph(7,669,254,8,Gold);
        view.Text("Овердрайв удваивает очки",688,253,16,Light,true);
        if(song.Movie!=null)
        {
            view.Box(390,305,180,49,11,Panel);
            view.Glyph(4,412,330,8,colors[4]);
            view.Text(clipEnabled?"Клип вкл":"Клип выкл",481,329,16,Light,true,.5f);
            view.Text("B",549,329,14,Muted,true,.5f);
            view.Box(578,305,312,49,11,Panel);
            view.Glyph(0,600,330,8,Gold);
            view.Text("Затемнение   "+clipDim+"%",734,329,17,clipEnabled?Light:Muted,true,.5f);
            view.Glyph(2,867,330,8,Gold);
        }
        else view.Text("Рекорд на этой дорожке   "+run.Record.ToString("N0"),640,329,18,Light,true,.5f);
        view.Text("Музыка   "+volume+"%",490,368,17,Light,true,.5f);
        view.Text("L2 / R2     ·     ↓ / ↑",490,391,15,Muted,true,.5f);
        view.Box(650,358,282,44,10,Panel);
        view.Text("Щелчок   "+ClickLabel,791,369,17,Light,true,.5f);
        view.Text("L1 / R1     ·     ,  /  .",791,390,14,Muted,true,.5f);
        view.Text("−",672,379,23,Gold,true,.5f);
        view.Text("+",910,379,21,Gold,true,.5f);
        view.Text("Сдвиг   "+Signed(shift)+" мс   (крестовина ↑ / ↓)      ·      Вибрация   "+VibrationName,640,627,16,Muted,false,.5f,584);
    }

    void ResultStats()
    {
        view.Text("Трек завершён",640,118,36,Light,true,.5f);
        view.Text(song.Name,640,165,19,Muted,false,.5f,580);
        view.Text(run.Score.ToString("N0")+" очк.    /    "+run.Accuracy.ToString("0.0")+"%",640,216,34,Gold,true,.5f);
        string record=run.RecordSaved ? (run.Record==0?"Первый рекорд":"Новый рекорд    +"+(run.Score-run.Record).ToString("N0")) :
            run.Score>run.Record ? "Рекорд не сохранён" : run.Score==run.Record && run.Record>0 ? "Рекорд повторён" :
            run.Record==0?"":"До рекорда   "+(run.Record-run.Score).ToString("N0");
        view.Text(record,640,259,17,Gold,true,.5f);
        view.Text("За ноты   "+(run.Score-run.MasterPoints).ToString("N0")+"     +     Овердрайв   "+run.MasterPoints.ToString("N0")+
            "     ·     Серии овердрайва   "+run.Collected+" / "+chart.Phrases.Count,640,303,17,Light,true,.5f,594);
        view.Text("Идеально   "+run.Perfect+"      ·      Отлично   "+run.Good+"      ·      Рано / поздно   "+run.Ok,640,339,16,Muted,false,.5f,594);
        view.Text("Лучшая серия   "+run.Best+"      ·      Пропуски   "+run.Miss+"      ·      Лишние   "+run.Extra,
                  640,369,16,Muted,false,.5f,594);
    }
}
