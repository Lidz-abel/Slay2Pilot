"""Render the original method illustrations as resolution-independent PDF.

Use Python 3.10+, PyCairo and Liberation Sans/Serif. The canvas units are
half-points at a 506 pt paper width. Colors encode components, not magnitudes,
except for the labeled action probabilities.
"""
from pathlib import Path
import argparse
import json
import math
import cairo

OUT = Path(__file__).resolve().parent / "figures"
OUT.mkdir(exist_ok=True)
NAVY, INK, SLATE, RULE = '182E46', '253F57', '476078', 'B4C7D2'
TEAL, COOL, GREEN = '087F82', '087477', '136F66'
GOLD, OCHRE, ORANGE = 'EEBC68', '985614', 'D98A37'
VIO, LILAC, BLUE = '6956A5', 'B5A7DC', '4778A1'
WHITE = 'FFFFFF'
TAU = 2 * math.pi


def rgb(h):
    return tuple(int(h[i:i+2], 16)/255 for i in (0, 2, 4))


def mix(a,b,t):
    return ''.join(f'{round(255*(x*(1-t)+y*t)):02x}' for x,y in zip(rgb(a),rgb(b)))


def color(h):
    ctx.set_source_rgb(*rgb(h))


def start(name,h,width=506):
    global ctx, pdf
    pdf = cairo.PDFSurface(str(OUT / (name + '.pdf')), width, h/2)
    pdf.restrict_to_version(cairo.PDF_VERSION_1_5)
    pdf.set_metadata(cairo.PDF_METADATA_TITLE, 'Slay2Pilot • '+name)
    pdf.set_metadata(cairo.PDF_METADATA_CREATOR, 'Slay2Pilot figure scripts')
    pdf.set_metadata(cairo.PDF_METADATA_CREATE_DATE, '2026-12-19T00:00:00Z')
    ctx = cairo.Context(pdf)
    ctx.scale(.5,.5)
    ctx.set_line_cap(cairo.LINE_CAP_ROUND)
    ctx.set_line_join(cairo.LINE_JOIN_ROUND)
    color(WHITE)
    ctx.paint()


def txt(x,y,s,sz=16,col=NAVY,b=False,a=.5,serif=False,italic=False):
    ctx.select_font_face('Liberation Serif' if serif else 'Liberation Sans',
                         cairo.FONT_SLANT_ITALIC if italic else cairo.FONT_SLANT_NORMAL,
                         cairo.FONT_WEIGHT_BOLD if b else cairo.FONT_WEIGHT_NORMAL)
    ctx.set_font_size(sz)
    w=ctx.text_extents(s).x_advance
    color(col)
    ctx.move_to(x-w*a,y)
    ctx.show_text(s)
    return w


def finish(fill,edge=None,w=1.1):
    if fill:
        color(fill)
        ctx.fill_preserve()
    if edge:
        color(edge)
        ctx.set_line_width(w)
        ctx.stroke()
    ctx.new_path()


def rect(x,y,w,h,fc,ec=None,sw=1.1,r=0):
    ctx.new_path()
    if r:
        for xx,yy,a in [(x+w-r,y+r,-.25),(x+w-r,y+h-r,0),(x+r,y+h-r,.25),(x+r,y+r,.5)]:
            ctx.arc(xx,yy,r,a*TAU,(a+.25)*TAU)
        ctx.close_path()
    else: ctx.rectangle(x,y,w,h)
    finish(fc,ec,sw)


def circ(x,y,r,fill,edge=None,w=1):
    ctx.new_path()
    ctx.arc(x,y,r,0,TAU)
    finish(fill,edge,w)


def poly(p,fc,ec=None,w=1):
    ctx.new_path()
    ctx.move_to(*p[0])
    for pt in p[1:]: ctx.line_to(*pt)
    ctx.close_path()
    finish(fc,ec,w)


def head(x,y,angle,col=SLATE,size=7):
    ctx.save()
    ctx.translate(x,y)
    ctx.rotate(angle)
    poly([(0,0),(-size,-size*.5),(-size*.82,0),(-size,size*.5)],col)
    ctx.restore()


def line(p,col=SLATE,w=1.5,arrow=False,dash=None,tip=7):
    ctx.new_path()
    ctx.move_to(*p[0])
    for pt in p[1:]: ctx.line_to(*pt)
    if dash: ctx.set_dash(dash)
    finish(None,col,w)
    ctx.set_dash([])
    if arrow:
        (a,b),(x,y)=p[-2:]
        head(x,y,math.atan2(y-b,x-a),col,tip)


