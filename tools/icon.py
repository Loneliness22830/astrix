# Малює іконку Lumen: темний диск із яскравим краєм світла.
import cairocffi as c, io, math
from PIL import Image
def draw(s):
    f=c.ImageSurface(c.FORMAT_ARGB32,s,s); x=c.Context(f); x.scale(s/256,s/256)
    small=s<=32
    if not small:                                   # м'яке світіння
        g=c.RadialGradient(118,138,84,118,138,113); g.add_color_stop_rgba(0,.30,.55,1,.55); g.add_color_stop_rgba(1,.30,.55,1,0)
        x.set_source(g); x.arc(128,128,128,0,7); x.fill()
    R=122 if small else 100
    g=c.LinearGradient(40,220,216,40)
    for p,k in ((0,(.93,.98,1)),(.28,(.45,.75,1)),(.62,(.20,.42,1)),(1,(.13,.22,.72))): g.add_color_stop_rgb(p,*k)
    x.set_source(g); x.arc(128,128,R,0,7); x.fill()
    d=22 if small else 17; r=R-(34 if small else 27)
    g=c.RadialGradient(128+d,128-d,10,128+d,128-d,r)
    g.add_color_stop_rgb(0,.10,.15,.42); g.add_color_stop_rgb(1,.035,.06,.20)
    x.set_source(g); x.arc(128+d*.75,128-d*.75,r,0,7); x.fill()
    b=io.BytesIO(); f.write_to_png(b); return Image.open(b).convert('RGBA')
ims={s:draw(s) for s in (16,20,24,32,40,48,64,128,256)}
ims[256].save('src/assets/lumen.ico',append_images=[v for k,v in ims.items() if k!=256],sizes=[(k,k) for k in ims])
ims[256].save('src/assets/lumen.png')
W=Image.new('RGB',(700,300),(240,243,250)); W.paste((20,26,50),(350,0,700,300))
for o in (0,350):
    for k,(s,px,py) in enumerate(((256,10,20),(48,275,20),(32,275,90),(16,275,140))): W.paste(ims[s],(o+px,py),ims[s])
W.save('/tmp/icon.png')
