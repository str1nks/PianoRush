using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

// OpenGL 1.1 is exported by Windows. Text is rasterized once per label, then reused.
internal sealed partial class Canvas : IDisposable
{
    const string GL="opengl32.dll";
    const int Texture2D=3553;
    readonly IntPtr window,dc,rc;
    readonly Dictionary<string,Label> cache = new Dictionary<string,Label>();
    readonly Queue<string> order = new Queue<string>();
    readonly Bitmap measuring = new Bitmap(1,1);
    readonly Graphics measure;
    readonly FontFamily family = new FontFamily("Segoe UI");
    readonly StringFormat format = (StringFormat)StringFormat.GenericTypographic.Clone();
    int width, height;

    sealed class Label
    {
        internal uint Id;
        internal float Width, Height;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int SwapInterval(int interval);
    internal Canvas(IntPtr window)
    {
        this.window = window;
        dc = GetDC(window);
        byte[] descriptor = new byte[40];
        descriptor[0]=40; descriptor[2]=1; descriptor[4]=0x25; descriptor[9]=32;
        descriptor[23]=24; // cDepthBits for the diamond reveal mask.
        int idx = ChoosePixelFormat(dc,descriptor);
        if (idx == 0 || !SetPixelFormat(dc,idx,descriptor)) throw new Exception("Не удалось выбрать режим графики.");
        rc = wglCreateContext(dc);
        if (rc == IntPtr.Zero || !wglMakeCurrent(dc,rc)) throw new Exception("Не удалось включить OpenGL.");
        IntPtr proc = wglGetProcAddress("wglSwapIntervalEXT");
        if (proc.ToInt64() > 3) ((SwapInterval)Marshal.GetDelegateForFunctionPointer(proc,typeof(SwapInterval)))(0);
        glEnable(3042);
        glBlendFunc(770,771);
        glClearColor(0.045f,0.072f,0.072f,1);
        measure=Graphics.FromImage(measuring);
        measure.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
        format.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
        MakeLights();
    }

    internal void Begin(int w, int h)
    {
        width=w; height=h;
        int vw = Math.Min(w,h*16/9), vh = Math.Min(h,w*9/16);
        glViewport((w-vw)/2,(h-vh)/2,vw,vh);
        glMatrixMode(5889); glLoadIdentity(); glOrtho(0,1280,720,0,-1,1);
        glMatrixMode(5888); glLoadIdentity(); glClear(16384);
    }

    internal void Present() { SwapBuffers(dc); }

    internal void Capture(string path)
    {
        using (var bmp = new Bitmap(width,height,PixelFormat.Format32bppRgb))
        {
            var data=bmp.LockBits(new Rectangle(0,0,width,height),ImageLockMode.WriteOnly,bmp.PixelFormat);
            glReadPixels(0,0,width,height,32993,5121,data.Scan0);
            bmp.UnlockBits(data);
            bmp.RotateFlip(RotateFlipType.RotateNoneFlipY);
            bmp.Save(path,ImageFormat.Png);
        }
    }