def curve(p,col,w=1.4,arrow=False):
    ctx.new_path()
    ctx.move_to(*p[0])
    for i in range(1,len(p),3):
        ctx.curve_to(*p[i],*p[i+1],*p[i+2])
    finish(None,col,w)
    if arrow:
        (x,y),(a,b)=p[-1],p[-2]
        head(x,y,math.atan2(y-b,x-a),col,7)


def arrow(x,y,x1,y1,col=SLATE,w=1.6,tip=7):
    line([(x,y),(x1,y1)],col,w,True,tip=tip)


def local(x,y,k=1,ang=0):
    ctx.save()
    ctx.translate(x,y)
    ctx.scale(k,k)
    ctx.rotate(math.radians(ang))


def spire(x,y,k=1):
    """A route climbing through foothills. All shapes are original."""
    local(x,y,k)
    circ(0,-4,72,'FFF5DF')
    circ(16,-14,48,'FCE0A6')
    circ(15,-16,36,'F7C978')
    for j in range(3):
        for x0,dx in [(-99,13),(-74,22),(65,20),(85,14)]:
            yy=-27+j*5
            line([(x0+(j%2)*6,yy),(x0+dx+j*2,yy)],'F1D7A5',1.6)
    poly([(-113,31),(-95,12),(-78,-22),(-64,5),(-50,-12),(-26,16),
          (-12,-10),(21,21),(50,-20),(60,-6),(74,-33),(84,-6),(107,26),(113,37)],'D8E7E6')
    poly([(-112,43),(-86,12),(-75,26),(-49,-5),(-37,20),(-17,-6),(19,6),
          (43,18),(65,-6),(82,16),(98,9),(113,35),(84,43)],'9ABFC3')
    poly([(-79,48),(-43,14),(-25,9),(-20,-7),(24,-15),(32,12),(59,39),(85,49)],'497F8B')
    # Spires, spandrels and narrow sunlit faces.
    for xx,base,h,w in [(-29,23,48,7),(-13,2,56,8),(22,6,47,10),
                        (35,21,40,7),(8,-1,75,12),(-4,8,47,9),(17,22,45,9)]:
        top=base-h
        poly([(xx-w*.55,base),(xx-w*.38,top+16),(xx,top),(xx+w*.32,top+16),(xx+w*.6,base)],NAVY)
        poly([(xx,top),(xx+w*.35,top+16),(xx+w*.62,base),(xx+w*.12,base)],'437185')
        line([(xx,top),(xx+w*.32,top+16),(xx+w*.45,base-1)],'F2C679',.85)
        for j in range(2):
            line([(xx-1,top+21+j*9),(xx-1,top+24+j*9)],'FCE4AA',1)
    for xx,yy in [(-66,-45),(-54,-53),(62,-42)]:
        curve([(xx-5,yy-2),(xx-2,yy-2),(xx,yy),(xx,yy+1),(xx+1,yy),(xx+2,yy-1),(xx+5,yy-1)],SLATE,1.4)
    poly([(-96,49),(-57,28),(-44,32),(-24,14),(15,8),(38,22),(56,32),(95,47),
          (65,51),(30,54),(-15,61),(-55,56)],INK)
    poly([(-28,51),(-16,16),(11,9),(8,36),(38,53),(5,57)],'2A5264')
    poly([(14,8),(31,18),(42,40),(24,28)],'6597A0')
    for xx,yy,z in [(-85,38,.8),(-72,42,1.15),(-54,43,.7),(69,42,1.05),(78,43,.7),(90,45,.86)]:
        for j in range(3):
            poly([(xx,yy-z*(19-j*5)),(xx-5*z,yy-z*(10-j*6)),(xx+5*z,yy-z*(10-j*6))],NAVY)
    path=[(-30,57),(-23,44),(34,49),(32,33),(31,21),(-26,22),(-23,11),
          (-21,3),(18,3),(17,-9),(16,-14),(10,-16),(6,-18)]
    curve(path,'FFE1A2',4.3)
    curve(path,ORANGE,1.65)
    for xx,yy in [(-28,55),(32,33),(-23,11),(17,-9)]:
        circ(xx,yy,4.4,WHITE,OCHRE,1.4)
        circ(xx,yy,2.1,ORANGE)
    ctx.restore()


