"""Tailored costume silhouette, joints and prop details for the 28 review outfits."""
import math
import numpy as np
from figure import ellipse, mix
from mesh import INK, CREAM, GOLD, STEEL, TEAL, RED


def torso(m,i,coat,trim):
    # Flat fronts follow the game's rectangular torso. Garment hems may extend below it.
    long=.095 if i in (5,8,12,15,16,28) else .0
    front=.212
    m.box(0,.190-long/2,0,.642,.457+long,.420,coat,bevel=.012)
    def depth(x,y): return front
    def patch(poly,color,lift=.004,back=False):
        m.applique(poly,(lambda x,y:-depth(x,y)) if back else depth,color,-lift if back else lift)
    def stitch(points,color,radius=.006,back=False,lift=.010):
        sign=-1 if back else 1
        m.cord([(x,y,sign*(depth(x,y)+lift)) for x,y in points],radius,color)
    def strip(y,h,color):
        depth = front + (.005 if h < .023 else 0)
        for z in (-depth,depth): m.box(0,y,z,.634,h,.013,color,bevel=.003)
    def open_jacket(inner):
        patch([(-.143,.404),(.143,.404),(.063,.245),(.066,-.008),(-.060,-.008),(-.059,.249)],inner)
        for s in (-1,1): stitch([(s*.155,.390),(s*.094,.305),(s*.071,.214),(s*.069,.06),(s*.068,-.012)],mix(coat,INK,.46),.006)
    def lapels():
        for s in (-1,1):
            patch([(s*.119,.412),(s*.232,.357),(s*.179,.298),(s*.196,.280),(s*.075,.176),(s*.095,.306)],mix(coat,CREAM,.21),.011)
    def pocket(x,y,canvas):
        pts=[(x-.063,y+.045),(x+.064,y+.045),(x+.060,y-.048),(x,y-.069),(x-.060,y-.048)]
        patch(pts,canvas,.009); stitch(pts[:2],mix(canvas,CREAM,.58),.004,lift=.015)
    def zipline():
        stitch([(0,-.01),(0,.10),(0,.24),(0,.395)],mix(coat,CREAM,.58),.005)
        m.box(.006,.342,depth(0,.342)+.018,.024,.045,.012,STEEL,(0,0,-10))
    def diagonal():
        patch([(-.225,.378),(-.155,.398),(.231,.009),(.188,-.012)],trim,.012)
        patch([(-.218,.37),(-.167,.39),(.23,.017),(.19,-.012)],trim,.009,True)
    def crest(x,y):
        patch([(x-.041,y+.048),(x+.041,y+.048),(x+.04,y-.003),(x,y-.048),(x-.04,y-.003)],trim,.01)
        stitch([(x-.019,y+.012),(x,y-.013),(x+.020,y+.020)],coat,.005,lift=.017)
    def buttons(count):
        for j in range(count):
            y=.058+.067*j; m.oval(.013,y,depth(.013,y)+.008,.023,.023,.012,trim)
    if i in (1,9,13):
        strip(.012,.048,mix(coat,INK,.23)); strip(.014,.010,trim); zipline(); crest(-.166,.260)
        for s in (-1,1):
            stitch([(s*.152,.071),(s*.199,.116),(s*.227,.151)],trim,.008)
            for back in (False,True):
                stitch([(s*.087,.383),(s*.18,.339),(s*.256,.317),(s*.287,.296)],trim,.011,back)
        if i==9:
            for back in (False,True): patch([(-.28,.228),(-.26,.28),(0,.183),(.26,.28),(.28,.228),(0,.120)],trim,.006,back)
        if i==13:
            patch([(-.113,.309),(.092,.309),(.123,.278),(.123,.089),(-.113,.089)],CREAM,.007,True)
            patch([(-.06,.302),(.051,.302),(.051,.231),(-.06,.231)],coat,.012,True)
            patch([(-.075,.173),(.082,.173),(.082,.100),(-.075,.100)],coat,.012,True)
    elif i==2:
        for back in (False,True):
            for x in (-.20,-.072,.066,.202):
                for dx,width,color in ((0,.021,mix(coat,INK,.66)),(.029,.004,trim)):
                    stitch([(x+dx,-.01),(x+dx,.10),(x+dx,.22),(x+dx,.34)],color,width,back,lift=.005)
            for y in (.058,.176,.294):
                for offset,radius,color in ((0,.016,mix(coat,INK,.69)),(.025,.004,trim)):
                    stitch([(x,y+offset) for x in np.linspace(-.242,.242,9)],color,radius,back,lift=.009)
        lapels(); buttons(4)
    elif i in (3,10):
        open_jacket(CREAM); lapels(); pocket(-.161,.235,coat); pocket(.161,.235,coat)
        for s in (-1,1):
            stitch([(s*.18,.030),(s*.217,.094),(s*.234,.125)],trim,.006)
            stitch([(s*.143,.34),(s*.218,.297),(s*.249,.286)],trim,.008,True)
        stitch([(-.255,.32),(0,.259),(.255,.32)],mix(coat,CREAM,.48),.009,True)
    elif i==4:
        m.oval(0,.327,-.158,.55,.348,.30,mix(coat,INK,.18)); m.oval(0,.347,-.244,.40,.225,.18,coat)
        stitch([(-.157,.35),(0,.309),(.157,.35)],trim,.010,True,lift=.11)
        patch([(-.12,.173),(.12,.173),(.212,.034),(.164,.008),(-.162,.008),(-.215,.034)],mix(coat,INK,.14))
        for s in (-1,1): stitch([(s*.073,.378),(s*.076,.286),(s*.087,.226)],CREAM,.006)
    elif i in (5,16):
        apron='486576' if i==5 else 'b88e70'
        patch([(-.15,.34),(.15,.34),(.160,.22),(.234,.061),(.226,-.097),(-.226,-.097),(-.230,.061),(-.158,.22)],apron)
        for s in (-1,1):
            stitch([(s*.132,.343),(s*.153,.389),(s*.125,.408)],trim,.012)
            stitch([(s*.153,.391),(s*.098,.292),(-s*.150,.046)],trim,.012,True)
        pocket(.06,.066,mix(apron,INK,.14))
        if i==5:
            for x,y,rx,ry,color in [(-.142,.13,.023,.009,GOLD),(-.105,.115,.013,.008,TEAL),(.12,.29,.018,.022,RED)]: patch(ellipse(x,y,rx,ry),color,.016)
            for j in range(2): stitch([(.048+j*.034,.132),(.052+j*.04,.214)],['c7825c','b0babd'][j],.009,lift=.015)
        else:
            for j in range(3): stitch([(.011+j*.030,.113),(.020+j*.035,.191+j*.014)],[INK,RED,CREAM][j],.009,lift=.015)
    elif i==6:
        for s in (-1,1):
            for back in (False,True):
                xy=[(s*.208,.309),(s*.137,.202),(s*.151,.083)]; stitch(xy,mix(coat,CREAM,.24),.007,back)
                for x,y in xy[::2]: m.oval(x,y,(-1 if back else 1)*(depth(x,y)+.013),.044,.044,.038,trim)
        zipline()
    elif i in (7,8,23,25):
        open_jacket(mix(coat,INK,.40)); pocket(-.162,.230,mix(coat,CREAM,.12)); pocket(.163,.224,mix(coat,CREAM,.12)); diagonal()
        if i in (8,25):
            for j in range(3): stitch([(-.192+j*.026,.251),(-.194+j*.027,.320+j*.012)],[RED,GOLD,TEAL][j],.008,lift=.016)
        m.box(.215,.020,.200,.225,.165,.102,INK,(0,-12,-7)); m.box(.212,.025,.258,.178,.113,.02,mix(coat,CREAM,.36),(0,-12,-7))
        if i==23:
            for x in (.17,.247): m.oval(x,.037,.278,.047,.047,.016,INK)
            m.box(.210,-.004,.276,.079,.022,.01,CREAM)
        elif i==25:
            m.box(.196,.043,.275,.090,.050,.014,TEAL); m.oval(.259,.002,.281,.025,.026,.014,RED)
        elif i==7:
            for j in range(3): m.box(.157+j*.044,.036,.277,.018,.050,.013,INK)
        else:
            for j in range(3): m.box(.16+j*.046,.073,.271,.022,.080,.021,[STEEL,RED,GOLD][j],(0,0,j*5-5))
    elif i==11:
        strip(.003,.059,CREAM); patch([(-.142,.173),(-.058,.289),(.145,.263),(.075,.143)],trim)
        stitch([(-.082,.199),(-.025,.239),(.03,.196),(.092,.239)],coat,.010)
        patch([(-.161,.26),(.13,.295),(.165,.215),(-.135,.166)],trim,.007,True)
    elif i==12:
        lapels(); strip(.077,.052,mix(coat,INK,.35)); m.box(.028,.077,.20,.078,.061,.025,trim); buttons(3)
        patch([(-.262,.331),(.255,.331),(.24,.226),(0,.173),(-.232,.234)],mix(coat,CREAM,.18),.008,True)
    elif i==14:
        for s in (-1,1): stitch([(s*.107,.396),(s*.072,.306),(0,.221)],INK,.012)
        m.box(0,.171,.223,.11,.132,.018,CREAM); m.box(0,.195,.239,.079,.034,.010,coat)
        for back in (True,False):
            for y in (.058,.091): stitch([(x,y) for x in np.linspace(-.247,.247,9)],trim,.007,back)
        crest(.179,.265)
    elif i in (15,26,28):
        open_jacket('ede1c2' if i!=28 else '453747'); lapels(); buttons(2)
        if i==15: patch([(-.024,.371),(.021,.371),(.032,.254),(0,.219),(-.027,.252)],'965a69',.015)
        else:
            for s in (-1,1): patch([(0,.365),(s*.087,.40),(s*.083,.327)],trim,.016)
        stitch([(.117,.238),(.193,.252),(.223,.245)],trim,.009)
        if i==26:
            for back in (False,True):
                for s in (-1,1):
                    for j in range(9):
                        x=s*(.120+.043*(j%3)); y=.083+.071*(j//3)+.016*(j%3)
                        patch([(x-.011,y),(x,y+.017),(x+.011,y),(x,y-.017)],trim,.013,back)
        if i==28:
            for dx,dy in [(0,0),(.019,.005),(.009,.020)]: m.oval(.186+dx,.279+dy,.207,.034,.031,.021,'bd6970')
    elif i==17:
        zipline(); strip(.009,.071,mix(coat,INK,.4)); patch([(-.12,.28),(.124,.28),(.124,.123),(-.12,.123)],CREAM); crest(.178,.31)
    elif i==18:
        m.oval(0,.162,.107,.51,.49,.297,'d6d6be')
        for s in (-1,1):
            m.oval(s*.29,.195,-.09,.238,.43,.22,'697d90',(0,0,s*12))
            for n in range(3): m.oval(s*(.29+n*.021),.14+n*.029,-.13,.086,.202,.16,['8297a7','8ba0ac','758c9e'][n],(12,0,s*15))
        for s in (-1,1): m.oval(s*.056,.025,-.241,.128,.251,.13,'5c7085',(27,0,-s*12))
        m.box(0,.226,-.221,.236,.146,.032,CREAM,(0,0,-6)); m.box(0,.242,-.245,.147,.018,.011,coat,(0,0,-6))
    elif i==19:
        m.box(0,.192,0,.65,.452,.46,coat,bevel=.017); m.box(.119,.258,.241,.175,.119,.023,INK)
        for x in (.070,.128,.183): m.oval(x,.259,.261,.032,.032,.014,[RED,GOLD,TEAL][int((x-.068)*20)])
        for y in (.105,.148,.191): m.box(-.148,y,.241,.139,.015,.014,'77533c')
        m.box(0,.18,-.24,.083,.402,.016,trim)
    elif i==20:
        m.oval(0,.221,.115,.57,.416,.245,'93a8b1'); crest(0,.230)
        m.loft([(-.077,.311,.202,0),(-.025,.314,.206,0),(.075,.271,.192,0)],'62798b',power=.80)
        m.box(0,.194,-.219,.477,.51,.079,'995264'); stitch([(-.169,.334),(0,.276),(.175,.334)],GOLD,.008,True,lift=.056)
    elif i in (21,24):
        zipline(); crest(-.16,.254); m.box(.142,.202,.212,.157,.115,.037,'536c72')
        for j in range(3): m.oval(.099+j*.04,.216,.237,.022,.021,.01,[TEAL,GOLD,RED][j])
        m.box(0,.212,-.245,.33,.348,.150,'667e85');
        for s in (-1,1): m.oval(s*.178,.217,-.26,.095,.34,.11,trim)
        for j in range(3): m.box(0,.138+j*.065,-.33,.192,.019,.013,INK)
    elif i==22:
        for back in (False,True):
            for x in (-.209,-.103,0,.103,.209): patch([(x-.015,.347),(x+.016,.347),(x+.019,.027),(x-.017,.027)],INK,.006,back)
        crest(.138,.267); stitch([(-.084,.389),(-.05,.302),(0,.245),(.081,.389)],RED,.006); m.box(0,.215,.230,.067,.053,.037,STEEL)
    elif i==27:
        diagonal(); m.box(0,.030,.254,.47,.147,.096,INK,(0,0,9))
        for j in range(9): m.box(-.181+j*.046,.027+(j-4)*.007,.313,.033,.079,.013,CREAM,(0,0,9))
        for j in (1,2,4,5,7): m.box(-.202+j*.046,.046+(j-4)*.007,.325,.018,.045,.012,INK,(0,0,9))
    if i in (1,6,9,13,17,18,21,22):
        for s in (-1,1): m.box(s*.11,.40,.178,.212,.040,.086,trim,(0,0,s*6))

