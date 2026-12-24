using System;
using System.Collections.Generic;

// Keep one observation per onset, even when both thumbs play a chord.
internal sealed class TimingAdvice
{
    readonly List<int> errors;
    double previous=double.NegativeInfinity;
    internal int Original, Proposed, Bias;
    internal bool Available, Applied;
    internal int Count { get { return errors.Count; } }

    internal TimingAdvice(int capacity) { errors=new List<int>(capacity); }

    internal void Reset()
    {
        errors.Clear();
        previous=double.NegativeInfinity;
        Available=Applied=false;
    }

    internal void Record(double onset,double press)
    {
        int ms=(int)Math.Round((press-onset)*1000);
        if(onset==previous)
            errors[Count-1]=(errors[Count-1]+ms)/2;
        else errors.Add(ms);
        previous=onset;
    }

    internal void Evaluate(int shift)
    {
        Available=Applied=false;
        if(Count<16) return;
        // Sort a copy so we can also check consistency across the two halves.
        Bias=Calibration.Median(new List<int>(errors));
        if(Math.Abs(Bias)<15) return;
        int direction=Math.Sign(Bias);
        int half=Count/2, first=0, second=0;
        for(int i=0;i<Count;i++)
        {
            if(errors[i]*direction<5) continue;
            if(i<half) first++; else second++;
        }
        if(first+second<Count*.70 || first<half*.60 || second<(Count-half)*.60) return;
        if(Calibration.Median(errors.ConvertAll(x=>Math.Abs(x-Bias)))>35) return;
        // The game has already subtracted the current offset from each timestamp.
        Original=shift;
        Proposed=Math.Max(-300,Math.Min(300,shift+Bias));
        Available=Math.Abs(Proposed-Original)>=5;
    }
}

internal sealed partial class Game
{
    void FinishSong()
    {
        StopAudio();
        if(!watching)
        {
            run.Timing.Evaluate(shift);
            if(run.Recording!=null)
            {
                run.Recording.Score=run.Score;
                AddScore();
            }
            SaveRecord();
        }
        mode=Mode.Result;
    }

    void ToggleAdvice()
    {
        var advice=run.Timing;
        if(!advice.Available) return;
        advice.Applied=!advice.Applied;
        shift=advice.Applied ? advice.Proposed : advice.Original;
        settingsDirty=true;
        SaveSettings();
    }

    void DrawAdvice()
    {
        var a=run.Timing;
        if(!a.Available) return;
        string trend="Чаще на "+Math.Abs(a.Bias)+" мс "+(a.Bias>0?"позже":"раньше");
        view.Text(trend+"    ·    Учтено нажатий   "+a.Count,640,584,15,Light,true,.5f);
        view.Box(418,594,444,54,12,Panel);
        view.Glyph(4,452,621,10,colors[4]);
        string action=a.Applied ? "Сдвиг "+Signed(shift)+" мс   ·   Отменить" :
            "Сдвиг "+Signed(a.Original)+" → "+Signed(a.Proposed)+" мс   ·   Применить";
        view.Text(action,640,620,18,a.Applied?Gold:Light,true,.5f,346);
        view.Text("C",839,621,16,Muted,true,1);
    }
}
