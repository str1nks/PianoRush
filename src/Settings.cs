using System;
using System.IO;
using System.Windows.Forms;

internal sealed partial class Game
{
    int volume=100;
    int clickVolume=35;
    int clipDim=30;
    bool clipEnabled=true, previewMuted;
    bool settingsDirty, draggingVolume;
    string settingsPath;
    double testingUntil;
    int testCount;

    void LoadSettings(string path)
    {
        settingsPath=path;
        try
        {
            if(!File.Exists(path)) return;
            foreach(string row in File.ReadAllLines(path))
            {
                string[] pair=row.Split('=');
                int number;
                if(pair.Length!=2 || !Int32.TryParse(pair[1],out number)) continue;
                if(pair[0]=="volume" && number>=0 && number<=100) volume=number;
                if(pair[0]=="click" && number>=0 && number<=100) clickVolume=number;
                if(pair[0]=="shift" && number>=-300 && number<=300) shift=number;
                if(pair[0]=="vibration" && number>=0 && number<vibrationNames.Length) vibration=(Vibration)number;
                if(pair[0]=="dim" && number>=0 && number<=100) clipDim=number;
                if(pair[0]=="video" && (number==0 || number==1)) clipEnabled=number==1;
                for(int i=0;i<7;i++)
                {
                    if(pair[0]=="pad"+i && number>=0 && number<=12 && number!=DualSense.Options)
                        SwapBinding(bindings,i,number);
                    if(pair[0]=="key"+i && ValidKey((Keys)number)) SwapBinding(keys,i,(Keys)number);
                }
            }
        }
        catch(IOException) {}
        catch(UnauthorizedAccessException) {}
    }
    void SaveSettings()
    {
        if(!settingsDirty || settingsPath==null) return;
        settingsDirty=false;
        try
        {
            var rows=new System.Collections.Generic.List<string>{"volume="+volume,"shift="+shift,"vibration="+(int)vibration,
                "dim="+clipDim,"video="+(clipEnabled?1:0),"click="+clickVolume};
            for(int i=0;i<7;i++) { rows.Add("pad"+i+"="+bindings[i]); rows.Add("key"+i+"="+(int)keys[i]); }
            File.WriteAllLines(settingsPath,rows);
            return;
        }
        catch(IOException) {}
        catch(UnauthorizedAccessException) {}
        Notify("Не удалось сохранить настройки на диск");
    }

    void Notify(string message)
    {
        notice=message;
        noticeUntil=TimerQ.Now+2.2;
    }
    void SetVolume(int value)
    {
        volume=Math.Max(0,Math.Min(100,value));
        if(audio!=null) audio.Volume=volume;
        settingsDirty=true;
        if(mode==Mode.Play) Notify("Музыка    "+volume+"%");
    }
    void TogglePreview()
    {
        if(mode!=Mode.Menu || audio==null) return;
        previewMuted=!previewMuted;
        audio.Pause(previewMuted);
    }
    void ToggleClip()
    {
        if(mode!=Mode.Pause || song.Movie==null) return;
        clipEnabled=!clipEnabled;
        settingsDirty=true;
        if(video!=null) { video.Dispose(); video=null; }
        if(clipEnabled) video=new Video(song.Movie,audioTime);
    }
    void AdjustDim(int dir)
    {
        if(mode!=Mode.Pause || song.Movie==null) return;
        if(!clipEnabled) ToggleClip();
        clipDim=Math.Max(0,Math.Min(100,clipDim+10*dir));
        settingsDirty=true;
    }
    static readonly string[] vibrationNames={"Выкл","Обычная","Динамика","События","HD"};
    string VibrationName { get { return vibrationNames[(int)vibration]; } }
    void ToggleVibration(int direction=1)
    {
        testingUntil=0;
        vibration=(Vibration)(((int)vibration+direction+vibrationNames.Length)%vibrationNames.Length);
        settingsDirty=true;
        pad.Silence();
        if(vibration==Vibration.HD) { Notify("HD   ·   Options / T    Проверить левую и правую рукоятки"); return; }
        Notify(vibration==Vibration.Events ? "Вибрация при включении овердрайва и потере серии 25+" : "Вибрация    "+VibrationName);
    }
    void TestVibration()
    {
        if(!pad.FeedbackAvailable) { Notify("Подключи DualSense для проверки"); return; }
        testCount=pad.FeedbackCount;
        testingUntil=TimerQ.Now+.85;
        if(vibration==Vibration.HD) pad.Feel(Touch.Test);
        else pad.Hit(160);
        Notify("Проверка вибрации…");
    }
    void CheckVibration(double now)
    {
        if(testingUntil==0) return;
        if(mode!=Mode.Menu) { testingUntil=0; return; }
        if(pad.FeedbackCount!=testCount) Notify(vibration==Vibration.HD?"HD   ·   Левая → правая → обе   ·   Отправлено":"Тестовый импульс отправлен");
        else if(vibration==Vibration.HD && pad.FeedbackFailed && now>testingUntil-.45)
            Notify(pad.Connection.Contains("USB")?"Проверь звуковое устройство DualSense, 4 канала, 48 кГц":"Нет связи HD. Переподключи DualSense или выбери «Динамика»");
        else if(now>=testingUntil) Notify("Нет ответа от DualSense. Повтори тест.");
        else return;
        testingUntil=0;
    }

    const int VolumeLeft=300, VolumeWidth=245;
    const int MenuTop=257, RowHeight=39;
    int dragRow;
    void Slider(double x)
    {
        int value=(int)Math.Round((x-VolumeLeft)*100/VolumeWidth);
        if(dragRow==5) SetClickVolume(value);
        else SetVolume(value);
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if(draggingVolume && mode==Mode.Menu && (e.Button&MouseButtons.Left)!=0)
            Slider((e.X-ClientSize.Width*.5)/Math.Min(ClientSize.Width/1280.0,ClientSize.Height/720.0)+640);
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        if(e.Button==MouseButtons.Left) draggingVolume=false;
    }
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if(library) { MoveItem(-Math.Sign(e.Delta)); return; }
        if(mode==Mode.Menu && selection==5)
            SetClickVolume(clickVolume+5*Math.Sign(e.Delta));
        else if(mode==Mode.Menu || mode==Mode.Play || mode==Mode.Pause)
            SetVolume(volume+5*Math.Sign(e.Delta));
    }
}
