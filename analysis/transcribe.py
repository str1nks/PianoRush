"""Turn the separated sources into sample-aligned game events, never a metronome."""
import sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parent))
from separate import RATE, separate, session, np, signal, fft
from scipy import ndimage as ndi

STEP=256
DT=STEP/RATE

def rms_frames(x, hop):
    x=np.pad(x,(0,(-len(x))%hop))
    return np.sqrt(np.mean(x.reshape(-1,hop)**2,axis=1))

def groups(mask):
    return np.flatnonzero(np.diff(np.r_[False,mask,False])).reshape(-1,2)

def edge(x, fine, t, release=False, midi=0):
    """Localize the edge of an existing prediction. Never create an event."""
    center=round(t*RATE/32)
    lo,hi=max(0,center-19),min(len(fine),center+20)
    v=fine[lo:hi]
    if len(v)<10: return t
    if release: v=v[::-1]
    base=float(np.median(v[:6]))
    peak=float(v[6:].max())
    if peak>max(1.e-6,base*4):
        # A sustained rise, rather than a single click inside a quiet part.
        threshold=base+(peak-base)*.18
        indices=np.flatnonzero((v[:-2]>threshold)&(v[1:-1]>threshold)&(v[2:]>threshold))
        if len(indices) and indices[0]>=3:
            k=int(indices[0])
            return (hi-k if release else lo+k)*32/RATE
    if not midi: return t
    # Legato: a change in pitch can have no amplitude edge. Measure the
    # change in periodicity at the predicted fundamental across the boundary.
    lag=round(RATE/(440*2**((midi-69)/12)))
    a=max(0,round(t*RATE)-790-lag)
    b=min(len(x),round(t*RATE)+790+lag)
    z=x[a:b]
    if len(z)<lag+512: return t
    u,w=z[lag:],z[:-lag]
    def avg(y): return ndi.uniform_filter1d(y,128)
    err=avg((u-w)**2)/(avg(u*u+w*w)+1.e-8)
    contrast=err[256:]-err[:-256]
    if not release: contrast=-contrast
    i=int(np.argmax(contrast))
    point=(a+i+128+lag*.5)/RATE
    if contrast[i]>.48 and min(err[i],err[i+256])<.16 and abs(point-t)<.023:
        return point
    return t

