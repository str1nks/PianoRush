"""Local inference for PianoRush. No network or audio files are used by this worker."""
from pathlib import Path
import os
import sys

ROOT = Path(__file__).resolve().parent
sys.path.insert(0, str(ROOT / "runtime"))
os.environ["OPENBLAS_NUM_THREADS"] = "1"
os.environ["OMP_NUM_THREADS"] = "2"
import numpy as np
from scipy import fft, signal
import onnxruntime as ort

RATE = 22050
SEG = 343980
FFT = 4096
HOP = 1024
COUNT = (SEG + HOP - 1) // HOP
WINDOW = signal.windows.hann(FFT, sym=False).astype('f')
PAD = HOP * 3 // 2

def session(model):
    opt = ort.SessionOptions()
    opt.log_severity_level = 3
    opt.intra_op_num_threads = min(5, max(1, (os.cpu_count() or 2) // 2))
    opt.inter_op_num_threads = 1
    # DirectML can produce finite but incorrect output for this graph on
    # some adapters. Use the validated CPU kernels, only during import.
    return ort.InferenceSession(str(ROOT / 'models' / (model+'.onnx')), opt,
                                providers=['CPUExecutionProvider'])

def block(model, x):
    # The HTDemucs core takes stereo waveform + normalized complex STFT.
    pad = np.pad(x, ((0,0), (PAD, PAD+COUNT*HOP-SEG)), mode="reflect")
    frames = np.lib.stride_tricks.sliding_window_view(pad, FFT, axis=-1)[:,::HOP]
    z = fft.rfft(frames*WINDOW, norm="ortho")[:,:,:-1].transpose(0,2,1)
    mag = np.ascontiguousarray(np.stack((z.real,z.imag), axis=1).reshape(1,4,FFT//2,COUNT))
    xt,xs = model.run(['xt','xs'], {'mix':x[None], 'mag':mag})
    # Mix down before the inverse transform: the game needs timing, not stereo stems.
    f = xs[0,:,:2] * .53 + xs[0,:,2:] * .47
    z = (f[:,0]+1j*f[:,1]).transpose(0,2,1)
    y = fft.irfft(z, n=FFT, norm="ortho")*WINDOW
    # Squared periodic Hann windows with 75% overlap sum to 1.5.
    dest = np.zeros((4, pad.shape[-1]), dtype='f')
    for j in range(4):
        dest[:,j*HOP:j*HOP+COUNT*HOP] += y[:,:,j*HOP:(j+1)*HOP].reshape(4,-1)
    out = dest[:,PAD:PAD+SEG] / 1.5 + xt[0,:,0]*.53 + xt[0,:,1]*.47
    if not np.isfinite(out).all():
        raise ValueError('Invalid separation result')
    ref=x[0]*.53+x[1]*.47
    if np.std(out.sum(0)-ref) > max(.005,.5*np.std(ref)):
        raise ValueError("Separation failed reconstruction check")
    return out

def separate(pcm, progress):
    # Resample in aligned chunks. The output clock remains tied to sample 0 of
    # the exact 48 kHz PCM buffer used for playback, including codec padding.
    size = (len(pcm)*147+159)//160
    hop = SEG - 44100
    total = max(1, (size - SEG + hop - 1)//hop + 1)
    output = np.zeros((4, (size+1)//2), dtype='f')
    env = np.zeros(output.shape[1],dtype='f')
    model = session('htdemucs')
    for i in range(total):
        pos = hop*i
        a = max(0, pos//147-1)*160
        b = ((pos+SEG)//147+2)*160
        chunk = pcm[a:b].T.astype('f')*(1/32768.)
        x = signal.resample_poly(chunk,147,160,axis=-1)
        offset = pos - (a//160)*147
        x = np.ascontiguousarray(x[:,offset:offset+SEG])
        n = len(x[0])
        if n<SEG:
            x = np.pad(x,((0,0),(0,SEG-n)))
        if np.max(np.abs(x))>1.e-6:
            wave = block(model,x)
            mono = signal.resample_poly(wave,1,2,axis=-1)
            lo,hi = pos//2,min((pos+n+1)//2,output.shape[1])
            ramp = np.ones(SEG//2,dtype='f')
            if i:
                ramp[:22050] = np.linspace(0,1,22050)
            if i+1<total:
                ramp[-22050:] = np.linspace(1,0,22050)
            output[:,lo:hi] += mono[:,:hi-lo]*ramp[:hi-lo]
            env[lo:hi] += ramp[:hi-lo]
        progress(i+1,total)
    output /= np.maximum(env,1.e-7)
    return output
