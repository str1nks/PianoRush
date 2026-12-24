#if PORTABLE
using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;

internal static class Bundle
{
    internal static string Root;
    internal static void Prepare()
    {
        var asm=Assembly.GetExecutingAssembly();
        string id=Array.Find(asm.GetManifestResourceNames(),s=>s.StartsWith("Bundle-",StringComparison.Ordinal));
        var parent=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PianoRush");
        Root=Path.Combine(parent,id);
        if(Directory.Exists(Root)) return;
        var temp=Path.Combine(parent,Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            using(var data=asm.GetManifestResourceStream(id))
            using(var zip=new ZipArchive(data,ZipArchiveMode.Read))
            foreach(var entry in zip.Entries)
            {
                string file=Path.GetFullPath(Path.Combine(temp,entry.FullName));
                if(!file.StartsWith(temp+"\\",StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                using(var input=entry.Open())
                using(var output=File.Open(file,FileMode.CreateNew,FileAccess.Write))
                    input.CopyTo(output);
            }
            try { Directory.Move(temp,Root); }
            catch(IOException) { if(!Directory.Exists(Root)) throw; }
        }
        finally { if(Directory.Exists(temp)) Directory.Delete(temp,true); }
    }
}
#endif
