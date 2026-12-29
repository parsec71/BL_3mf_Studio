"""Original scalable application icon. Run using Python 3 and Pillow."""
from PIL import Image,ImageDraw
from pathlib import Path
import struct,io
def paint(n):
    k=8
    im=Image.new('RGBA',(n*k,n*k))
    d=ImageDraw.Draw(im)
    def points(v): return [(round(x*n*k/64),round(y*n*k/64)) for x,y in v]
    def poly(v,c):d.polygon(points(v),fill=c)
    def line(v,c,w):
        width=round(w*k*n/64)
        d.line(points(v),fill=c,width=width,joint="curve")
        for x,y in points(v):
            r=width//2
            d.ellipse((x-r,y-r,x+r,y+r),fill=c)
    ink='#172E40'
    paper='#F6F5E9'
    poly([(3,16),(29,2),(55,16),(55,45),(29,60),(3,45)],ink)
    poly([(7,17),(29,5),(51,17),(29,29)],'#8DD7C8')
    poly([(6,20),(27.5,32),(27.5,55),(6,43)],'#227F82')
    poly([(30.5,32),(52,20),(52,43),(30.5,55)],'#305775')
    if n>=24:line([(8,32),(25,41)],'#92D6C7',2.2)
    d.ellipse(points([(28,28),(63,63)]),fill=ink)
    d.ellipse(points([(31.5,31.5),(59.5,59.5)]),fill=paper)
    line([(45.5,36.7),(45.5,45.5),(52,49)],ink,4.5 if n<32 else 3.5)
    if n>=32:d.ellipse(points([(43.5,43.5),(47.5,47.5)]),fill='#C16B35')
    return im.resize((n,n),Image.Resampling.LANCZOS)
sizes=[16,20,24,32,40,48,64,96,128,256]
data=[];directory=bytearray(struct.pack('<HHH',0,1,len(sizes)))
offset=6+16*len(sizes)
for n in sizes:
    im=paint(n)
    if n<128:
        pixels=im.transpose(Image.Transpose.FLIP_TOP_BOTTOM).tobytes('raw','BGRA')
        raw=struct.pack('<IiiHHIIiiII',40,n,n*2,1,32,0,len(pixels),0,0,0,0)+pixels+bytes(((n+31)//32)*4*n)
    else:
        b=io.BytesIO();im.save(b,'PNG');raw=b.getvalue()
    directory+=struct.pack('<BBBBHHII',n%256,n%256,0,0,1,32,len(raw),offset)
    offset+=len(raw);data.append(raw)
Path('Studio.ico').write_bytes(directory+b''.join(data))
paint(256).save('Studio.png')

