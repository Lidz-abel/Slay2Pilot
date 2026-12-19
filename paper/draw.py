"""Vector annotations for one observed decision and the system overview."""
from pathlib import Path
import cairo, math
ROOT = Path(__file__).resolve().parent / 'figures'
navy, slate, teal, rust = '173044', '455e6c', '006b68', 'ae3827'
def canvas(name,w,h):
    global c,s
    s=cairo.PDFSurface(str(ROOT/name),w,h)
    s.restrict_to_version(cairo.PDF_VERSION_1_5)
    c=cairo.Context(s)
def color(col):
    c.set_source_rgb(*(int(col[i:i+2],16)/255 for i in (0,2,4)))
def rect(x,y,w,h,col):
    c.rectangle(x,y,w,h);color(col);c.fill()
def label(x,y,t,size=9,col=navy,bold=False,anchor=0):
    c.select_font_face('Liberation Sans',cairo.FONT_SLANT_NORMAL,
                        cairo.FONT_WEIGHT_BOLD if bold else cairo.FONT_WEIGHT_NORMAL)
    c.set_font_size(size);color(col); w=c.text_extents(t).x_advance
    c.move_to(x-anchor*w,y);c.show_text(t)
def rule(coords,col=slate,arrow=False,width=1):
    c.set_line_width(width); color(col); c.move_to(*coords[0])
    for p in coords[1:]: c.line_to(*p)
    c.stroke()
    if arrow:
        (x1,y1),(x,y)=coords[-2:]
        a=math.atan2(y-y1,x-x1)
        c.move_to(x,y)
        for d in [-.45,.45]:c.line_to(x-5*math.cos(a+d),y-5*math.sin(a+d))
        c.close_path();c.fill()
canvas('opening.pdf',220,148)
label(1,10,'A10 PRACTICE     /     ADVICE ONLY',8,teal,True)
label(1,28,'Which opening relic?',15,navy,True)
label(1,42,'Option and policy probability',9,slate)
for i,(option,name,pct,length) in enumerate([('1','Fishing Rod','62.6%',62.6),('3','Silken Tress','37.4%',37.4),('2','Scroll Boxes','<0.1%',0)]):
    y=59+24*i; col=teal if i==0 else slate
    label(1,y,option,9,col,True);label(15,y,name,10,col,i==0);label(218,y,pct,10,col,True,1)
    rect(15,y+4,203,4,'e2eaeb')
    if length: rect(15,y+4,203*length/100,4,col)
rule([(0,124),(219,124)],'c1d2d6')
label(1,138,'Direct policy',9,navy,True);label(218,138,'Autoplay off',9,slate,False,1)
s.finish()
canvas('system.pdf',510,148)
for y,title in [(11,'TRAIN AND SELECT   /   v0.114.0'),(87,'OBSERVE AND ACT   /   v0.115.0')]:
    label(2,y,title,8,teal if y==11 else rust,True)
def box(x,y,w,header,desc,accent,background):
    rect(x,y,w,35,background); rect(x,y,2.3,35,accent)
    label(x+8,y+14,header,9.3,navy,True);label(x+8,y+27,desc,8.1,slate)
for x,w,h,d in [(2,123,'Native simulation','Full runs and fights'),(142,120,'PPO learner','Update policy and critic'),(279,100,'Selection','512 shared seeds'),(396,112,'Frozen policy','v9799 EMA')]:
    box(x,18,w,h,d,teal,'e4f3f0')
for x,w,h,d in [(2,123,'Game modification','State and legal actions'),(142,120,'Local CPU engine','Rank the current choices'),(279,100,'Overlay','Show advice'),(396,112,'Action check','One action or autoplay')]:
    box(x,94,w,h,d,rust,'f9efe9')
for y in [35,111]:
    for x in [125,262,379]:rule([(x+1,y),(x+15,y)],slate,True)
rule([(450,53),(450,68),(202,68),(202,92)],teal,True)
rect(274,61,111,13,'ffffff')
label(330,71,'Adapt and export to ONNX',8.2,teal,True,.5)
rule([(451,129),(451,142),(62,142),(62,130)],rust,True)
rect(160,135,199,13,'ffffff')
label(259,145,'After dispatch, wait for the next state',8.3,rust,True,.5)
s.finish()
