using System;

// Preview and full playback read the same decoded PCM, with independent clocks.
// Never restart the audio device at the loop boundary.
internal sealed class PreviewLoop
{
    readonly Song song;
    internal readonly long First, Length;
    readonly int fade;

    internal PreviewLoop(Song source)
    {
        song=source;
        First=song.Frames<8*Song.Rate ? 0 : song.Frames/2;
        Length=Math.Min(20*Song.Rate,song.Frames-First);
        fade=(int)Math.Min(Song.Rate/4,Length/5);
    }
    internal double Time(double elapsed)
    {
        return First/(double)Song.Rate+Math.Max(0,elapsed)%(Length/(double)Song.Rate);
    }
    internal void Fill(long cursor,short[] pcm,int frames)
    {
        int p=0;
        long local=cursor%Length;
        while(frames>0)
        {
            int take=(int)Math.Min(frames,Length-local);
            song.Fill(First+local,pcm,take,p*2);
            if(local<fade || local+take>=Length-fade)
            {
                for(int i=0;i<take;i++)
                {
                    long edge=Math.Min(local+i,Length-1-local-i);
                    if(edge>=fade) continue;
                    double gain=(double)edge/fade;
                    gain=gain*gain*(3-2*gain);
                    int k=2*(p+i);
                    pcm[k]=(short)(pcm[k]*gain);
                    pcm[k+1]=(short)(pcm[k+1]*gain);
                }
            }
            p+=take;
            frames-=take;
            local=0;
        }
    }
}
