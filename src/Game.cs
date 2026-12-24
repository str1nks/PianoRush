using System;
using System.IO;
using System.Windows.Forms;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Collections.Generic;

internal sealed partial class Game : Form
{
    internal enum Mode { Loading, Menu, Play, Pause, Result, Calibrate }
    Mode mode = Mode.Loading;
    Song song;
    Chart chart;
    Run run;
    Playback audio;
    Video video;
    double audioTime;
    DualSense pad;
    Canvas view;
    CancellationTokenSource cancel;
    Task<Song> loading;
    volatile string status = "";
    string error = "", notice = "";
    double noticeUntil;
    int lanes=5, level=1, shift, selection;
    Part part;
    enum Vibration { Off, Normal, Dynamic, Events, HD }
    Vibration vibration=Vibration.HD;
    readonly double[] nextGrip=new double[6];
    void Contact(Note n,bool end)
    {
        int side=n.Button/3;
        if(n.Long) nextGrip[n.Button]=n.Time+.09;
        if(vibration!=Vibration.HD) return;
        if(end) pad.Feel(Touch.End,side);
        else if(run.Special(n)) pad.Feel(Touch.Silver,side);
        else pad.Feel(Touch.Strike,side,66+Math.Min(40,n.Strength/3));
    }
    bool adjacent;
    int speed=1;
    static readonly double[] speeds={.8,1,1.2};
    double playTime, previewStart, resumeUntil;
    int padHeld, keysHeld;
    readonly HashSet<Keys> pressed = new HashSet<Keys>();
    static readonly string[] levels = {"Легко","Норма","Сложно","Эксперт","Мастер"};
    bool quitting, picking, fullscreen, inputDirty;
    Rectangle windowed;
    FormWindowState lastState;

    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);

    [STAThread]
    static void Main(string[] args)
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        try {
#if PORTABLE
            if(Bundle.Relocate(args)) return;
            Bundle.Prepare(args.Length>0 && args[0]=="--verify-package");
            foreach(string folder in new[]{"Maps","Replays","records"})
                Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,folder));
            if(args.Length>0 && args[0]=="--verify-package") return;