def attacks(x, mix_peak, drum=False):
    """Band-balanced flux for cymbals and kicks; refine peaks using 2.9 ms energy."""
    hop=64
    env=rms_frames(x,hop)
    reference=max(np.percentile(env,99.5), env.max()*.25)
    if reference < mix_peak*(.045 if drum else .035):
        return []
    width=768
    frames=np.lib.stride_tricks.sliding_window_view(np.pad(x,width//2),width)[::hop][:len(env)]
    window=np.hanning(width).astype('f')
    flux=[]
    for j in range(0,len(frames),1024):
        z=abs(fft.rfft(frames[max(j-2,0):j+1024]*window))
        # Local frequency pooling rejects broad-band flutter and small pitch drift.
        before=ndi.maximum_filter1d(z,size=3,axis=1)
        prev=np.zeros_like(z)
        prev[2:]=before[:-2]
        diff=np.maximum(0,z-prev)/np.sqrt(z+.035)
        bands=np.stack([diff[:,a:b].sum(1)/np.sqrt(b-a)
                        for a,b in [(1,6),(6,23),(23,100),(100,350)]],axis=1)
        flux.append(bands[2 if j else 0:])
    bands=np.vstack(flux)
    novelty=ndi.gaussian_filter1d(bands.sum(1),1.25)
    baseline=ndi.uniform_filter1d(novelty,61)
    local=ndi.maximum_filter1d(novelty,301)
    floor=max(np.percentile(novelty,97)*.065,novelty.max()*.012)
    candidates=signal.find_peaks(novelty,distance=20,prominence=floor*.42)[0]
    if np.argmax(novelty[:min(6,len(novelty))])==0:
        candidates=np.r_[0,candidates]
    result=[]
    smooth=ndi.uniform_filter1d(env,4)
    fine=rms_frames(x,32)
    for k in candidates:
        level=novelty[k]
        factor=level/(floor+baseline[k]+1e-8)
        if factor<(1.52 if drum else 1.65) or level<local[k]*.065:
            continue
        after=smooth[k:k+14].max()
        if after<max(mix_peak*.007,reference*.018): continue
        if not drum and k>=12 and after<smooth[k-12:k-4].mean()*1.32: continue
        start=max(0,k-4)
        attack=np.diff(smooth[start:k+8],prepend=smooth[max(0,start-1)])
        pos=start+int(np.argmax(attack)) if attack.max()>.075*after else k+1
        score=.19+.36*min(1,level/(local[k]+1e-7))+.22*min(1,factor/5)+.22*min(1,after/reference)
        band=int(np.argmax(bands[k]))
        start=pos*hop/RATE
        precise=edge(x,fine,start)
        if abs(precise-start)<.012: start=precise
        result.append((start,0.,score,(36,38,42,46)[band] if drum else 0))
    return result

def infer_pitch(model,x,progress):
    # Align input and output by samples, not by an approximate frame rate.
    # Each valid tile begins 15 frames into the model, with the same right context.
    stride=142*STEP
    padded=np.pad(x,(15*STEP,43844))
    output=[]
    n=(len(x)+stride-1)//stride
    for i in range(0,n,4):
        batch=np.stack([padded[j*stride:j*stride+43844] for j in range(i,min(i+4,n))])
        note,onset=model.run(['StatefulPartitionedCall:1','StatefulPartitionedCall:2'],
                              {'serving_default_input_2:0':batch[:,:,None]})
        output.append(np.stack((note[:,15:157],onset[:,15:157]),axis=-1).reshape(-1,88,2))
        progress(min(i+4,n),n)
    return np.concatenate(output,axis=0)[:(len(x)+STEP-1)//STEP]

def pitch_power(x):
    # Check that the inferred pitch is actually audible through a proposed tail.
    win=2048
    slices=np.lib.stride_tricks.sliding_window_view(np.pad(x,win//2),win)[::STEP]
    weight=np.hanning(win).astype('f')
    freqs=440*2.**((np.arange(21,109)-69)/12)
    bins=np.rint(freqs*win/RATE).astype(int)
    chunks=[]
    for j in range(0,len(slices),512):
        mag=abs(fft.rfft(slices[j:j+512]*weight))
        spec=ndi.maximum_filter1d(mag,3,axis=1)
        chunks.append(spec[:,bins]+.42*spec[:,np.minimum(2*bins,win//2)])
    return np.concatenate(chunks)

def transcribe(model,x,mix_peak,vocal,progress):
    env=rms_frames(x,STEP)
    peak=max(np.percentile(env,99.5),env.max()*.30)
    # Basic Pitch normalizes each tile. Absolute gates avoid transcribing
    # low-level leakage during vocal rests or on an instrumental recording.
    floor=max(peak*(.042 if vocal else .025),mix_peak*(.019 if vocal else .010))
    if peak<mix_peak*(.085 if vocal else .04):
        return []
    pred=infer_pitch(model,x,progress)
    spec=pitch_power(x)[:len(env)]
    usable=ndi.maximum_filter1d(env,size=3)>floor
    events=[]
    for p in range(11 if vocal else 9,66 if vocal else 81):
        midi=p+21
        frame=pred[:,p,0]
        if frame.max()<.33: continue
        onset=pred[:,p,1]
        # Brief vibrato may slip into the neighboring semitone, but a new
        # articulated note of the same pitch starts a new event.
        support=frame
        if vocal:
            support=np.maximum(frame,.62*np.maximum(pred[:,p-1,0],pred[:,p+1,0]))
        active=(support>.225)&usable
        active=ndi.binary_closing(active,structure=np.ones(4,dtype=bool),border_value=1)&usable
        peaks=signal.find_peaks(onset,distance=8,height=.39,prominence=.13)[0]
        for lo,hi in groups(active):
            if hi-lo<6: continue
            marks=[lo]
            for k in peaks[(peaks>lo+7)&(peaks<hi-4)]:
                if k-marks[-1]<8: continue
                valley=frame[k-5:k].min()<.3
                rising=spec[k:k+4,p].max()>spec[k-6:k-2,p].mean()*1.45
                if valley or rising or onset[k]>.61: marks.append(int(k))
            for a,b in zip(marks,marks[1:]+[hi]):
                if b-a<6 or frame[a:b].max()<.34: continue
                if frame[a:b].mean()<.22: continue
                if a==lo:
                    left=max(0,a-3)
                    k=left+int(np.argmax(onset[left:min(a+6,b)]))
                    if onset[k]<.31: k=a+1
                else: k=a
                # Move to the first audible frame for clean attacks and silence boundaries.
                j=max(0,k-3)
                rise=env[j:min(b,k+4)]
                if not len(rise): continue
                if rise.max()>max(3*rise[0],2*floor):
                    k=j+int(np.argmax(rise>max(floor,.19*rise.max())))
                k=min(k,b-1)
                loud=env[k:b].max()
                if loud<floor*1.35: continue
                confidence=float(frame[a:b].max())
                attack=float(onset[max(0,k-3):k+4].max())
                if attack<.31 and confidence<.48: continue
                power=spec[:,p]
                ref=float(power[k:min(k+17,b)].max())
                strength=min(1.,.51*confidence+.29*attack+.20*min(1,loud/peak))
                # Never borrow a tail from a background instrument. Both activation
                # at the same pitch and its fundamental/harmonic must persist.
                stop=b
                alive=(power[k:b]>=ref*.17)&(env[k:b]>=max(floor,loud*.10))
                gaps=groups(~alive)
                for u,v in gaps:
                    if v-u>=4:
                        stop=k+u
                        break
                while stop>k and (not alive[stop-k-1] or support[stop-1]<.235): stop-=1
                sustained=(stop-k)*DT
                if sustained<(.36 if vocal else .4) or support[k:stop].mean()<.32 or ref<1e-6:
                    sustained=0.
                events.append((k*DT,sustained,strength,midi))

    # For nearly simultaneous notes take the most salient lead, not every
    # partial of an orchestral chord. Keep actual onset times without snapping.
    ranked=sorted(events,key=lambda e:e[2]+min(.10,(e[3]-40)*.002)+(.03 if e[1] else 0),reverse=True)
    mask=np.zeros(len(env)+10,dtype=bool)
    chosen=[]
    for e in ranked:
        k=round(e[0]/DT)
        if mask[k]: continue
        mask[max(0,k-6):k+7]=True
        chosen.append(e)
    chosen.sort()
    result=[]
    fine=rms_frames(x,32)
    next_attack={}
    for time,tail,score,key in reversed(chosen):
        end=edge(x,fine,time+tail,True,key) if tail else time
        time=edge(x,fine,time,False,key)
        tail=max(0.,end-time) if tail else 0.
        # A simultaneous *different* pitch doesn't cut off the tracked sound.
        # A new attack on this pitch always stops its previous tail.
        if key in next_attack:
            tail=min(tail,next_attack[key]-time)
        next_attack[key]=time
        result.append((time,tail if tail>=(.36 if vocal else .4) else 0.,score,key))
    if vocal:
        # Unpitched rap and consonants can have a clear attack but no stable F0.
        for t,_,w,_ in attacks(x,mix_peak):
            j=int(t/DT)
            if j>=len(env) or env[j:j+6].max() < floor*2.25: continue
            if np.any(mask[max(0,j-6):j+7]): continue
            if any(a-.11<=t<=a+length+.09 for a,length,_,_ in result): continue
            result.append((t,0.,w*.81,0))
    return sorted(result)

def combine(drums,melody,voice,bass):
    # Mix chart follows the rhythm section, falling back to the foreground
    # melody/voice during breaks. No synthetic beats, even on quiet sections.
    ranked=[(a,0.,w+.24,p) for a,_,w,p in drums]
    ranked.extend((a,0.,w+.04,p) for a,_,w,p in bass)
    ranked.extend((a,d,w+.06,p) for a,d,w,p in melody)
    ranked.extend((a,d,w-.035,p) for a,d,w,p in voice)
    taken=set()
    out=[]
    for e in sorted(ranked,key=lambda e:e[2],reverse=True):
        k=round(e[0]*100)
        if k in taken: continue
        out.append(e)
        taken.update(range(k-9,k+10))
    return sorted(out)

def charts(stems,progress):
    ref=max(float(np.percentile(rms_frames(stems.sum(0),STEP),97)),1.e-6)
    drums=attacks(stems[0],ref,True)
    bass=attacks(stems[1],ref)
    model=session('basic-pitch')
    melody=transcribe(model,stems[2],ref,False,lambda i,n:progress(76+int(11*i/n)))
    voice=transcribe(model,stems[3],ref,True,lambda i,n:progress(87+int(12*i/n)))
    return combine(drums,melody,voice,bass),melody,drums,voice

def main():
    def progress(pct):
        print('P',pct,flush=True)
    data=sys.stdin.buffer.read()
    pcm=np.frombuffer(data,dtype='<i2').reshape(-1,2)
    progress(1)
    stems=separate(pcm,lambda i,n:progress(1+int(74*i/n)))
    for part,events in enumerate(charts(stems,progress)):
        for t,length,score,key in events:
            if t>=len(pcm)/48000.: continue
            length=min(length,len(pcm)/48000.-t)
            print('E',part,round(t*1000000),round(length*1000000),round(score*1000),key)
    print('OK',flush=True)

if __name__=='__main__':
    main()