def card(x,y,k,angle,col,kind):
    local(x,y,k,angle)
    rect(-24,-35,48,70,'FFFFFF',col,1.8,5)
    rect(-20,-31,40,52,mix(col,WHITE,.86),col,1,3)
    circ(0,-5,14,mix(col,WHITE,.74))
    if kind==0:
        poly([(-11,-14),(0,-18),(11,-14),(9,1),(0,10),(-9,1)],col)
        poly([(0,-15),(8,-12),(6,0),(0,6)],WHITE)
    elif kind==1:
        poly([(-9,1),(9,-18),(13,-19),(13,-14),(-5,5)],col)
        line([(-11,-2),(-2,7)],col,3)
        line([(-12,9),(-6,3)],col,3)
        circ(-13,10,2.5,col)
    else:
        poly([(-5,-17),(5,-17),(4,-8),(11,1),(10,6),(6,9),(-6,9),(-10,6),(-11,1),(-4,-8)],WHITE,col,1.5)
        poly([(-8,0),(7,-2),(9,4),(5,7),(-5,7),(-8,4)],col)
        line([(-6,-17),(6,-17)],col,3)
    line([(-13,27),(13,27)],col,1.7)
    circ(-18,-28,4.4,col,WHITE,1.2)
    ctx.restore()


def hand(x,y,k):
    local(x,y,k)
    for delta,angle,col,kind in [(-32,-15,VIO,0),(32,15,TEAL,2),(0,0,ORANGE,1)]:
        card(delta,abs(delta)*.24,1,angle,col,kind)
    ctx.restore()


def sheet(x,y,w,h,dx,dy,col,n=6,m=5):
    """An oblique view of a feature matrix with a fine bottom bevel."""
    def pt(i,j):
        return x+w*i/n+dx*j/m, y+dy*i/n+h*j/m
    p=pt(0,m),pt(n,m)
    poly([*p,(p[1][0],p[1][1]+3),(p[0][0],p[0][1]+3)],mix(col,NAVY,.28),col,.7)
    poly([pt(0,0),pt(n,0),pt(n,m),pt(0,m)],mix(col,WHITE,.78),col,1.1)
    for j in range(m):
        for i in range(n):
            t=.20+.63*((3*i+5*j+2*i*j+1)%11)/10
            poly([pt(i,j),pt(i+1,j),pt(i+1,j+1),pt(i,j+1)],mix(col,WHITE,t),WHITE,.72)
    poly([pt(0,0),pt(n,0),pt(n,m),pt(0,m)],None,mix(col,NAVY,.15),1)


def plates(x,y,k):
    local(x,y,k)
    for i,col in enumerate([VIO,BLUE,TEAL]):
        sheet(-33,16-i*24,86,30,-25,13,col,7,4)
    ctx.restore()


def control(x,y,kind,col,k=1):
    local(x,y,k)
    if kind=='eye':
        curve([(-15,0),(-7,-13),(7,-13),(15,0),(7,13),(-7,13),(-15,0)],col,2.1)
        circ(0,0,5.7,col)
        circ(2,-2,1.7,WHITE)
    elif kind=='step':
        poly([(-10,-11),(6,0),(-10,11)],col)
        line([(9,-10),(9,10)],col,3.5)
    elif kind=='auto':
        for i in (0,1):
            ctx.new_path()
            ctx.arc(0,0,11,i*math.pi+.28,(i+1)*math.pi-.3)
            finish(None,col,2.5)
            th=(i+1)*math.pi-.3
            head(11*math.cos(th),11*math.sin(th),th+math.pi/2,col,6.8)
    elif kind=='pause':
        for z in (-6,6):line([(z,-10),(z,10)],col,4.5)
    elif kind=='check':
        line([(-9,0),(-3,6),(10,-8)],col,3.1)
    ctx.restore()


def combat_glyph(x,y,name,col):
    """Original combat pictograms, kept distinct from game illustrations."""
    local(x,y,1,-6)
    rect(-13,-17,26,34,WHITE,col,1.3,3)
    rect(-10.5,-14.5,21,24,mix(col,WHITE,.89),mix(col,WHITE,.4),.7,2)
    if name=='Dingy Dagger':
        poly([(-4,0),(4,-9),(8,-11),(7,-6),(-2,3)],col)
        line([(-7,-1),(-1,5)],col,1.8)
        line([(-7,5),(-4,2)],col,2)
        line([(-2,0),(5,-7)],WHITE,.85)
    elif name=='Anger':
        poly([(-8,-2),(-4,-1),(-6,-9),(-1,-6),(2,-13),(4,-6),
              (8,-8),(7,1),(4,6),(-3,7)],col)
        poly([(-4,1),(0,2),(2,-4),(4,2),(2,5),(-2,5)],'FFE4A6')
    elif name=='Havoc':
        for j in range(3):
            local(0,-2,1,120*j)
            curve([(0,-2),(3,-3),(8,0),(7,5),(9,1),(6,-6),(1,-5)],col,1.85)
            ctx.restore()
        circ(0,-2,1.8,col)
    else:
        raise ValueError('No glyph for '+name)
    line([(-6,13),(6,13)],col,1.4)
    ctx.restore()


