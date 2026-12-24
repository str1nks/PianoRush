using System;
using System.IO;
using System.Threading;

// One short mono one-shot. The UI only sets a flag. Decoding, device setup
// and buffer allocation all happen before the first playable frame.
internal sealed class HitVoice
{
    static readonly short[] sample=Load();
    int position=sample.Length, pending;

    static short[] Load()
    {
        using(var reader=new BinaryReader(typeof(HitVoice).Assembly.GetManifestResourceStream("Hit.wav")))
        {
            // Fixed asset exported as PCM16, mono, 48 kHz, canonical WAV.
            var header=reader.ReadBytes(44);
            if(header.Length!=44 || BitConverter.ToInt16(header,20)!=1 ||
               BitConverter.ToInt16(header,22)!=1 || BitConverter.ToInt32(header,24)!=Song.Rate ||
               BitConverter.ToInt16(header,34)!=16 || BitConverter.ToUInt32(header,36)!=0x61746164)
                throw new InvalidDataException("Неверный формат звука попадания");
            var data=new short[BitConverter.ToInt32(header,40)/2];
            for(int i=0;i<data.Length;i++) data[i]=reader.ReadInt16();
            return data;
        }
    }

    internal void Trigger() { Interlocked.Exchange(ref pending,1); }
    internal void Fill(short[] pcm,int frames,int volume)
    {
        if(Interlocked.Exchange(ref pending,0)!=0) position=0;
        if(volume<=0) position=sample.Length;
        int n=Math.Min(frames,sample.Length-position);
        for(int i=0;i<n;i++)
            pcm[i*2]=pcm[i*2+1]=(short)(sample[position++]*volume/100);
        if(n<frames) Array.Clear(pcm,2*n,2*(frames-n));
    }
}

internal sealed partial class Game
{
    Playback clickPlayer;
    double nextAudition;
    void PrepareClicks()
    {
        if(clickPlayer!=null && (clickPlayer.Error!=null || clickVolume==0))
        {
            clickPlayer.Dispose();
            clickPlayer=null;
        }
        if(clickVolume>0 && clickPlayer==null)
            clickPlayer=new Playback(null,clickVolume,0,false,new HitVoice());
    }

    void HitClick()
    {
        if(clickPlayer!=null) clickPlayer.Click();
    }

    void SetClickVolume(int value)
    {
        clickVolume=Math.Max(0,Math.Min(100,value));
        settingsDirty=true;
        PrepareClicks();
        if(clickPlayer==null) return;
        clickPlayer.Volume=clickVolume;
        double now=TimerQ.Now;
        if(now<nextAudition) return;
        nextAudition=now+.10;
        HitClick();
    }
    string ClickLabel { get { return clickVolume==0?"Выкл":clickVolume+"%"; } }
}
