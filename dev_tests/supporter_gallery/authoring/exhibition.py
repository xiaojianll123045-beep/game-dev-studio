from mesh import Model, INK, CREAM, GOLD, TEAL, RED, WOOD, STEEL, NAVY

BUILDINGS = [
 ('卷帘门车库布景','Roller Shutter Garage'),('旧电脑拼装长桌','Garage Assembly Bench'),('电脑城装机柜台','PC Parts Counter'),('局域网对战长桌','LAN Party Table'),('玻璃录音间','Recording Booth'),('黑胶试听台','Vinyl Listening Bar'),('原画走廊展墙','Concept Art Wall'),('定格动画摄影台','Stop Motion Set'),('双人试玩亭','Twin Demo Kiosks'),('展位门楼','Expo Entrance'),('首发合影台','Launch Photo Stage'),('发售倒计时大屏','Launch Countdown'),('历代作品墙','Studio Retrospective'),('开发手稿展柜','Design Archive Cases'),('屋顶放映幕','Rooftop Cinema'),('露天小舞台','Rooftop Bandstand')]


def building(i):
    m=Model(); b=m.box; r=m.round; o=m.oval
    wood='aa7356'; pale='dec2a0'; dark='3e414c'; plum='695268'; mint='8fc0b3'; bone='e8d9b8'
    def slab(w,d,c):
        b(0,.087,0,w,.174,d,dark); b(0,.183,0,w-.045,.043,d-.045,c)
    def legs(x,z,w,d,h):
        for s in (-1,1):
            for t in (-1,1): b(x+s*(w/2-.083),.20+h/2,z+t*(d/2-.083),.098,h,.098,dark)
    def table(x,z,w,d,h=.81,top=wood):
        legs(x,z,w,d,h-.20); b(x,h,z,w,.112,d,top)
    def panel(x,y,z,w,h,edge,fill):
        b(x,y,z,w,h,.112,edge); b(x,y,z+.064,w-.086,h-.084,.025,fill)
    def landscape(x,y,z,w,h,alt=0):
        pal=[('637f96','e6b779','536e7c','82a899'),('927a99','f1cd9b','58566e','a28193'),('759e99','f3db9c','446d70','8ba88c')][alt%3]
        b(x,y,z,w,h,.026,pal[0]); o(x+w*.25,y+h*.23,z+.022,h*.21,h*.21,.02,pal[1]);
        for j,height in enumerate([.22,.38,.48,.32,.22,.39,.28]):
            step=w/7; b(x-w*.5+step*(j+.5),y-h*.5+h*height/2,z+.019,step+.002,h*height,.022,pal[2 if j<4 else 3],bevel=.001)
    def crt(x,y,z,scale=1,alt=0):
        s=scale; b(x,y+.09*s,z,.47*s,.12*s,.32*s,bone); b(x,y+.37*s,z,.67*s,.50*s,.51*s,bone)
        b(x,y+.39*s,z+.257*s,.54*s,.36*s,.028*s,INK); landscape(x,y+.395*s,z+.279*s,.445*s,.258*s,alt)
        b(x+.19*s,y+.165*s,z+.254*s,.055*s,.022*s,.016*s,TEAL)
        for n in range(4): b(x+.339*s,y+(.31+n*.056)*s,z-.04*s,.009*s,.020*s,.19*s,STEEL)
    def keyboard(x,y,z,s=1):
        b(x,y,z,.58*s,.047*s,.213*s,bone)
        for n in range(3): b(x-.025*s,y+.027*s,z+(n-1)*.050*s,.45*s,.011*s,.023*s,STEEL)
    def speaker(x,y,z,w=.31,h=.54):
        b(x,y,z,w,h,w*.72,INK)
        for off,size in [(-.14,.65),(.23,.30)]:
            r(x,y+h*off,z+w*.375,w*size,w*.07,w*size,'71818a',angle=(90,0,0)); o(x,y+h*off,z+w*.417,w*size*.53,w*size*.53,w*.046,INK)
    def stool(x,z,c):
        r(x,.49,z,.13,.58,.13,STEEL); r(x,.245,z,.42,.065,.42,dark); r(x,.80,z,.46,.12,.46,c)
    def boxgame(x,y,z,w,h,c,alt):
        b(x,y,z,w,h,.12,c); landscape(x,y+.04,z+.072,w*.82,h*.57,alt); b(x,y-h*.36,z+.074,w*.61,.024,.015,bone)
    def border_posts(w,z,h,c):
        for s in (-1,1): b(s*w/2,.2+h/2,z,.12,h,.13,c)
    def plank_floor(w,d):
        slab(w,d,wood)
        for j in range(1,8): b(-w/2+j*w/8,.210,0,.012,.006,d-.07,'795947')
    def tape(x,y,z,c):
        b(x,y,z,.38,.22,.05,c); b(x,y+.012,z+.033,.28,.12,.02,INK)
        for s in (-1,1): o(x+s*.079,y+.014,z+.050,.056,.056,.015,CREAM)
    if i==1:
        slab(3.78,1.60,'8c8b84'); b(0,1.28,-.51,3.65,2.16,.26,'986c53')
        for row in range(7):
            for col in range(6): b(-1.50+col*.58+(row%2)*.10,.35+row*.27,-.368,.49,.018,.022,'b58a69')
        panel(-.22,1.16,-.332,2.25,1.76,dark,'879b9e')
        for n in range(11): b(-.22,.40+n*.142,-.247,2.08,.044,.041,'b0babb')
        b(-.22,2.09,-.29,2.46,.22,.25,dark); b(-.22,2.245,-.24,.62,.068,.18,GOLD)
        b(1.37,.82,-.30,.50,1.23,.15,'537b76'); b(1.54,.87,-.202,.056,.085,.055,CREAM)
        for s in (-1,1): b(s*1.57,.33,.43,.13,.24,.13,GOLD)
    elif i==2:
        plank_floor(3.55,1.62); table(0,-.04,3.12,1.17,.90); panel(.36,1.56,-.626,2.00,1.0,wood,'8b7161')
        for n in range(5): b(-.42+n*.25,1.56+(n%2)*.08,-.527,.036,.30,.038,STEEL,(0,0,-8+n*4)); b(-.42+n*.25,1.40+(n%2)*.08,-.518,.077,.11,.059,[TEAL,RED,GOLD][n%3])
        crt(-.94,.957,-.11,.92); keyboard(-.85,.977,.37,.86)
        b(.44,1.05,.08,.76,.14,.46,'537d67'); b(.42,1.15,.06,.24,.10,.24,STEEL)
        for n in range(5): b(.67+n*.036,1.14,.11,.017,.08,.20,INK)
        for n in range(3): b(1.15,.38+n*.16,.04,.54,.14,.55,[pale,wood,pale][n]); b(1.15,.38+n*.16,.324,.14,.033,.02,CREAM)
    elif i==3:
        slab(3.38,1.88,'9caaa4'); b(0,.66,-.01,2.98,.90,1.11,'4f7877'); b(0,1.14,-.01,3.12,.11,1.25,bone)
        for n in range(3):
            x=-.92+n*.92; panel(x,.68,.56,.78,.58,dark,'8ca4a0'); b(x,.71,.639,.57,.12,.03,[GOLD,mint,pale][n]); b(x,.58,.64,.39,.035,.025,bone)
        for n in range(3):
            x=-.73+n*.63; b(x,1.45,-.20,.37,.53,.48,[bone,'7e9097',dark][n]); b(x,1.53,.052,.25,.035,.019,INK); o(x+.08,1.31,.056,.048,.048,.018,TEAL)
        border_posts(2.83,-.60,1.93,wood); panel(0,2.12,-.60,3.06,.36,wood,'4c706f');
        for j in range(6): b(-.80+j*.32,2.13,-.515,.20,.085,.017,[bone,TEAL][j%2])
    elif i==4:
        slab(3.93,2.14,'859494'); table(0,-.16,3.55,1.13,.92,dark)
        for n in range(3):
            x=(n-1)*1.08; crt(x,.982,-.37,.97,n); keyboard(x,.992,.22,.90); stool(x,.76,[TEAL,RED,GOLD][n]); b(x,.77,-.50,.32,.12,.22,NAVY)
        b(0,.57,-.57,3.38,.074,.076,TEAL)
    elif i==5:
        slab(2.52,2.05,'685f68'); b(0,1.34,-.81,2.29,2.27,.17,dark); b(-1.04,1.30,-.08,.17,2.20,1.55,plum)
        for j in range(9): b(-.90+j*.224,1.31,-.697,.13,1.80,.095,plum)
        for x,z in [(-1.12,.82),(1.12,.82),(1.12,-.81)]: b(x,1.30,z,.09,2.2,.09,STEEL)
        b(0,2.46,0,2.46,.14,1.92,dark); b(0,2.36,.85,1.9,.065,.045,TEAL)
        # Framed glazing kept translucent so the microphone remains visible from the aisle.
        b(.60,1.33,.801,.91,1.92,.018,'glass'); b(1.095,1.33,.0,.018,1.92,1.54,'glass'); b(.12,1.31,.81,.045,2.04,.05,STEEL)
        r(-.29,.24,.09,.43,.06,.43,INK); r(-.29,.81,.09,.033,1.08,.033,STEEL); b(-.18,1.38,.11,.31,.037,.034,STEEL,(0,0,18)); o(-.04,1.40,.11,.114,.19,.12,bone); r(-.04,1.40,.24,.18,.016,.18,INK,angle=(90,0,0)); stool(.45,-.35,RED)
    elif i==6:
        plank_floor(3.48,1.64); b(0,.67,-.05,3.1,.91,1.06,wood); b(0,1.15,-.04,3.21,.09,1.12,dark)
        for j in range(11): b(-1.26+j*.10,.69,.50,.055,.55,.09,[plum,bone,dark,mint][j%4],(0,0,(j%3)-1))
        for j in range(2):
            x=-.72+j*1.54; b(x,1.23,-.02,1.16,.095,.76,STEEL); r(x-.08,1.30,-.02,.62,.043,.62,INK,sides=28); r(x-.08,1.327,-.02,.18,.019,.18,[TEAL,RED][j]); b(x+.32,1.33,-.02,.037,.035,.32,bone,(0,-16,0))
        speaker(1.09,.69,.52,.40,.62); stool(-.88,.60,plum)
    elif i==7:
        plank_floor(3.92,1.41); border_posts(3.65,-.36,2.06,wood); b(0,1.36,-.34,3.68,1.88,.14,'809b98')
        for j in range(3):
            x=(j-1)*1.14; panel(x,1.43,-.231,.96,.91,wood,bone); landscape(x,1.43,-.149,.78,.66,j); b(x,.88,-.22,.38,.072,.05,bone)
        b(0,2.32,-.29,3.82,.10,.20,wood); table(0,.39,1.81,.39,.52,pale)
    elif i==8:
        slab(3.12,2.12,'9c9890'); table(0,-.20,2.71,1.11,.77,pale); panel(.12,1.32,-.68,2.23,.97,wood,mint)
        for n in range(3): r(-.53+n*.51,1.08,-.22,.42,.53,.42,['648d73','769981','557c6a'][n],[(-.5,1),(.5,.08)],7)
        b(.63,.925,.12,.34,.21,.26,CREAM); b(.63,1.08,.12,.34,.08,.31,RED,(0,0,-8))
        for s in (-1,1): b(s*1.29,1.58,-.32,.05,1.45,.05,INK); o(s*1.17,2.26,-.24,.33,.22,.30,bone)
        for s in (-1,1): b(s*.13,.53,.74,.048,.65,.05,INK,(0,0,s*-18))
        b(0,.89,.71,.32,.23,.24,dark); r(0,.90,.53,.16,.14,.16,INK,angle=(90,0,0))
    elif i==9:
        slab(3.30,1.76,'728787')
        for j,c in enumerate((TEAL,RED)):
            x=-.74+j*1.48; b(x,.45,-.11,1.12,.44,.85,dark); b(x,.97,-.24,.93,.83,.63,c); b(x,1.44,-.03,1.22,.13,.83,INK)
            panel(x,1.82,-.34,1.20,.71,dark,STEEL); landscape(x,1.82,-.253,.98,.51,j); panel(x,2.34,-.32,1.25,.22,c,bone)
            r(x-.30,1.54,.22,.045,.19,.045,STEEL); o(x-.30,1.64,.22,.10,.10,.10,c)
            for k in range(3): r(x+.03+k*.09,1.52,.23,.074,.024,.074,[RED,GOLD,TEAL][k]);
            b(x,.86,.09,.40,.06,.035,bone)
    elif i==10:
        slab(3.91,1.62,'8b9188'); b(0,.213,0,2.50,.028,1.48,'b76b5d')
        for s in (-1,1):
            x=s*1.56; b(x,1.18,0,.31,1.91,.70,'487a79'); b(x,.39,0,.61,.34,.88,dark)
            for n in range(5): b(x,.78+n*.247,.368,.24,.072,.035,GOLD,(0,0,-s*17))
        panel(0,2.45,.04,3.69,.63,wood,'477373'); b(0,2.45,.128,1.83,.35,.024,bone)
        for j in range(3): b(-.47+j*.49,2.45,.152,.28,.083,.017,TEAL,(0,0,22 if j==1 else 0))
        for s in (-1,1): b(s*1.47,2.45,.144,.33,.13,.03,GOLD,(0,0,s*22))
    elif i==11:
        plank_floor(3.63,2.04); b(0,.30,-.04,2.91,.19,1.45,'925f66'); panel(0,1.43,-.66,2.69,1.94,wood,'73849a')
        landscape(0,1.47,-.568,2.39,1.50,1); b(0,.45,.69,2.94,.08,.047,GOLD)
        for s in (-1,1):
            x=s*1.56; r(x,.26,.24,.32,.08,.32,INK); b(x,1.13,.24,.046,1.70,.046,STEEL); b(x,1.99,.24,.41,.30,.16,INK,(0,-s*22,0)); b(x,1.99,.334,.31,.21,.035,bone,(0,-s*22,0))
    elif i==12:
        slab(3.67,1.41,'888e89'); border_posts(2.85,-.21,1.84,dark); panel(0,1.58,-.16,3.22,1.23,STEEL,INK)
        digits=['abcdef','abcdef','abged','abged']; seg={'a':(0,.24,.26,.045),'b':(.14,.125,.045,.20),'c':(.14,-.125,.045,.20),'d':(0,-.24,.26,.045),'e':(-.14,-.125,.045,.20),'f':(-.14,.125,.045,.20),'g':(0,0,.26,.045)}
        for j,lit in enumerate(digits):
            x=[-1.03,-.55,.30,.78][j]
            for letter,(dx,dy,w,h) in seg.items(): b(x+dx,1.59+dy,-.072,w,h,.026,GOLD if letter in lit else '44494c')
        for y in (1.49,1.70): b(-.12,y,-.072,.054,.054,.026,RED)
        for s in (-1,1): b(s*1.42,.30,-.20,.53,.19,.65,dark)
    elif i==13:
        plank_floor(3.97,1.43); b(0,1.32,-.39,3.78,2.20,.29,dark); b(0,1.33,-.224,3.56,2.01,.052,'537475')
        for j in range(3):
            x=-1.04+j*1.04; panel(x,1.40,-.14,.87,1.02,pale,INK); boxgame(x,1.40,-.018,.58,.80,[plum,TEAL,RED][j],j); b(x,.77,-.13,.43,.085,.053,GOLD); b(x,.70,-.083,.56,.034,.10,wood)
        b(0,2.45,-.28,3.90,.13,.38,pale); b(0,.45,-.15,3.76,.14,.42,wood)
    elif i==14:
        plank_floor(3.50,1.72)
        for j in range(2):
            x=-.80+j*1.60; b(x,.63,-.04,1.32,.84,.82,wood); b(x,1.08,-.04,1.48,.10,.98,dark); b(x,1.40,-.04,1.43,.56,.94,'glass')
            for s in (-1,1):
                for t in (-1,1): b(x+s*.69,1.39,-.04+t*.44,.025,.60,.025,GOLD)
            b(x,1.71,-.04,1.46,.043,.96,dark)
            for n in range(2):
                xx=x-.30+n*.58; b(xx,1.141,.01,.46,.025,.60,bone,(0,8-n*15,0));
                for k in range(4): b(xx,1.160,-.15+k*.085,.26-(k%2)*.07,.012,.019,[STEEL,TEAL][j])
            b(x,.88,.389,.48,.103,.035,GOLD)
    elif i==15:
        plank_floor(3.88,2.23); border_posts(3.15,-.60,2.31,STEEL); panel(0,1.55,-.55,3.28,1.73,INK,bone); landscape(0,1.56,-.462,2.96,1.43,2)
        for j in range(3):
            x=(j-1)*.90; b(x,.48,.51,.62,.09,.57,[plum,mint,wood][j]); b(x,.66,.77,.62,.40,.059,[plum,mint,wood][j],(-10,0,0)); legs(x,.51,.61,.54,.28)
        table(1.54,.51,.53,.53,.80); b(1.54,.947,.53,.40,.18,.34,STEEL); o(1.55,.96,.34,.15,.14,.08,INK)
    elif i==16:
        plank_floor(3.96,2.36); b(0,.33,-.07,3.63,.23,1.91,wood); panel(0,1.38,-.89,3.35,1.75,wood,'4e657a')
        for n in range(9):
            y=2.21+abs(n-4)*.039; b(-1.44+n*.36,y,-.71,.37,.023,.03,dark,(0,0,(n-4)*2)); o(-1.44+n*.36,y-.078,-.71,.092,.115,.09,[GOLD,RED,TEAL][n%3])
        for s in (-1,1): speaker(s*1.43,.84,.12,.47,.76)
        table(-.63,.03,.95,.44,.97,dark); keyboard(-.63,1.05,.04,1.32)
        r(.49,.48,.31,.36,.052,.36,dark); r(.49,1.01,.31,.036,1.06,.036,STEEL); o(.49,1.57,.32,.105,.17,.104,INK,(22,0,0)); r(.68,.70,-.28,.54,.41,.54,RED); r(.68,.92,-.28,.54,.038,.54,bone)
    return m
