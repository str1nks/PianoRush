using System;
using System.IO;
using System.Collections.Generic;
using System.Security.Cryptography;

internal sealed partial class Chart
{
    internal sealed class Phrase
    {
        internal double Start, End;
        internal int Size;
    }
    internal readonly List<Phrase> Phrases=new List<Phrase>();

    // Mark existing notes. Never split the two sides of a chord or invent
    // extra attacks. Leave enough playable notes after the last reward.
    void MarkPhrases()
    {
        int count=Notes.Count;
        if(count<6) return;
        int goal=Math.Min(4+Difficulty,Math.Max(3,count/4));
        double first=Notes[0].Time, last=Notes[count-1].Time;
        double spacing=Math.Max(10,Math.Min(15,Grid.Period*24));
        double next=first+Math.Min(4,(last-first)*.12);
        for(int i=0;i+goal<=count-2;i++)
        {
            if(Notes[i].Time<next || (i>0 && Notes[i-1].Time==Notes[i].Time)) continue;
            int stop=i+goal;
            while(stop<count && Notes[stop].Time==Notes[stop-1].Time) stop++;
            if(stop>count-2) break;
            double end=Notes[i].End;
            bool sparse=false;
            for(int j=i+1;j<stop;j++)
            {
                if(Notes[j].Time-end>Math.Max(1.6,Grid.Period*3)) sparse=true;
                end=Math.Max(end,Notes[j].End);
            }
            if(sparse || end>=Notes[count-2].Time || end-Notes[i].Time>8) continue;
            var phrase=new Phrase {Start=Notes[i].Time,End=end,Size=stop-i};
            Phrases.Add(phrase);
            for(int j=i;j<stop;j++) Notes[j].Phrase=Phrases.Count;
            next=Math.Max(phrase.Start+spacing,end+3);
            i=stop-1;
        }
    }

    // Records are local to the exact layout, part and difficulty. A reanalysis
    // that changes a playable timestamp gets a separate score.
    internal string RecordKey()
    {
        using(var bytes=new MemoryStream())
        using(var writer=new BinaryWriter(bytes))
        using(var hash=SHA256.Create())
        {
            writer.Write(1);
            writer.Write(Difficulty);
            writer.Write((int)Track);
            writer.Write(Buttons.Length);
            foreach(int b in Buttons) writer.Write(b);
            foreach(var n in Notes)
            {
                writer.Write(n.Button);
                writer.Write((int)Math.Round(n.Time*1000));
                writer.Write((int)Math.Round(n.End*1000));
                writer.Write(n.Phrase);
            }
            writer.Flush();
            return BitConverter.ToString(hash.ComputeHash(bytes.ToArray())).Replace("-","");
        }
    }
}

internal sealed partial class Run
{
    internal const double Full=8, Reward=4;
    internal int BaseMultiplier { get { return Math.Min(6,1+Combo/10); } }
    internal int Multiplier { get { return BaseMultiplier*(Boosting?2:1); } }
    internal bool Boosting { get; private set; }
    internal double MasterStart { get; private set; }
    internal double Charge { get; private set; }
    internal int Collected, MasterPoints, LastBase, LastMultiplier, LastPoints, Record;
    internal bool RecordSaved;
    internal Action<bool> Milestone;
    internal string MasterMessage="";
    internal double MessageUntil=-10;
    double clock=-10;
    int nextPhrase;
    internal int PhraseHits { get; private set; }
    internal bool Special(Note note) { return note.Phrase>nextPhrase; }
    internal Chart.Phrase CurrentPhrase
    {
        get { return nextPhrase<Chart.Phrases.Count ? Chart.Phrases[nextPhrase] : null; }
    }

    internal void MoveClock(double delta)
    {
        if(Recording!=null) Recording.Add(14,delta);
        clock+=delta;
        MessageUntil+=delta;
        MasterStart+=delta;
        LastChange+=delta;
        for(int b=0;b<Signals.Length;b++)
        {
            Signals[b].PressedAt+=delta;
            Signals[b].ReleasedAt+=delta;
            Signals[b].JudgedAt+=delta;
        }
    }

    void Advance(double now)
    {
        if(now<=clock) return;
        if(Boosting)
        {
            Charge=Math.Max(0,Charge-(now-clock));
            if(Charge<.000001) { Charge=0; Boosting=false; }
        }
        clock=now;
    }

    internal bool Activate(double now)
    {
        if(Recording!=null) Recording.Add(12,now);
        Expire(now);
        if(Boosting || Charge<=0) return false;
        MasterStart=now;
        Boosting=true;
        MasterMessage="";
        if(Milestone!=null) Milestone(true);
        return true;
    }

    void Collect(Note note,double now)
    {
        if(note.Phrase!=nextPhrase+1 || CurrentPhrase==null) return;
        if(++PhraseHits<CurrentPhrase.Size) return;
        Collected++;
        nextPhrase++;
        PhraseHits=0;
        double added=Math.Min(Full-Charge,Reward);
        Charge+=added;
        MasterMessage=added>0 ? "Серия собрана   +"+added.ToString("0.#")+" с" : "Шкала заполнена";
        MessageUntil=now+1.25;
    }

    void BreakCombo(double now,Note missed)
    {
        if(Combo>=25 && Milestone!=null) Milestone(false);
        Combo=0;
        var phrase=CurrentPhrase;
        if(phrase==null) return;
        if((missed!=null && missed.Phrase==nextPhrase+1) ||
           (now>=phrase.Start-Chart.Window && now<=phrase.End+Chart.Window))
        {
            nextPhrase++;
            PhraseHits=0;
            MasterMessage="Серия прервана";
            MessageUntil=now+1.1;
        }
    }
}

internal sealed partial class Game
{
    string recordFile;
    void LoadRecord()
    {
        recordFile=null;
        if(settingsPath==null) return;
        recordFile=Path.Combine(Path.GetDirectoryName(settingsPath),"records",chart.RecordKey()+".txt");
        try
        {
            int best;
            if(File.Exists(recordFile) && int.TryParse(File.ReadAllText(recordFile),out best) && best>0)
                run.Record=best;
        }
        catch(IOException) {}
        catch(UnauthorizedAccessException) {}
    }
    void SaveRecord()
    {
        if(recordFile==null || run.Score<=run.Record) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(recordFile));
            File.WriteAllText(recordFile,run.Score.ToString());
            run.RecordSaved=true;
        }
        catch(IOException) {}
        catch(UnauthorizedAccessException) {}
    }

    void Milestone(bool activation)
    {
        if(vibration==Vibration.Events || vibration==Vibration.HD)
            pad.Hit(activation?165:95,(byte)(activation?145:115));
    }
    void ActivateMaster(double now)
    {
        if(chart.Phrases.Count==0) { Notify("В этой партии нет серий овердрайва"); return; }
        if(!run.Activate(now) && !run.Boosting) Notify("Собери серебряные ноты");
    }
}
