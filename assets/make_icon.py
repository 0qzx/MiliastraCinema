import cairocffi as cairo, math
from PIL import Image
def draw(S):
    s=cairo.ImageSurface(cairo.FORMAT_ARGB32,S,S);c=cairo.Context(s);c.scale(S/120,S/120)
    def rr(x,y,w,h,r):
        c.new_path();c.arc(x+w-r,y+r,r,-math.pi/2,0);c.arc(x+w-r,y+h-r,r,0,math.pi/2);c.arc(x+r,y+h-r,r,math.pi/2,math.pi);c.arc(x+r,y+r,r,math.pi,1.5*math.pi);c.close_path()
    rr(0,0,120,120,28);c.set_source_rgb(0x1b/255,0x1b/255,0x1f/255);c.fill()
    # rounded play: from F (offset -490,-230)
    c.move_to(40,32);c.line_to(40,88);c.curve_to(40,92,42,93,45,91);c.line_to(88,64);c.curve_to(91,62,91,58,88,56);c.line_to(45,29);c.curve_to(42,27,40,28,40,32);c.close_path()
    c.set_source_rgb(0xe8/255,0xa9/255,0x3a/255);c.fill()
    k=1.25 if S<=24 else 1.0   # 小尺寸把星放大一点
    cx,cy=58,60;r=10*k;q=3*k
    pts=[(cx,cy-r),(cx+q,cy-q),(cx+r,cy),(cx+q,cy+q),(cx,cy+r),(cx-q,cy+q),(cx-r,cy),(cx-q,cy-q)]
    c.move_to(*pts[0])
    for p in pts[1:]:c.line_to(*p)
    c.close_path();c.set_source_rgb(0x1b/255,0x1b/255,0x1f/255);c.fill()
    s.write_to_png(f'i{S}.png');return Image.open(f'i{S}.png').convert('RGBA')
sizes=[16,20,24,32,40,48,64,128,256]
ims={S:draw(S) for S in sizes}
ims[256].save('app.ico',sizes=[(S,S) for S in sizes],append_images=[ims[S] for S in sizes[:-1]])
draw(512)
prev=Image.new('RGBA',(520,280),(255,255,255,255));x=10
for S in [16,24,32,48,64,128,256]:
    prev.paste(ims[S],(x,140-S//2),ims[S]);x+=S+12
prev.save('preview.png')