    internal void Rect(float x,float y,float w,float h,int color,float opacity=1)
    {
        if(w<=0 || h<=0 || opacity<=0) return;
        Tint(color,opacity);
        glBegin(7);
        glVertex2f(x,y); glVertex2f(x+w,y); glVertex2f(x+w,y+h); glVertex2f(x,y+h);
        glEnd();
    }
    internal void Fade(float x,float y,float w,float h,int color,float top,float bottom)
    {
        glBegin(7);
        Tint(color,top); glVertex2f(x,y); glVertex2f(x+w,y);
        Tint(color,bottom); glVertex2f(x+w,y+h); glVertex2f(x,y+h);
        glEnd();
    }
    static void Tint(int color,float opacity)
    {
        glColor4ub((byte)(color>>16),(byte)(color>>8),(byte)color,(byte)(255*Math.Max(0,Math.Min(1,opacity))));
    }
    internal void Line(float x,float y,float x2,float y2,float thick,int color,float alpha=1)
    {
        float dx = x2-x, dy=y2-y;
        float len = (float)Math.Sqrt(dx*dx+dy*dy);
        if(len<=0) return;
        dx *= thick/(2*len); dy *= thick/(2*len);
        Tint(color,alpha);
        glBegin(7);
        glVertex2f(x-dy-dx,y+dx-dy); glVertex2f(x+dy-dx,y-dx-dy);
        glVertex2f(x2+dy+dx,y2-dx+dy); glVertex2f(x2-dy+dx,y2+dx+dy);
        glEnd();
    }
    internal void Ring(float x,float y,float radius,float thickness,int color,float alpha=1)
    {
        Tint(color,alpha);
        glBegin(8);
        for(int i=0;i<=40;i++)
        {
            float a = (float)Math.Cos(i*Math.PI/20), b = (float)Math.Sin(i*Math.PI/20);
            glVertex2f(x+radius*a,y+radius*b); glVertex2f(x+(radius-thickness)*a,y+(radius-thickness)*b);
        }
        glEnd();
    }
    internal void Glyph(int b,float x,float y,float r,int c)
    {
        float t = Math.Max(2,r*0.215f);
        if (b == 3)
        {
            r *= 0.80f;
            Line(x-r,y-r,x+r,y-r,t,c); Line(x+r,y-r,x+r,y+r,t,c);
            Line(x+r,y+r,x-r,y+r,t,c); Line(x-r,y+r,x-r,y-r,t,c);
        }
        else if (b == 4)
        {
            Line(x-r,y+r*.73f,x,y-r,t,c); Line(x,y-r,x+r,y+r*.73f,t,c);
            Line(x-r,y+r*.73f,x+r,y+r*.73f,t,c);
        }
        else if (b == 5) Ring(x,y,r+t*.45f,t,c);
        else if (b == 7)
        {
            r *= .8f;
            Line(x-r,y-r,x+r,y+r,t,c); Line(x-r,y+r,x+r,y-r,t,c);
        }
        else
        {
            float dx = b == 0 ? -r : b == 2 ? r : 0;
            float dy = b == 1 ? -r : b == 6 ? r : 0;
            Line(x-dx*.94f,y-dy*.94f,x+dx*.84f,y+dy*.84f,t,c);
            Line(x+dx*.92f,y+dy*.92f,x-dy*.76f+dx*.16f,y+dx*.76f+dy*.16f,t,c);
            Line(x+dx*.92f,y+dy*.92f,x+dy*.76f+dx*.16f,y-dx*.76f+dy*.16f,t,c);
        }
    }
    Label Texture(string s,int size,bool bold)
    {
        string key = (bold ? "B" : "R") + size + " " + s;
        Label result;
        if (cache.TryGetValue(key,out result)) return result;
        if (cache.Count >= 320)
        {
            string oldest = order.Dequeue();
            uint texture = cache[oldest].Id;
            glDeleteTextures(1,ref texture);
            cache.Remove(oldest);
        }
        using (var font = new Font(family, size*1.5f, bold ? FontStyle.Bold : FontStyle.Regular,GraphicsUnit.Pixel))
        {
            SizeF measured=measure.MeasureString(s,font,8192,format);
            int w = Math.Min(4096, (int)Math.Ceiling(measured.Width)+8), h=(int)Math.Ceiling(measured.Height)+8;
            using (var bmp=new Bitmap(w,h,PixelFormat.Format32bppArgb))
            {
                using (var g=Graphics.FromImage(bmp))
                {
                    g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                    g.DrawString(s,font,Brushes.White,4,4,format);
                }
                var data=bmp.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,bmp.PixelFormat);
                uint texture;
                glGenTextures(1,out texture); glBindTexture(Texture2D,texture);
                glTexParameteri(Texture2D,10241,9729);
                glTexParameteri(Texture2D,10240,9729);
                glTexImage2D(Texture2D,0,6408,w,h,0,32993,5121,data.Scan0);
                bmp.UnlockBits(data);
                result=new Label { Id=texture,Width=w/1.5f,Height=h/1.5f };
            }
        }
        order.Enqueue(key); cache.Add(key,result);
        return result;
    }

