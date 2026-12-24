"""Run with python -I -B tests/test_parts.py. Uses local models only."""
from pathlib import Path
import sys
import unittest

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'analysis'))
from transcribe import RATE, np, session, attacks, transcribe, charts

def tone_buffer():
    x=np.zeros(RATE*12,dtype='f')
    truth=[(.2,.8,440),(1.6,.15,293.66),(2.01,2.38,523.25),(4.39,.51,587.33),
           (5.5,.1,220),(6.,1.,440),(7.,1,659.255),(8.2,.72,440),(9.,.18,440),(10.1,.64,330)]
    for t,d,freq in truth:
        start=round(t*RATE)
        length=round(d*RATE)
        x[start:start+length]=.5*np.sin(np.arange(length)*2*np.pi*freq/RATE)
    return x,truth

def percussion():
    x=np.zeros(RATE*12,dtype='f')
    hits=[.14,.33,1.1,1.93,2.45,3.98,5.25,8.65,10.06,11.46]
    rng=np.random.default_rng(42)
    for i,t in enumerate(hits):
        j=round(t*RATE)
        u=np.arange(3600)/RATE
        src=np.sin(2*np.pi*90*u) if i%2 else rng.normal(size=len(u))*.38
        x[j:j+len(u)]=src*np.exp(-30*u)
    return x,hits

class Timing(unittest.TestCase):
    def test_pitch_and_tail(self):
        x,truth=tone_buffer()
        notes=transcribe(session('basic-pitch'),x,.4,True,lambda *_:None)
        self.assertEqual(len(notes),len(truth))
        for (start,duration,_,_), (t,d,freq) in zip(notes,truth):
            self.assertLess(abs(start-t),.007)
            if d<.3:
                self.assertEqual(duration,0)
            else:
                self.assertLess(abs(start+duration-t-d),.008)
    def test_percussion(self):
        x,hits=percussion()
        found=attacks(x,.4,True)
        self.assertEqual(len(found),len(hits))
        for (start,duration,_,_),t in zip(found,hits):
            self.assertLess(abs(start-t),.004)
            self.assertEqual(duration,0.)
    def test_unrelated_background(self):
        stems=np.zeros((4,RATE*12),dtype='f')
        stems[0],hits=percussion()
        stems[2],_=tone_buffer()
        mix,melody,drums,vocals=charts(stems,lambda *_:None)
        self.assertEqual(vocals,[])
        self.assertEqual(len(drums),len(hits))
        self.assertFalse(any(n[1] for n in drums))
        self.assertTrue(any(n[1]>2.3 for n in melody))
        self.assertTrue(mix)

if __name__=='__main__':
    unittest.main()