#endif
            using (var game = new Game()) game.StartLoop(args.Length == 0 ? null : args[0]);
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "PianoRush",MessageBoxButtons.OK,MessageBoxIcon.Error); }
    }

    protected override CreateParams CreateParams
    {
        get { var p = base.CreateParams; p.ClassStyle |= 0x20; return p; }
    }

    internal Game()
    {
        Text = "PianoRush";
        SetStyle(ControlStyles.Opaque|ControlStyles.AllPaintingInWmPaint|ControlStyles.UserPaint,true);
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.FromArgb(12,21,21);
        var bounds = Screen.PrimaryScreen.WorkingArea;
        int w = Math.Min(1440,Math.Min(bounds.Width-80,(bounds.Height-95)*16/9));
        ClientSize = new Size(w,w*9/16);
        MinimumSize = new Size(800,490);
        StartPosition=FormStartPosition.CenterScreen;
        KeyPreview=true;
        AllowDrop=true;
    }

    void StartLoop(string path)
    {
        timeBeginPeriod(1);
        try
        {
            LoadSettings(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"PianoRush.settings"));
            pad = new DualSense();
            Show();
            view = new Canvas(Handle);
            Import(path);
            double frameAt = 0;
            while (!quitting)
            {
                Application.DoEvents();
                if (quitting || IsDisposed) break;
                Drain();
                double now = TimerQ.Now;
                if (!inputDirty && now < frameAt) { Thread.Sleep(1); continue; }
                inputDirty=false;
                TickGame(now);
                if (WindowState != FormWindowState.Minimized)
                {
                    Render(now);
                    view.Present();
                }
                frameAt = now + (WindowState == FormWindowState.Minimized ? 0.1 : mode==Mode.Play ? 1.0/240 : 1.0/60);
            }
        }
        finally
        {
            if (cancel!=null) cancel.Cancel();
            StopAudio();
            if(saving!=null) { try { saving.Wait(); } catch(AggregateException) {} }
            if(loading!=null && loading.Status==TaskStatus.RanToCompletion) Package.Cleanup(loading.Result);
            Package.Cleanup(song);
            SaveSettings();
            if (pad!=null) pad.Dispose();
            if (view!=null) view.Dispose();
            timeEndPeriod(1);
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        quitting = true;
        base.OnFormClosing(e);
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        if (pad != null) pad.Enabled = true;
        if(mode==Mode.Menu && audio!=null && !previewMuted) audio.Pause(false);
    }

    protected override void OnDeactivate(EventArgs e)
    {
        if (pad != null) { pad.Enabled = false; pad.Silence(); }
        draggingVolume=false;
        pressed.Clear(); keysHeld=padHeld=0;
        if (mode == Mode.Play) PauseGame();
        if (mode == Mode.Menu && audio!=null) audio.Pause(true);
        if (mode == Mode.Calibrate && audio!=null) OpenMenu();
        base.OnDeactivate(e);
    }

    void Import(string path)
    {
        if (mode == Mode.Play || loading != null || saving!=null) return;
        library=capturing=watching=false;
        StopAudio();
        mode = Mode.Loading;
        error="";
        status="Подготовка";
        cancel = new CancellationTokenSource();
        var token = cancel.Token;
        loading = Task.Run(() => Song.Load(path,token,s => status=s), token);
    }

    void PickFile()
    {
        if (picking || mode != Mode.Menu) return;
        picking=true;
        using (var dialog = new OpenFileDialog())
        {
            dialog.Title="Открыть музыку, клип, карту или реплей";
            const string sound="*.mp3;*.wav;*.flac;*.ogg;*.opus;*.m4a;*.aac;*.wma;*.aif;*.aiff";
            const string movies="*.mp4;*.webm;*.mov;*.mkv;*.m4v;*.avi;*.wmv;*.mpg;*.mpeg;*.ts;*.m2ts;*.flv";
            dialog.Filter="Все треки и карты|*.prmap;*.prreplay;"+sound+";"+movies+"|Карты и реплеи|*.prmap;*.prreplay"+"|Видео|"+movies+"|Музыка|"+sound+"|Все файлы|*.*";
            if (dialog.ShowDialog(this)==DialogResult.OK) Import(dialog.FileName);
        }
        picking=false;
    }

    protected override void OnDragEnter(DragEventArgs e)
    {
        if ((mode == Mode.Menu || mode == Mode.Result) && e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect=DragDropEffects.Copy;
    }
    protected override void OnDragDrop(DragEventArgs e)
    {
        string[] paths=e.Data.GetData(DataFormats.FileDrop) as string[];
        if(paths!=null && paths.Length>0) Import(paths[0]);
    }

    void Rebuild()
    {
        chart=Package.MakeChart(song,lanes,level,adjacent,part);
        previewStart = TimerQ.Now;
    }
    void ChoosePart(int index)
    {
        part=(Part)((index+4)%4);
        selection=-1;
        error="";
        Rebuild();
    }
    void StopAudio()
    {
        if(pad!=null) pad.Silence();
        if(clickPlayer!=null) { clickPlayer.Dispose(); clickPlayer=null; }
        if(audio!=null) { audio.Dispose(); audio=null; }
        if(video!=null) { video.Dispose(); video=null; }
    }
    void StartSong(bool replay=false)
    {
        if(chart==null || chart.Notes.Count == 0) return;
        StopAudio();
        run = new Run(chart,speeds[speed]);
        watching=replay;
        message="";
        cursor=replayHeld=0;
        if(watching) replayOffset=song.Package.Replay.Shift*.001;
        else
        {
            run.Recording=new Tape{Shift=shift};
            run.Milestone=Milestone;
            run.Contact=Contact;
        }
        PrepareClicks();
        run.OnHit=HitClick;
        LoadRecord();
        mode=Mode.Play;
        error=notice="";
        audioTime=playTime=-Playback.Lead;
        boost=0;
        lightTime=playTime;
        resumeUntil=-10;
        if(song.Movie!=null && clipEnabled) video=new Video(song.Movie);
        audio=new Playback(song,volume);
    }
    void OpenMenu()
    {
        StopAudio();
        mode=Mode.Menu;
        watching=false;
        calibration=null;
        notice="";
        run=null;
        previewStart=TimerQ.Now;
        if(song!=null && song.Imported)
        {
            audio=new Playback(song,volume,0,true);
            if(previewMuted || !pad.Enabled) audio.Pause(true);
        }
    }
    void PauseGame()
    {
        if (mode==Mode.Play) { audio.Pause(true); pad.Silence(); mode=Mode.Pause; }
        else if (mode==Mode.Pause)
        {
            resumeUntil=playTime+.24;
            audio.Pause(false); mode=Mode.Play;
        }
    }
    void SelectRow(int direction)
    {
        do { selection=(selection+labels.Length+2+direction)%(labels.Length+1)-1; }
        while(selection==2 && lanes==6);
    }
    void Change(int dir)
    {
        if (selection==-1) { ChoosePart((int)part+dir); return; }
        if (selection==0) { level=(level+dir+levels.Length)%levels.Length; Rebuild(); }
        if (selection==1) { lanes=4+(lanes-4+dir+3)%3; Rebuild(); }
        if (selection==2 && lanes!=6) { adjacent=!adjacent; Rebuild(); }
        if (selection==3) speed=(speed+dir+3)%3;
        if (selection==4) SetVolume(volume+dir*5);
        if (selection==5) SetClickVolume(clickVolume+dir*5);
        if (selection==6) Adjust(dir);
        if (selection==7) ToggleVibration(dir);
    }
    void Adjust(int dir)
    {
        if(watching) return;
        int oldShift=shift;
        shift = Math.Max(-300,Math.Min(300,shift+dir*5));
        if(run!=null && shift!=oldShift) run.Timing.Reset();
        if(run!=null) run.MoveClock((oldShift-shift)*.001);
        settingsDirty=true;
        notice = "Сдвиг   " + Signed(shift)+" мс";
        noticeUntil = TimerQ.Now+1.4;
    }
    static string Signed(int value) { return (value>0 ? "+" : "") + value; }
    void TickGame(double now)
    {
        CheckExport();
        CheckVibration(now);
        if(clickPlayer!=null && clickPlayer.Error!=null)
        {
            clickPlayer.Dispose(); clickPlayer=null;
            Notify("Звук попаданий недоступен");
        }
        if((mode==Mode.Menu || mode==Mode.Pause || mode==Mode.Result) && !draggingVolume) SaveSettings();
        if (loading!=null && loading.IsCompleted)
        {
            var task = loading;
            loading = null;
            bool cancelledImport=cancel.IsCancellationRequested;
            cancel.Dispose(); cancel=null;
            if (task.Status == TaskStatus.RanToCompletion && !cancelledImport)
            {
                Package.Cleanup(song);
                song=task.Result;
                previewMuted=false;
                var p=song.Package;
                if(p!=null)
                {
                    if(!p.Complete)
                    {
                        level=p.Level; part=p.Part; lanes=p.Lanes; adjacent=p.Adjacent; speed=p.Speed;
                    }
                    else if(p.Layout(part,level,lanes,adjacent).Count==0)
                    {
                        for(int i=0;i<4;i++)
                            if(p.Layout((Part)i,level,lanes,adjacent).Count>0) { part=(Part)i; break; }
                    }
                    Rebuild();
                    if(p.Replay!=null) StartSong(true);
                    else { OpenMenu(); Notify("Карта открыта   ·   Выбери партию, сложность и дорожки"); }
                    return;
                }
                if(song.Music.Tracks[(int)part].Count==0 && song.Music.Tracks[0].Count>0) part=Part.Rhythm;
                Rebuild();
            }
            else if(task.Status==TaskStatus.RanToCompletion) Package.Cleanup(task.Result);
            else if(task.IsFaulted) error=task.Exception.GetBaseException().Message;
            if (song==null)
            {
                string message=error;
                Import(null);
                error=message;
                return;
            }
            OpenMenu();
        }
        if (audio==null) return;
        if (audio.Error!=null)
        {
            error=audio.Error;
            if(mode==Mode.Menu) StopAudio(); else OpenMenu();
            return;
        }
        if(mode==Mode.Calibrate)
        {
            if(calibration.Update(audio.At(now))) StopAudio();
            return;
        }
        if (mode!=Mode.Play) return;
        audioTime=audio.At(now);
        if(watching)
            song.Package.Replay.Play(run,audioTime,ref cursor,ref replayHeld,ref replayOffset);
        playTime=audioTime-(watching?replayOffset:shift*.001);
        if(video!=null && video.Failed)
        {
            video.Dispose();
            video=null;
            Notify("Клип недоступен");
        }
        if(!watching && playTime>=resumeUntil)
            for(int b=0;b<6;b++)
                if(run.Active[b]!=null && ((padHeld|keysHeld)&(1<<b))==0) run.Release(b,playTime);
        if(!watching)
        {
            if(run.Recording!=null) run.Recording.Add(13,playTime);
            run.Expire(playTime);
            if(vibration==Vibration.HD && playTime>=resumeUntil)
                for(int b=0;b<6;b++)
                    if(run.Active[b]!=null && playTime>=nextGrip[b] && playTime<run.Active[b].End-.055)
                    {
                        pad.Feel(Touch.Grip,b/3);
                        nextGrip[b]=playTime+.105;
                    }
        }
        if (playTime>Math.Max(song.Duration+.65,run.LastEnd+Intermission.Settle+Intermission.Fold+.06)) FinishSong();
    }
    void PadHand(int bits,int old,int mask,double time)
    {
        int b=run.Resolve(bits&mask,time);
        if(b<0) return;
        // Ignore the spare direction produced when rolling through a diagonal.
        if((old&padHeld&mask)!=0 && (padHeld&mask)!=(1<<b))
        {
            bool expected=false;
            for(int i=run.First;i<chart.Notes.Count && chart.Notes[i].Time<=time+chart.Window;i++)
                if(!run.Done[i] && chart.Notes[i].Button==b && chart.Notes[i].Time>=time-chart.Window) expected=true;
            if(!expected) return;
        }
        if(!run.Press(b,time,time>=resumeUntil)) return;
        if(vibration==Vibration.Normal) pad.Hit();
        else if(vibration==Vibration.Dynamic && run.HitStrength>0)
            pad.Hit(25+run.HitStrength/3,run.HitStrength);
    }
    void Drain()
    {
        DualSense.Change change;
        while(pad.Events.TryDequeue(out change))
        {
            int old=padHeld;
            padHeld=MapPad(change.Held);
            inputDirty=true;
            if(change.Lost)
            {
                if(mode==Mode.Play) PauseGame();
                if(mode==Mode.Calibrate && audio!=null) OpenMenu();
                continue;
            }
            if (!pad.Enabled) continue;
            int bits=change.Pressed;
            if(saving!=null) { if((bits&32)!=0) saveCancel.Cancel(); continue; }
            if(bits==0 && library) continue;
            if(library) { LibraryInput(Keys.None,bits); continue; }
            if(mode==Mode.Menu && (bits&(1<<DualSense.L2))!=0) { ShowTab(0); continue; }
            if(mode==Mode.Result && (bits&(1<<DualSense.R2))!=0) { Export(true); continue; }
            if(mode==Mode.Calibrate)
            {
                if((bits&32)!=0) OpenMenu();
                else if((bits&8)!=0 && calibration.Finished) BeginCalibration();
                else if((bits&(1<<DualSense.Options))!=0) ApplyCalibration();
                else if((bits&(1<<DualSense.Cross))!=0) TapCalibration(change.When);
                continue;
            }
            if(mode==Mode.Play || mode==Mode.Pause)
            {
                if((bits&(1<<DualSense.L2))!=0 && (mode==Mode.Pause || Array.IndexOf(bindings,DualSense.L2)<0)) SetVolume(volume-5);
                if(mode==Mode.Pause && (bits&(1<<DualSense.R2))!=0) SetVolume(volume+5);
            }
            if(mode==Mode.Play)
            {
                if((bits & (1<<DualSense.Options))!=0) { PauseGame(); continue; }
                if(watching) continue;
                double time=audio.At(change.When)-shift*.001;
                if((bits & (1<<bindings[6]))!=0) ActivateMaster(time);
                bits=MapPad(bits);
                int released=old & ~(padHeld|keysHeld);
                for(int b=0;b<6;b++) if((released&(1<<b))!=0) run.Release(b,time);
                if((bits&7)!=0) PadHand(bits,old,7,time);
                if((bits&56)!=0) PadHand(bits,old,56,time);
            }
            else if(mode==Mode.Menu)
            {
                if((bits & (1<<DualSense.Cross))!=0) StartSong();
                else if((bits & 8)!=0) BeginCalibration();
                else if((bits & (1<<DualSense.Options))!=0) TestVibration();
                else if((bits & 16)!=0) PickFile();
                else if((bits & (1<<DualSense.R2))!=0) TogglePreview();
                else if((bits & (1<<DualSense.L1))!=0) ChoosePart((int)part-1);
                else if((bits & (1<<DualSense.R1))!=0) ChoosePart((int)part+1);
                else if((bits & 2)!=0) SelectRow(-1);
                else if((bits & (1<<DualSense.Down))!=0) SelectRow(1);
                else if((bits & 1)!=0) Change(-1);
                else if((bits & 4)!=0) Change(1);
            }
            else if(mode==Mode.Loading) { if((bits & 32)!=0 && song!=null) cancel.Cancel(); }
            else if(mode==Mode.Pause && (bits&(1<<DualSense.L1))!=0) SetClickVolume(clickVolume-5);
            else if(mode==Mode.Pause && (bits&(1<<DualSense.R1))!=0) SetClickVolume(clickVolume+5);
            else if(mode==Mode.Pause && (bits&16)!=0) ToggleClip();
            else if(mode==Mode.Pause && (bits&5)!=0) AdjustDim((bits&1)!=0?-1:1);
            else if(mode==Mode.Pause && (bits&2)!=0) Adjust(1);
            else if(mode==Mode.Pause && (bits&(1<<DualSense.Down))!=0) Adjust(-1);
            else if(mode==Mode.Result && (bits&16)!=0) ToggleAdvice();
            else if((bits & 32)!=0) OpenMenu();
            else if((bits & 8)!=0) StartSong(watching);
            else if((bits & ((1<<DualSense.Cross)|(1<<DualSense.Options)))!=0)
            {
                if(mode==Mode.Pause) PauseGame(); else StartSong(watching);
            }
        }
    }

    protected override bool IsInputKey(Keys keyData)
    {
        Keys key=keyData & Keys.KeyCode;
        if((key>=Keys.Left && key<=Keys.Down) || key==Keys.Tab) return true;
        return base.IsInputKey(keyData);
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        Keys k=e.KeyCode;
        if(!pressed.Add(k)) return;
        inputDirty=true;
        if(k==Keys.F11) { ToggleFullscreen(); return; }
        if(saving!=null) { if(k==Keys.Escape) saveCancel.Cancel(); return; }
        if(library) { LibraryInput(k,0); return; }
        if(mode==Mode.Menu && k==Keys.F2) { ShowTab(0); return; }
        if(mode==Mode.Menu && k==Keys.F5) { Export(false); return; }
        if(mode==Mode.Result && k==Keys.F5) { Export(true); return; }
        int b=Array.IndexOf(keys,k);
        if(mode==Mode.Play && !watching && b>=0)
        {
            double time=audio.At(TimerQ.Now)-shift*.001;
            if(b==6) ActivateMaster(time);
            else
            {
                keysHeld|=1<<b;
                if(Array.IndexOf(chart.Buttons,b)>=0) run.Press(b,time,time>=resumeUntil);
            }
            return;
        }
        if(mode==Mode.Loading) { if(k==Keys.Escape && song!=null) cancel.Cancel(); return; }
        if(mode==Mode.Calibrate)
        {
            if(k==Keys.Escape) OpenMenu();
            else if(k==Keys.Space) TapCalibration(TimerQ.Now);
            else if(k==Keys.Enter) ApplyCalibration();
            else if(k==Keys.R && calibration.Finished) BeginCalibration();
            return;
        }
        if((mode==Mode.Play || mode==Mode.Pause) && (k==Keys.Up || k==Keys.Down))
        { SetVolume(volume+(k==Keys.Up?5:-5)); return; }
        if(mode==Mode.Pause && (k==Keys.Left || k==Keys.Right)) { AdjustDim(k==Keys.Left?-1:1); return; }
        if(mode==Mode.Pause && k==Keys.B) { ToggleClip(); return; }
        if(mode==Mode.Pause && (k==Keys.Oemcomma || k==Keys.OemPeriod))
        { SetClickVolume(clickVolume+(k==Keys.Oemcomma?-5:5)); return; }
        if(mode==Mode.Result && k==Keys.C) { ToggleAdvice(); return; }
        if(k==Keys.OemMinus || k==Keys.Subtract) { Adjust(-1); return; }
        if(k==Keys.Oemplus || k==Keys.Add) { Adjust(1); return; }
        if(k==Keys.V) { ToggleVibration(); return; }
        if(mode==Mode.Menu)
        {
            if(k==Keys.Enter || k==Keys.Space) StartSong();
            else if(k==Keys.C) BeginCalibration();
            else if(k==Keys.T) TestVibration();
            else if(k==Keys.O) PickFile();
            else if(k==Keys.P) TogglePreview();
            else if(k==Keys.Tab) ChoosePart((int)part+(e.Shift?-1:1));
            else if(k==Keys.Up) SelectRow(-1);
            else if(k==Keys.Down) SelectRow(1);
            else if(k==Keys.Left) Change(-1);
            else if(k==Keys.Right) Change(1);
            else if(k==Keys.Escape) Close();
        }
        else if(mode==Mode.Play)
        {
            if(k==Keys.Escape || k==Keys.Space) PauseGame();
        }
        else if(k==Keys.Escape) OpenMenu();
        else if(k==Keys.R || mode==Mode.Result && (k==Keys.Enter || k==Keys.Space)) StartSong(watching);
        else if(k==Keys.Enter || k==Keys.Space) PauseGame();
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        pressed.Remove(e.KeyCode);
        inputDirty=true;
        int b=Array.IndexOf(keys,e.KeyCode);
        if(b>=0) keysHeld &= ~(1<<b);
        if(mode==Mode.Play && !watching && b>=0 && b<6 && (padHeld&(1<<b))==0)
            run.Release(b,audio.At(TimerQ.Now)-shift*.001);
    }

    void ToggleFullscreen()
    {
        if(!fullscreen)
        {
            var screen=Screen.FromControl(this);
            lastState=WindowState;
            WindowState=FormWindowState.Normal;
            windowed=Bounds;
            FormBorderStyle=FormBorderStyle.None;
            Bounds=screen.Bounds;
        }
        else
        {
            FormBorderStyle=FormBorderStyle.Sizable;
            Bounds=windowed;
            WindowState=lastState;
        }
        fullscreen=!fullscreen;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button!=MouseButtons.Left) return;
        double scale=Math.Min(ClientSize.Width/1280.0,ClientSize.Height/720.0);
        double x=(e.X-ClientSize.Width*0.5)/scale+640;
        double y=(e.Y-ClientSize.Height*0.5)/scale+360;
        if(saving!=null) return;
        if(library) { LibraryClick(x,y); return; }
        if(mode==Mode.Menu && x>=708 && x<=1252 && y>=33 && y<=91)
        {
            if(x<901) ShowTab(0);
            else if(x<1084) ShowTab(2);
            else ShowTab(3);
            return;
        }
        if(mode==Mode.Menu && x>=708 && x<=1252 && y>=98 && y<151) { Export(false); return; }
        if(mode==Mode.Result && y>=533 && y<=572 && x>=418 && x<=862) { Export(true); return; }
        if(mode==Mode.Menu && x>=64 && x<=636)
        {
            if(y>=115 && y<=182 && x>=445) PickFile();
            else if(y>=166 && y<=208 && x>=306 && x<=562) TogglePreview();
            else if(y>=213 && y<260 && x>=174) ChoosePart(Math.Min(3,(int)((x-174)/115)));
            else if(y>=574 && y<=630) StartSong();
            else if(y>=MenuTop && y<MenuTop+labels.Length*RowHeight)
            {
                int row=(int)((y-MenuTop)/RowHeight);
                if(row==2 && lanes==6) return;
                selection=row;
                if((selection<=1 || selection==3) && x>=282)
                {
                    int option=Math.Min(2,(int)((x-282)/118));
                    if(selection==3) speed=option;
                    else
                    {
                        if(selection==0) level=Math.Min(levels.Length-1,(int)((x-282)*levels.Length/354)); else lanes=option+4;
                        Rebuild();
                    }
                }
                else if(selection==2 && x>=282) { adjacent=x>=457; Rebuild(); }
                else if((selection==4 || selection==5) && x>=282 && x<=562)
                { draggingVolume=true; dragRow=selection; Slider(x); }
                else if(selection==6 && x>=445) BeginCalibration();
                else if(selection==6 && x>=282) Adjust(x<360 ? -1 : 1);
                else if(selection==7 && x>=445) TestVibration();
                else if(selection==7 && x>=282) ToggleVibration(x<360?-1:1);
            }
        }
        else if(mode==Mode.Calibrate && x>=395 && x<=885)
        {
            if(y>=584 && y<=652) OpenMenu();
            else if(calibration.Finished && y>=498 && y<=552) BeginCalibration();
            else if(y>=426 && y<=484) ApplyCalibration();
        }
        else if(mode==Mode.Play && y<78 && x>=1082) PauseGame();
        else if(mode==Mode.Pause && y>=358 && y<402 && x>=650 && x<=932)
            SetClickVolume(clickVolume+(x<791?-5:5));
        else if(mode==Mode.Pause && song.Movie!=null && x>=390 && x<=890 && y>=305 && y<355)
        {
            if(x<575) ToggleClip();
            else AdjustDim(x<735?-1:1);
        }
        else if((mode==Mode.Pause || mode==Mode.Result) && x>=418 && x<=862)
        {
            if(y>=412 && y<472) { if(mode==Mode.Pause) PauseGame(); else StartSong(watching); }
            else if(y>=478 && y<=530) OpenMenu();
            else if(y>=536 && y<=590 && mode==Mode.Pause) StartSong(watching);
            else if(y>=594 && y<=648 && mode==Mode.Result) ToggleAdvice();
        }
    }
}