def overview(evaluation):
    # Use the complete nine-action denominator. Never renormalize the visible rows.
    source=evaluation/'decision-example.json'
    example=json.loads(source.read_text(encoding='utf-8'))
    moves=example['top_three']
    if (example['decision']!=518 or example['legal_choices']!=9 or len(moves)!=3
            or not 0 < sum(m['probability'] for m in moves) <= 1):
        raise ValueError('Unexpected combat example')
    start('overview',224)
    spire(107,84,.88)
    plates(316,77,1.04)
    for j in range(3):
        circ(264+15*j,42-9*j,2.65,TEAL)
        circ(354+14*j,136-8*j,2.65,VIO)
    arrow(196,85,243,85,INK,2,10)
    arrow(384,85,427,85,INK,2,10)
    for j,(move,col) in enumerate(zip(moves,(TEAL,'BA641E',VIO))):
        yy=37+j*47
        p=move['probability']
        if not j: poly([(430,30),(440,37),(430,44)],GOLD,OCHRE,1)
        combat_glyph(460,yy,move['action'],col)
        txt(485,yy+5.5,move['action'],16.2,INK,j==0,0)
        rect(600,yy-5,62,10,'E8EFF2',None,r=2)
        rect(600,yy-5,62*p,10,col,None,r=2)
        txt(728,yy+5.5,f'{p:.2%}',16.1,col if j!=1 else OCHRE,True,1)
    # The three authorization modes share one ranking.
    line([(736,85),(763,85)],INK,1.8)
    line([(763,36),(763,134)],INK,1.55)
    for j,(kind,name,col) in enumerate([('eye','Advice',TEAL),('step','One step',OCHRE),('auto','Autoplay',VIO)]):
        yy=36+j*49
        arrow(763,yy,798,yy,INK,1.6,8)
        circ(822,yy,20,mix(col,WHITE,.91),mix(col,WHITE,.4),1.1)
        control(822,yy,kind,col,.92)
        txt(854,yy+6,name,20,NAVY,True,0)
    circ(763,85,3.1,INK)
    for i,(xx,top,bottom,cc) in enumerate([
        (107,'Simulate runs','48 environments',TEAL),(316,'Learn a policy','PPO and EMA selection',TEAL),
        (585,'Rank legal moves','Top 3 of 9 legal actions',VIO),(886,'Player control','Press Esc to pause',VIO)]):
        line([(xx-84,165),(xx+84,165)],mix(cc,WHITE,.52),1.25)
        txt(xx,188,top,20,NAVY,True)
        txt(xx,211,bottom,16,SLATE)
    pdf.finish()



def section(x1,x2,letter,title,col):
    circ(x1+14,16,13,col)
    txt(x1+14,22,letter,16,WHITE,True)
    length=txt(x1+37,23,title,22,NAVY,True,0)
    line([(x1+47+length,16),(x2,16)],mix(col,WHITE,.46),1.5)


def tokens(x,y,n,col,w=9,h=12):
    for i in range(n):
        rect(x+i*(w+2),y,w,h,mix(col,WHITE,[.1,.36,.55,.22,.65,.45][i%6]),mix(col,NAVY,.1),.65,1)


def projection(x,y,k=.72):
    local(x,y,k)
    for i,col in enumerate((TEAL,BLUE,VIO)):
        sheet(-32,8-i*18,88,27,-22,11,col,7,4)
    ctx.restore()


def ledger(x,y,col):
    local(x,y)
    for i in [2,1,0]:
        rect(5*i,-4*i,95,48,mix(col,WHITE,.92-i*.16),col,1.1,3)
    for j in range(3):
        circ(10,10+j*14,3.7,[TEAL,ORANGE,VIO][j])
        tokens(20,6+j*14,7,(TEAL,VIO,BLUE)[j],8,8)
    ctx.restore()


