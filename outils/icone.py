from PIL import Image, ImageDraw
import math
S=1024; im=Image.new("RGB",(S,S)); px=im.load()
a,b,c=(0x5b,0x2b,0xd9),(0x8b,0x5c,0xf6),(0xf0,0x72,0xe8)
for y in range(S):
    for x in range(S):
        t=(x*.45+y*.55)/S; t=1-t
        p,q,k=(a,b,t*2) if t<.5 else (b,c,t*2-1)
        px[x,y]=tuple(int(p[i]+(q[i]-p[i])*k) for i in range(3))
m=Image.new("L",(S,S)); ImageDraw.Draw(m).rounded_rectangle((32,32,S-32,S-32),232,fill=255)
d=ImageDraw.Draw(im)
for i,h in enumerate((200,420,640,340,160)):
    x=S/2+(i-2)*132; d.rounded_rectangle((x-41,S/2-h/2,x+41,S/2+h/2),41,fill=(255,255,255))
im.putalpha(m)
im.resize((256,256),Image.LANCZOS).save("icone.png"); im.resize((256,256),Image.LANCZOS).save("icone.ico",sizes=[(n,n) for n in (16,20,24,32,48,64,128,256)])
