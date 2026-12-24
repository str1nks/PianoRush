using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class Game
{
    static readonly string[] tabs={"Карты","Реплеи","Рекорды","Управление"};
    static readonly Keys[] defaults={Keys.A,Keys.S,Keys.D,Keys.J,Keys.K,Keys.L,Keys.M};
    static readonly int[] standard={0,1,2,3,4,5,DualSense.R2};
    readonly int[] bindings=(int[])standard.Clone();
    readonly Keys[] keys=(Keys[])defaults.Clone();
    static readonly string[] shoulders={"L1","R1","Options","L2","R2"};
    bool library, capturing, watching;
    int tab,item,top,cursor,replayHeld;
    double replayOffset;
    readonly List<Package> files=new List<Package>();
    readonly Dictionary<string,string> legacyIds=new Dictionary<string,string>();
    readonly List<string[]> scores=new List<string[]>();
    Task<string> saving;
    CancellationTokenSource saveCancel;
    string message="";
    string Home { get { return settingsPath==null ? AppDomain.CurrentDomain.BaseDirectory : Path.GetDirectoryName(settingsPath); } }

    static void SwapBinding<T>(T[] array,int at,T value)
    {
        int other=Array.IndexOf(array,value);
        if(other>=0) array[other]=array[at];
        array[at]=value;
    }
    static bool ValidKey(Keys k)
    {
        return (k>=Keys.A && k<=Keys.Z) || (k>=Keys.D0 && k<=Keys.D9) ||
               (k>=Keys.NumPad0 && k<=Keys.NumPad9) || (k>=Keys.Left && k<=Keys.Down);
    }
    int MapPad(int bits)
    {
        int result=0;
        for(int i=0;i<6;i++) if((bits&(1<<bindings[i]))!=0) result|=1<<i;
        return result;
    }
    void BindingIcon(int b,float x,float y,float size,int color)
    {
        int code=bindings[b];
        if(code<8) view.Glyph(code,x,y,size,color);
        else view.Text(shoulders[code-8],x,y-1,(int)(size*1.65f),color,true,.5f,size*3);
    }

    string TablePath { get { return Path.Combine(Home,"records",chart.RecordKey()+".tsv"); } }
    void ReadScores()
    {
        scores.Clear();
        string table=TablePath;
        if(!File.Exists(table))
        {
            string legacy=Path.ChangeExtension(table,".txt");
            int best;
            if(File.Exists(legacy) && int.TryParse(File.ReadAllText(legacy),out best) && best>0)
                scores.Add(new[]{best.ToString(),"—","—",File.GetLastWriteTime(legacy).ToString("dd.MM.yyyy   HH:mm")});
            return;
        }
        foreach(string line in File.ReadLines(table))
        {
            string[] row=line.Split('\t');
            int score;
            if(line.Length<=128 && row.Length==4 && int.TryParse(row[0],out score) && score>=0) scores.Add(row);
            if(scores.Count>=50) break;
        }
    }
    void AddScore()
    {
        if(settingsPath==null) return;
        try
        {
            ReadScores();
            scores.Add(new[]{run.Score.ToString(),run.Accuracy.ToString("0.0")+"%",run.Best.ToString(),DateTime.Now.ToString("dd.MM.yyyy   HH:mm")});
            scores.Sort((a,b)=>int.Parse(b[0]).CompareTo(int.Parse(a[0])));
            if(scores.Count>50) scores.RemoveAt(50);
            Directory.CreateDirectory(Path.GetDirectoryName(TablePath));
            File.WriteAllLines(TablePath,scores.ConvertAll(row=>string.Join("\t",row)));
        }
        catch(IOException) { message="Не удалось записать результат"; }
        catch(UnauthorizedAccessException) { message="Нет доступа к рекордам"; }
    }
    void ShowTab(int index)
    {
        library=true; capturing=false; draggingVolume=false;
        tab=(index+4)%4; item=top=0; message="";
        files.Clear(); scores.Clear();
        try
        {
            if(tab==2) ReadScores();
            if(tab>=2) return;
            var dir=Directory.CreateDirectory(Path.Combine(Home,tab==0?"Maps":"Replays"));
            var paths=dir.GetFiles(tab==0?"*.prmap":"*.prreplay");
            Array.Sort(paths,(a,b)=>b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
            var seen=new Dictionary<string,int>();
            foreach(var path in paths)
            {
                try
                {
                    var p=Package.Header(path.FullName);
                    if(tab==0)
                    {
                        string id=p.MediaId;
                        if(!p.Complete)
                        {
                            string stamp=path.FullName+"|"+path.Length+"|"+path.LastWriteTimeUtc.Ticks;
                            if(!legacyIds.TryGetValue(stamp,out id)) legacyIds[stamp]=id=p.LegacyIdentity();
                        }
                        int found;
                        if(seen.TryGetValue(id,out found))
                        {
                            if(p.Complete && !files[found].Complete) files[found]=p;
                            continue;
                        }
                        seen.Add(id,files.Count);
                    }
                    files.Add(p);
                }
                catch(Exception) { message="Повреждённые файлы пропущены"; }
            }
        }
        catch(Exception) { message="Не удалось открыть папку"; }
    }
    int Total { get { return tab==3?8:tab==2?scores.Count:files.Count; } }
    void MoveItem(int dir)
    {
        if(capturing || Total==0) return;
        item=(item+dir+Total)%Total;
        top=Math.Max(0,Math.Min(item,Math.Max(top,item-7)));
    }
    void ChooseItem()
    {
        if(Total==0 || capturing) return;
        if(tab<2) { library=false; Import(files[item].FilePath); }
        else if(tab==3)
        {
            if(item==7)
            {
                standard.CopyTo(bindings,0); defaults.CopyTo(keys,0);
                settingsDirty=true; message="Стандартные кнопки восстановлены";
            }
            else { capturing=true; message="Нажми кнопку DualSense или клавишу   ·   Esc / Options — отменить"; }
        }
    }
    void LibraryInput(Keys k,int bits)
    {
        if(saving!=null) return;
        if(capturing)
        {
            if(k==Keys.Escape || (bits&(1<<DualSense.Options))!=0) { capturing=false; message=""; return; }
            if(bits!=0)
            {
                int code=0;
                while(code<13 && (bits&(1<<code))==0) code++;
                if(code>=13 || code==DualSense.Options) return;
                SwapBinding(bindings,item,code);
            }
            else if(ValidKey(k)) SwapBinding(keys,item,k);
            else { message="Выбери букву, цифру или стрелку"; return; }
            capturing=false; settingsDirty=true; message="Назначение сохранено";
            return;
        }
        if(k==Keys.Escape || k==Keys.F2 || (bits&32)!=0) library=false;
        else if(k==Keys.Left || (bits&(1|1<<DualSense.L1))!=0) ShowTab(tab-1);
        else if(k==Keys.Right || k==Keys.Tab || (bits&(4|1<<DualSense.R1))!=0) ShowTab(tab+1);
        else if(k==Keys.Up || (bits&2)!=0) MoveItem(-1);
        else if(k==Keys.Down || (bits&64)!=0) MoveItem(1);
        else if(k==Keys.Enter || (bits&128)!=0) ChooseItem();
        else if(tab==0 && (k==Keys.F5 || (bits&8)!=0)) Export(false);
    }
    void LibraryClick(double x,double y)
    {
        if(saving!=null) return;
        if(capturing) { capturing=false; message=""; return; }
        if(y>=50 && y<108 && x>955) library=false;
        else if(y>=116 && y<166 && x>=160 && x<1120) ShowTab((int)((x-160)/240));
        else if(y>=216 && y<584 && x>=160 && x<=1120)
        {
            int row=top+(int)((y-216)/46);
            if(row<Total) { item=row; ChooseItem(); }
        }
        else if(tab==0 && y>=596 && y<648 && x>=160 && x<530) Export(false);
    }
    void Export(bool replay)
    {
        if(saving!=null || watching || (replay && (run==null || run.Recording==null))) return;
        if(!replay && !library) ShowTab(0);
        if(replay && chart.Notes.Count==0) return;
        message="Сохранение…    Esc / ○   Отмена";
        saveCancel=new CancellationTokenSource();
        var token=saveCancel.Token;
        Tape tape=replay?run.Recording:null;
        saving=Task.Run(()=>Package.Save(Home,song,chart,adjacent,speed,tape,token),token);
    }
    void CheckExport()
    {
        if(saving==null || !saving.IsCompleted) return;
        var task=saving; saving=null;
        saveCancel.Dispose(); saveCancel=null;
        if(task.IsCanceled) { message="Сохранение отменено"; return; }
        if(task.Status!=TaskStatus.RanToCompletion)
        {
            message="Ошибка сохранения. Проверь исходник и доступ к папке";
            return;
        }
        if(library)
        {
            bool exists=files.Exists(p=>p.FilePath==task.Result);
            ShowTab(0);
            item=Math.Max(0,files.FindIndex(p=>p.FilePath==task.Result));
            MoveItem(0);
            if(exists) { message="Все варианты уже сохранены   ·   "+Path.GetFileName(task.Result); return; }
        }
        message="Сохранено в "+(library?"Maps":"Replays")+"   ·   "+Path.GetFileName(task.Result);
    }
    void DrawLibrary()
    {
        view.Rect(0,0,1280,720,Ink,.56f);
        view.Box(116,34,1048,652,24,Paper);
        Brand(160,79);
        view.Text("Библиотека",390,79,22,Slate,true);
        view.Text("Назад    ○  /  Esc",1118,79,17,Ink,true,1);
        for(int i=0;i<4;i++)
        {
            view.Box(160+i*240,116,234,49,10,i==tab?Ink:Rail);
            view.Text(tabs[i]+(i==tab && i<2?"   "+Total:""),277+i*240,140,19,i==tab?Light:Ink,true,.5f);
        }
        string heading=tab==0?"Песня":tab==1?"Запись игры":tab==2?
            song.Name+"   /   "+Parts.Names[(int)part]+"   /   "+levels[level]+"   /   "+lanes+" дор.":"Действие";
        view.Text(heading,174,191,16,Slate,true,0,tab==2?384:450);
        if(tab==2)
        {
            view.Text("Очки",600,191,15,Slate,true,1);
            view.Text("Точность",746,191,15,Slate,true,1);
            view.Text("Серия",872,191,15,Slate,true,1);
            view.Text("Дата",1094,191,15,Slate,true,1);
        }
        else if(tab==3)
        {
            view.Text("DualSense",750,191,16,Slate,true,.5f);
            view.Text("Клавиатура",970,191,16,Slate,true,.5f);
        }
        else if(tab==0)
        {
            view.Text("Партии",551,191,15,Slate,true,.5f);
            view.Text("Сложности",702,191,15,Slate,true,.5f);
            view.Text("Дорожки",839,191,15,Slate,true,.5f);
            view.Text("Фон",962,191,15,Slate,true,.5f);
            view.Text("Время",1094,191,15,Slate,true,1);
        }
        else view.Text("Дата записи     /     Очки",1094,191,15,Slate,true,1);
        if(Total==0)
        {
            view.Text(tab==0?"Сохрани первую карту":tab==1?"Реплеев пока нет":"Нет результатов на этой карте",640,360,29,Ink,true,.5f);
            view.Text(tab==0?"Открой трек и нажми F5, чтобы сохранить все варианты":tab==1?
                "После игры нажми R2 или F5 на экране результатов":"Пройди трек до конца, чтобы попасть в таблицу",640,405,18,Slate,false,.5f);
        }
        for(int i=top;i<Math.Min(Total,top+8);i++)
        {
            float y=239+46*(i-top);
            bool active=i==item;
            int c=active?Light:Ink;
            view.Box(160,y-21,954,42,9,active?(capturing?Rust:Ink):i%2==0?Rail:Paper);
            if(tab==3)
            {
                view.Text(i==7?"Вернуть стандартные кнопки":i==6?"Овердрайв":(i<3?"Левая рука   ":"Правая рука   ")+(i%3+1),183,y,17,c,true);
                if(i<7)
                {
                    if(i<6) view.Glyph(i,421,y,8,c);
                    BindingIcon(i,750,y,10,c);
                    view.Text(keys[i].ToString(),970,y,17,c,true,.5f);
                }
            }
            else if(tab==2)
            {
                var s=scores[i];
                view.Text("#"+(i+1),184,y,18,active?Gold:Rust,true);
                view.Text(s[0],600,y,20,c,true,1);
                view.Text(s[1],746,y,17,c,true,1);
                view.Text(s[2],872,y,17,c,true,1);
                view.Text(s[3],1094,y,16,c,false,1);
            }
            else
            {
                var p=files[i];
                view.Text(p.Title,182,y,18,c,true,0,tab==0?303:352);
                if(tab==0)
                {
                    int count=0;
                    for(int j=0;j<4;j++) if((p.PartMask&(1<<j))!=0) count++;
                    view.Text(p.Complete?(count==4?"Все 4":count+" из 4"):"Старая карта",551,y,16,active?Gold:keysInk[0],true,.5f,123);
                    view.Text("Все 5",702,y,16,c,true,.5f);
                    view.Text("4 / 5 / 6",839,y,16,c,true,.5f);
                    view.Text(p.Complete?(p.Video?"Клип":"Аудио"):"—",962,y,16,c,false,.5f);
                    view.Text(TimeLabel(p.Frames/(double)Song.Rate),1094,y,16,c,true,1);
                    continue;
                }
                view.Text(Parts.Names[(int)p.Part],551,y,16,active?Gold:keysInk[0],true);
                view.Text(levels[p.Level],685,y,16,c,true);
                view.Text(p.Lanes+" дор.",799,y,16,c,false);
                view.Text(File.GetLastWriteTime(p.FilePath).ToString("dd.MM  HH:mm"),923,y,15,c,false,.5f);
                view.Text(p.Replay.Score+" очк.",1094,y,16,c,true,1,100);
            }
        }
        if(Total>8) view.Box(1121,216+368f*top/Total,4,368f*8/Total,2,Rust);
        if(tab==0)
        {
            view.Box(160,596,370,48,10,Rust);
            view.Glyph(3,188,620,8,Light);
            view.Text("Сохранить все варианты    F5",213,619,17,Light,true);
        }
        view.Text(tab==2?"До 50 результатов для текущей раскладки":tab==3?"× / Enter    Назначить     ·     Повтор кнопки меняет их местами":
            "↑ ↓    Выбор       × / Enter    "+(tab==0?"Открыть":"Смотреть")+"       L1 / R1    Раздел",1110,619,16,Ink,true,1,570);
        view.Text(message!=""?message:tab==0?"В файл карты входит исходная песня или клип. Делись только с разрешения правообладателя.":
            tab==1?"Файлы .prreplay хранятся в Replays. Просмотр не меняет рекорды.":tab==3?"Назначения действуют в игре. Options и Esc всегда ставят игру на паузу.":"",160,660,15,Slate,true,0,960);
    }
}