def icon(x,y,which,k):
    import case
    local(x-20*k,y-20*k,k)
    case.c=ctx
    (case.rod,case.scrolls,case.tress)[which-1]()
    ctx.restore()


def tag(x,y,text,col,r=10):
    circ(x,y,r,col)
    txt(x,y+5,text,14.5,WHITE,True)


def fan(x,y):
    # A packed list of heterogeneous public tokens. Padding is omitted.
    for j,(col,n) in enumerate(((TEAL,5),(ORANGE,4),(VIO,3),(BLUE,5))):
        tokens(x,y+13*j,n,col,8,9)


def learners():
    section(3,560,'A','TRAIN',TEAL)
    # Three rollout processes and their sampled trajectories.
    spire(63,82,.46)
    hand(113,97,.39)
    txt(80,137,'3 actors × 16 envs',16,NAVY,True)
    txt(80,156,'Full runs and fights',14.8,SLATE)
    arrow(148,88,190,88)
    ledger(194,62,TEAL)
    txt(245,137,'Rollout target',16,NAVY,True)
    txt(245,156,'131,072 decisions',14.8,SLATE)
    arrow(317,88,344,88)
    # First estimate every step. Recompute only noncombat steps in pass two.
    # Both rows share positions, with open circles for the intervening fight.
    for j,label in enumerate(('All steps','Noncombat')):
        yy=71+34*j
        txt(350,yy+5,label,14.8,SLATE,False,0)
        line([(443,yy),(548,yy)],RULE,1.3)
        for i in range(6):
            kept=i in (0,4,5)
            col=VIO if kept else TEAL
            show=not j or kept
            xx=445+20*i
            if kept:
                rect(xx-4.5,yy-4.5,9,9,col,col,1,1)
            else:
                circ(xx,yy,4.7 if show else 3.1,col if show else WHITE,
                     col if show else RULE,1)
    for a,b in [(445,525),(525,545)]:
        curve([(a,98),(a+6,83),(b-6,83),(b,98)],VIO,1.35,True)
    for i in range(5):
        x=445+20*i
        curve([(x,64),(x+2,51),(x+18,51),(x+20,64)],SLATE,1.25,True)
    txt(451,137,'Two GAE passes',16,NAVY,True)
    txt(451,156,'Discount 1.00  ·  Decay 0.95',14.8,SLATE)
    rect(4,181,556,346,'F0F8F7','8BBEBB',1.25,10)
    txt(20,207,'PPO learner',21,COOL,True,0)
    txt(543,206,'2 epochs   ·   4,096 per minibatch',15,SLATE,False,1)
    line([(19,218),(544,218)],'B0D4D1',1.15)
    line([(194,100),(165,100),(165,229),(53,229),(53,251)],TEAL,1.5,True)
    circ(194,100,3,TEAL)
    line([(451,163),(451,174),(551,174),(551,226),(494,226),(494,241)],VIO,1.5,True)
    # Encoder with two output branches.
    fan(27,259)
    arrow(82,283,107,283)
    projection(157,285,.76)
    txt(55,335,'Entities',15.4,INK,True)
    txt(155,335,'Transformer',15.4,INK,True)
    txt(155,354,'6 layers',14.9,SLATE)
    txt(155,372,'4 heads',14.9,SLATE)
    txt(155,390,'Width 256',14.9,SLATE)
    line([(200,283),(220,283),(220,395),(245,395)],INK,1.5,True)
    arrow(220,283,245,283,INK)
    circ(220,283,3.15,INK)
    # Action scoring.
    rect(247,235,164,104,WHITE,'78AFB3',1.2,6)
    txt(329,254,'Actor',17,COOL,True)
    for i,(color_,label) in enumerate(((TEAL,'Combat'),(BLUE,'Other'))):
        xx=257+76*i
        rect(xx,263,68,25,mix(color_,WHITE,.88),mix(color_,WHITE,.46),.9,3)
        txt(xx+34,281,label,14.8,INK,True)
    txt(329,307,'Candidate scores',14.8,INK)
    txt(329,326,'1,024 → 512 → 1',14.8,SLATE)
    arrow(412,283,434,283)
    # Positive-advantage clipping is a schematic of the PPO surrogate.
    txt(490,258,'Clipped PPO',15.5,COOL,True)
    line([(451,270),(451,310),(531,310)],SLATE,1.1)
    line([(493,276),(508,264)],ORANGE,1.35,False,[3,3])
    line([(493,270),(493,310)],ORANGE,1.2,False,[3,3])
    line([(455,306),(493,276),(529,276)],TEAL,2.9)
    circ(493,276,3.2,WHITE,OCHRE,1.4)
    txt(492,331,'Ratio cap 1.2',14.8,SLATE)
    # Training-only information is visually and computationally separated.
    ctx.set_dash([5,3])
    rect(17,367,87,66,'FBF9FF',VIO,1.2,5)
    ctx.set_dash([])
    tokens(32,379,5,VIO,9,12)
    txt(58,409,'Privileged',14.8,VIO,True)
    txt(58,425,'features',14.8,VIO)
    line([(104,405),(110,405),(110,420),(245,420)],VIO,1.5,True,[5,3])
    rect(247,355,164,86,'FBF9FF','AD9BCD',1.2,6)
    txt(329,375,'Critic',17,VIO,True)
    txt(329,398,'Scalar value',15,INK)
    txt(329,423,'128 return bins',15,INK)
    arrow(412,395,434,395,VIO)
    txt(489,372,'Value loss',15.5,VIO,True)
    for j,h in enumerate([3,6,10,17,27,25,15,11,8,5,3]):
        rect(452+j*7,408-h,5.4,h,mix(VIO,WHITE,.12+abs(5-j)*.09))
    txt(490,430,'MSE + 0.1 CE',14.8,SLATE)
    line([(532,293),(544,293),(544,455),(466,455),(466,468)],TEAL,1.4,True)
    line([(532,395),(544,395)],VIO,1.45)
    circ(544,395,2.9,INK)
    rect(26,470,506,44,WHITE,'A8C9C8',1.1,5)
    txt(40,488,'Update weights',16,NAVY,True,0)
    txt(40,506,'Muon + Adam',15,SLATE,False,0)
    line([(181,478),(181,506)],RULE,1)
    txt(358,488,'Policy, value and auxiliary losses',15.5,INK,True)
    txt(358,506,'Entropy bonus   ·   Gradient norm cap 1',14.8,SLATE)
    # Optimizer updates for a new rollout.
    line([(26,492),(12,492),(12,168),(80,168),(80,159)],TEAL,1.4,True,[4,3],tip=6)
    arrow(95,515,95,550,TEAL)
    # EMA, checkpoint selection, and the actor-only export.
    for i,(x,head_,body,col) in enumerate([(95,'EMA','Decay 0.999',TEAL),(273,'Select policy','512 shared seeds',TEAL),
                                          (461,'Export actor','FP32 or INT8',VIO)]):
        if i==0:
            for j in range(4):
                rect(x-37+12*j,571-6*j,40,25,mix(TEAL,WHITE,.8-j*.17),TEAL,1.05,2)
                line([(x-30+12*j,578-6*j),(x-6+12*j,578-6*j)],WHITE,1.4)
        elif i==1:
            for j in range(5):
                colj=TEAL if j==3 else '9ABABB'
                h=[16,23,19,33,27][j]
                rect(x-50+21*j,596-h,14,h,colj)
            control(x+20,553,'check',TEAL,.67)
        else:
            for j in range(2):
                sx=x-32+29*j
                rect(sx,563-j*9,36,38,'F1EDFA',VIO,1.2,3)
                tokens(sx+5,570-j*9,3,VIO,7,8)
                tokens(sx+5,582-j*9,3,VIO,7,8)
        txt(x,620,head_,17,col,True)
        txt(x,641,body,15,SLATE)
    arrow(154,578,209,578,TEAL,1.7,8)
    arrow(344,578,413,578,TEAL,1.7,8)
    # A tagged transfer, never an online gradient path.
    line([(509,578),(575,578),(575,244),(608,244)],VIO,2,True,tip=9)
    local(580,408,1,-90)
    rect(-54,-17,108,21,WHITE)
    txt(0,0,'ONNX weights',15,VIO,True)
    ctx.restore()