    // Horizontal alignment 0 = left, .5 = center, 1 = right. Y is the vertical center.
    internal void Text(string s,float x,float y,int size,int color,bool bold=false,float align=0,float maxWidth=1280,float alpha=1)
    {
        if(String.IsNullOrEmpty(s) || alpha<=0) return;
        Label label = Texture(s,size,bold);
        float scale = Math.Min(1,maxWidth/label.Width);
        float w=label.Width*scale, h=label.Height*scale;
        float left=x-w*align, top=y-h/2;
        glEnable(Texture2D); glBindTexture(Texture2D,label.Id);
        Tint(color,alpha);
        glBegin(7);
        glTexCoord2f(0,0); glVertex2f(left,top); glTexCoord2f(1,0); glVertex2f(left+w,top);
        glTexCoord2f(1,1); glVertex2f(left+w,top+h); glTexCoord2f(0,1); glVertex2f(left,top+h);
        glEnd(); glDisable(Texture2D);
    }
    public void Dispose()
    {
        measure.Dispose(); measuring.Dispose(); family.Dispose(); format.Dispose();
        wglMakeCurrent(IntPtr.Zero,IntPtr.Zero); wglDeleteContext(rc); ReleaseDC(window,dc);
    }

    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h,IntPtr dc);
    [DllImport("gdi32.dll")] static extern int ChoosePixelFormat(IntPtr dc,byte[] format);
    [DllImport("gdi32.dll")] static extern bool SetPixelFormat(IntPtr dc,int id,byte[] format);
    [DllImport("gdi32.dll")] static extern bool SwapBuffers(IntPtr dc);
    [DllImport(GL)] static extern IntPtr wglCreateContext(IntPtr dc);
    [DllImport(GL)] static extern bool wglMakeCurrent(IntPtr dc,IntPtr rc);
    [DllImport(GL)] static extern bool wglDeleteContext(IntPtr rc);
    [DllImport(GL)] static extern IntPtr wglGetProcAddress(string name);
    [DllImport(GL)] static extern void glViewport(int x,int y,int w,int h);
    [DllImport(GL)] static extern void glOrtho(double a,double b,double c,double d,double e,double f);
    [DllImport(GL)] static extern void glMatrixMode(int mode);
    [DllImport(GL)] static extern void glLoadIdentity();
    [DllImport(GL)] static extern void glClearColor(float r,float g,float b,float a);
    [DllImport(GL)] static extern void glClear(int mask);
    [DllImport(GL)] static extern void glBegin(int mode);
    [DllImport(GL)] static extern void glEnd();
    [DllImport(GL)] static extern void glVertex2f(float x,float y);
    [DllImport(GL)] static extern void glColor4ub(byte r,byte g,byte b,byte a);
    [DllImport(GL)] static extern void glEnable(int cap);
    [DllImport(GL)] static extern void glDisable(int cap);
    [DllImport(GL)] static extern void glBlendFunc(int src,int dst);
    [DllImport(GL)] static extern void glGenTextures(int n,out uint id);
    [DllImport(GL)] static extern void glDeleteTextures(int n,ref uint id);
    [DllImport(GL)] static extern void glBindTexture(int target,uint id);
    [DllImport(GL)] static extern void glTexCoord2f(float s,float t);
    [DllImport(GL)] static extern void glTexParameteri(int target,int name,int value);
    [DllImport(GL)] static extern void glTexImage2D(int target,int level,int format,int w,int h,int border,int layout,int type,IntPtr data);
    [DllImport(GL)] static extern void glReadPixels(int x,int y,int w,int h,int format,int type,IntPtr ptr);
}
