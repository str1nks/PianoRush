#if PORTABLE
using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Windows.Forms;

internal static class Bundle
{
    internal static string Root;
    internal static bool Relocate(string[] args)
    {
        string exe=Assembly.GetExecutingAssembly().Location;
        var here=new DirectoryInfo(Path.GetDirectoryName(exe));
        if(String.Equals(here.Name,"PianoRush",StringComparison.OrdinalIgnoreCase)) return false;
        string target=Path.Combine(here.FullName,"PianoRush");
        Directory.CreateDirectory(target);
        string next=Path.Combine(target,"PianoRush.exe");
        if(File.Exists(next)) throw new IOException("В папке PianoRush уже есть игра. Запусти её или перемести старую версию перед обновлением.");
        string arg=args.Length==0?"":args[0]=="--verify-package"?args[0]:"\""+Path.GetFullPath(args[0])+"\"";
        File.Move(exe,next);
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(next,arg)
                {WorkingDirectory=target,UseShellExecute=false});
        }
        catch { File.Move(next,exe); throw; }
        return true;
    }

    internal static void Prepare(bool silent)
    {
        var asm=Assembly.GetExecutingAssembly();
        string id=Array.Find(asm.GetManifestResourceNames(),s=>s.StartsWith("Bundle-",StringComparison.Ordinal));
        var parent=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Data");
        Root=Path.Combine(parent,id);
        if(Directory.Exists(Root)) return;
        if(silent) { Extract(asm,id,parent,null); return; }
        using(var window=new Form { Text="PianoRush",Width=470,Height=138,
            FormBorderStyle=FormBorderStyle.FixedDialog,StartPosition=FormStartPosition.CenterScreen,ControlBox=false })
        using(var progress=new ProgressBar {Left=24,Top=58,Width=408,Height=14,Maximum=100})
        {
            window.Controls.Add(new Label {Left=24,Top=23,Width=412,Text="Первый запуск. Распаковываю компоненты в PianoRush…"});
            window.Controls.Add(progress);
            window.Show();
            window.Refresh();
            Extract(asm,id,parent,progress);
        }
    }

    static void Extract(Assembly asm,string id,string parent,ProgressBar progress)
    {
        var temp=Path.Combine(parent,Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            using(var data=asm.GetManifestResourceStream(id))
            using(var zip=new ZipArchive(data,ZipArchiveMode.Read))
            {
                long total=0,done=0;
                foreach(var entry in zip.Entries) total+=entry.Length;
                byte[] buffer=new byte[131072];
                foreach(var entry in zip.Entries)
                {
                    string file=Path.GetFullPath(Path.Combine(temp,entry.FullName));
                    if(!file.StartsWith(temp+"\\",StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    using(var input=entry.Open())
                    using(var output=File.Open(file,FileMode.CreateNew,FileAccess.Write))
                    {
                        int n;
                        while((n=input.Read(buffer,0,buffer.Length))>0)
                        {
                            output.Write(buffer,0,n);
                            done+=n;
                            if(progress!=null && 100*done/total>progress.Value)
                            {
                                progress.Value=(int)(100*done/total);
                                Application.DoEvents();
                            }
                        }
                    }
                }
            }
            try { Directory.Move(temp,Root); }
            catch(IOException) { if(!Directory.Exists(Root)) throw; }
        }
        finally { if(Directory.Exists(temp)) Directory.Delete(temp,true); }
    }
}
#endif