def deployment():
    section(597,1009,'B','OBSERVE AND ACT',VIO)
    # Preserve the native slot numbers through sorting.
    txt(678,60,'Public state',16.5,INK,True)
    circ(644,94,16,'FBEBE6')
    local(644,94,.79)
    curve([(-13,-3),(-13,-15),(-3,-14),(0,-7),(5,-15),(15,-13),(14,-3),
           (13,4),(4,10),(0,14),(-4,10),(-12,4),(-13,-3)],'B05347',2)
    ctx.restore()
    txt(668,100,'64 / 80 HP',16.3,NAVY,True,0)
    for j in range(3):
        circ(641+3*j,130-2*j,10,'FBE4AA',OCHRE,1.1)
    txt(646,130,'$',13.4,OCHRE,True)
    txt(668,133,'99 gold',16.3,NAVY,True,0)
    line([(764,51),(764,152)],'CBDAE1',1.05)
    txt(871,60,'Ordered legal actions',16.5,INK,True)
    for j,col in enumerate([TEAL,OCHRE,VIO]):
        xx=805+j*65
        circ(xx,99,26,mix(col,WHITE,.9))
        icon(xx,99,j+1,1.48)
        tag(xx,142,str(j+1),col)
    for xx in [675,871]:
        arrow(xx,158,xx,180,SLATE,1.4)
    rect(607,183,361,121,'F5F2FB','B4A6D3',1.2,8)
    txt(624,205,'Local CPU policy',18,VIO,True,0)
    txt(952,204,'Public inputs only',14.7,SLATE,False,1)
    projection(669,249,.63)
    arrow(715,248,747,248)
    for j,col in enumerate([TEAL,ORANGE,VIO]):
        tokens(758,229+j*15,6,col,8,10)
    arrow(826,248,850,248)
    for j,(col,v) in enumerate([(TEAL,.626),(ORANGE,0),(VIO,.374)]):
        yy=230+j*15
        rect(861,yy,82,9,'E1DFED',None,r=1.8)
        if v:rect(861,yy,82*v,9,col,None,r=1.8)
    for x,label in [(669,'Encode'),(787,'Score'),(902,'Softmax')]:
        txt(x,292,label,15.3,INK,True)
    arrow(788,305,788,324)
    txt(610,343,'Ranked advice',17.6,COOL,True,0)
    txt(967,343,'Keep original indices',14.7,SLATE,False,1)
    for j,(n,name,v,t,col) in enumerate([(1,'Fishing Rod',.626,'62.6%',TEAL),
                                       (3,'Silken Tress',.374,'37.4%',VIO),
                                       (2,'Scroll Boxes',0,'<0.1%',OCHRE)]):
        yy=366+28*j
        if j==0: poly([(608,yy-7),(620,yy),(608,yy+7)],GOLD,OCHRE,1)
        tag(636,yy,str(n),col,9.6)
        txt(656,yy+5,name,15.5,INK,j==0,0)
        rect(761,yy-4.5,134,9,'E6EDF1',None,r=2)
        if v: rect(761,yy-4.5,134*v,9,col,None,r=2)
        txt(965,yy+5,t,16.2,col,True,1)
    line([(607,445),(969,445)],RULE,1.15)
    txt(609,470,'Player permission',17.5,INK,True,0)
    for x,kind,l,col in [(647,'eye','Advice',TEAL),(789,'step','Step',OCHRE),(911,'auto','Autoplay',VIO)]:
        control(x-22,498,kind,col,.78)
        txt(x-2,503,l,15.5,INK,True,0)
    arrow(655,512,655,539,TEAL)
    txt(655,557,'Display only',15.1,COOL,True)
    line([(786,513),(786,523),(910,523),(910,513)],INK,1.45)
    arrow(850,523,850,535,INK)
    rect(737,536,226,34,'FCF4E5','D9A952',1.2,5)
    txt(850,558,'State and choice match?',15.7,INK,True)
    arrow(850,571,850,598,TEAL)
    txt(860,589,'Yes',14.7,TEAL,True,0)
    line([(737,553),(720,553),(720,615),(699,615)],SLATE,1.5,True)
    txt(709,588,'No',14.7,SLATE,True,1)
    control(614,615,'pause',OCHRE,.64)
    txt(630,621,'Pause',15.8,OCHRE,True,0)
    rect(754,600,192,31,'E4F3F0',TEAL,1.1,5)
    txt(850,621,'Dispatch once',16.3,COOL,True)
    line([(947,615),(996,615),(996,40),(764,40),(764,50)],VIO,1.6,True)
    local(1001,383,1,-90)
    rect(-109,-17,218,24,WHITE)
    txt(0,0,'Refresh state and choices',15.2,VIO,True)
    ctx.restore()


def system():
    start('system',660)
    learners()
    deployment()
    pdf.finish()



def scoring():
    """Expanded example of the combat logit for a single card–target pair."""
    start('scoring',374,244)
    colors=(TEAL,ORANGE,BLUE,VIO)
    # Four distinct 256-wide vectors contribute to one candidate.
    for i,(x,name,col) in enumerate(zip([68,184,300,416],
                                        ['Card','Target','Action','Context'],colors)):
        if i==0: card(x,29,.64,-10,TEAL,1)
        if i==1:
            circ(x,29,20,'FEF5DC',OCHRE,1.3)
            for r in [13,6]:circ(x,29,r,WHITE if r==13 else ORANGE,OCHRE,1.4)
            for j in range(4):
                xx,yy=math.cos(j*TAU/4),math.sin(j*TAU/4)
                line([(x+16*xx,29+16*yy),(x+25*xx,29+25*yy)],OCHRE,2)
        if i==2:
            local(x,29,1,-.0)
            poly([(-15,-22),(-15,19),(-5,10),(2,22),(10,18),(3,5),(17,4)],'C8DDEB',INK,1.8)
            for j in range(3):
                a=-1.25+.46*j
                line([(-5+13*math.cos(a),-7+13*math.sin(a)),(-5+20*math.cos(a),-7+20*math.sin(a))],BLUE,2.6)
            ctx.restore()
        if i==3: projection(x,29,.53)
        txt(x,74,name,17.7,INK,True)
        tokens(x-48,86,9,col,9,10)
        line([(x,100),(x,112)],SLATE,1.2,True,tip=6)
        # Four equal slices form one wide vector, with a bevel to show the join.
        left=7+i*116
        poly([(left,119),(left+6,113),(left+122,113),(left+116,119)],
             mix(col,WHITE,.62),WHITE,1)
        rect(left,119,116,9,mix(col,WHITE,.19),WHITE,1)
        if i==3:
            poly([(left+116,119),(left+122,113),(left+122,122),(left+116,128)],
                 mix(col,NAVY,.22),WHITE,.8)
    txt(244,150,'Concatenate   ·   4 × 256 features',16.5,NAVY,True)
    line([(244,156),(244,165),(87,165),(87,176)],SLATE,1.6,True)
    line([(244,165),(332,165),(332,176)],SLATE,1.6,True)
    circ(244,165,3.4,NAVY)
    rect(7,179,160,81,'EAF6F4','78B6B2',1.2,6)
    txt(87,201,'Base score',17.8,COOL,True)
    txt(87,222,'1,024 → 512 → 1',16,SLATE)
    # Three groups depict the widths above, not literal neuron counts.
    tokens(25,235,5,TEAL,6,11)
    arrow(67,240.5,79,240.5,TEAL,1.15,5)
    tokens(84,235,3,TEAL,6,11)
    arrow(111,240.5,128,240.5,TEAL,1.15,5)
    circ(138,240.5,5,TEAL)
    rect(183,179,298,81,'F2EFFA','B4A6D3',1.2,6)
    txt(332,201,'Outcome forecasts',17.8,VIO,True)
    txt(332,222,'1,024 → 128 → 5',16,SLATE)
    # The predictor learns five targets on the chosen action.
    x=190
    for label,width in [('Return',58),('Self HP',65),('Foe HP',65),('Win',40),('Loss',44)]:
        rect(x,231,width,22,WHITE,'C8BEE1',.9,3)
        txt(x+width/2,246.6,label,14.4,VIO,True)
        x+=width+3
    line([(332,261),(332,291)],VIO,1.65,True)
    line([(323,273),(341,273)],OCHRE,2.3)
    line([(323,278),(341,278)],OCHRE,2.3)
    txt(312,281,'Stop gradient',15.4,OCHRE,True,1)
    rect(183,293,298,35,'F2EFFA','B4A6D3',1.2,6)
    txt(332,316,'Correction   ·   5 → 32 → 1',16.5,VIO,True)
    arrow(87,261,87,294,TEAL,1.8)
    arrow(182,311,105,311,VIO,1.8)
    circ(87,311,15,WHITE,INK,1.8)
    line([(79,311),(95,311)],INK,1.9)
    line([(87,303),(87,319)],INK,1.9)
    line([(87,328),(87,353),(111,353)],INK,1.65,True)
    txt(124,359,'Logit for this card and target',17.9,INK,True,0)
    pdf.finish()


if __name__=='__main__':
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument('--evaluation',type=Path,help='Directory containing decision-example.json')
    evaluation=ap.parse_args().evaluation
    if not evaluation:
        evaluation=next((p/'evaluation' for p in OUT.parents
                         if (p/'evaluation/decision-example.json').is_file()), None)
    if not evaluation:
        ap.error('Supply --evaluation pointing at the public evaluation directory')
    overview(evaluation)
    system()
    scoring()
