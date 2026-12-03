from figure import Figure, mix
from mesh import INK, CREAM, GOLD, TEAL, RED, STEEL
from costumes import torso
from employee_rig import employee, mount

# Name, English name, jacket, trousers, trim, haircut. IDs are permanent review references.
PEOPLE = [
 ('旧校服外套','School Track Jacket','346c81','293b50','eee7cc',0),('格纹法兰绒','Plaid Flannel','a45146','474858','e7ab74',1),('洗旧牛仔背心','Denim Vest','577e99','48435a','c1c9b4',2),('凌晨两点','Two AM Hoodie','59527f','343649','89bdb7',3),
 ('数位绘师','Digital Illustrator','458a88','414358','e8b454',2),('动捕演员','Mocap Performer','2f3547','343a4b','8be0cf',0),('声音采集员','Field Recordist','798362','434653','e4bc71',3),('硬件维修师','Hardware Technician','476b81','404c58','e7ab49',1),
 ('复古运动套装','Retro Tracksuit','9a4562','67364f','e9cb8a',3),('宽肩牛仔夹克','Boxy Denim Jacket','527b92','4d4655','b9d0bf',1),('滑板店叠穿','Skate Shop Layers','c98150','424657','6aaeb5',2),('透明遮阳帽风衣','Visor & Windbreaker','b0a584','4e665e','67c4ad',0),
 ('首发日棒球夹克','Launch Varsity Jacket','9c444c','3a4250','f1dfb6',0),('展会志愿者','Expo Volunteer','db8d40','46465a','fbdeb1',2),('媒体采访西装','Press Interview Suit','354460','3a4058','dcaf80',1),('签售会插画师','Signing Session Artist','796386','4b4357','e8bb93',3),
 ('软盘吉祥物','Floppy Disk Mascot','479695','335569','f5d084',0),('像素鸽布偶','Pixel Pigeon','8495a4','4f6075','b4cabe',1),('纸箱机器人','Cardboard Robot','be8f63','836549','eac795',2),('像素骑士','Pixel Knight','71889c','414e65','e7b656',0),('星港领航员','Starport Pilot','c8d1c7','476174','dc8657',3),('街机格斗裁判','Arcade Referee','ded9ba','393d50','df644f',2),
 ('磁带程序员','Cassette Coder','b17048','47545b','e5c392',1),('显像管工程师','CRT Engineer','537766','3f5050','98dba0',3),('掌机改装师','Handheld Modder','557b99','404657','f0bf54',2),('金色亮片主持人','Gold Sequin Host','cb9441','443e50','fff0a8',0),('巡演键盘手','Touring Keyboardist','705787','434358','79c8c5',3),('庆功宴制作人','Wrap Party Producer','ede2c7','514355','923f51',1)]


def skin(index):
    _,_,coat,pants,trim,_=PEOPLE[index-1]
    model=employee(coat,pants,index)
    jacket=Figure(); torso(jacket,index,coat,trim)
    mount(model,jacket,'Chest',(.415,.67,.353),(0,-.129,0))
    # Only costume parts are authored here. The facial features and parted bangs
    # underneath are the same captured mesh, including on the five mascot outfits.
    gear=Figure(); b=gear.box; o=gear.oval; c=gear.cord
    if index in (7,26,27):
        for s in ((1,) if index==26 else (-1,1)):
            o(s*.112,.012,-.004,.036,.081,.062,INK); o(s*.13,.012,-.004,.017,.061,.050,trim)
        if index==26:
            c([(.12,-.005,.006),(.114,-.027,.05),(.081,-.039,.086),(.060,-.040,.102)],.003,INK)
        else:
            c([(-.117,.018,-.005),(-.10,.093,-.023),(-.059,.128,-.028),(0,.133,-.028),(.065,.128,-.028),(.107,.091,-.02),(.117,.020,-.005)],.0065,INK)
    if index in (8,11,14,22):
        cap=coat if index!=22 else INK
        gear.loft([(.092,.108,.095,-.014),(.111,.115,.105,-.011),(.13,.103,.094,-.012),(.152,.072,.069,-.017),(.159,.018,.018,-.018)],cap,power=.83)
        o(0,.104,.077,.184,.012,.104,cap,(-7,0,0)); b(0,.128,.083,.029,.020,.009,trim)
    if index in (12,24):
        # The band and lenses sit up on the fringe, above the original rectangular eyes.
        for s in (-1,1):
            b(s*.050,.102,.094,.081,.035,.019,INK,(0,s*10,-s*4)); b(s*.050,.102,.105,.066,.024,.008,trim,(0,s*10,-s*4))
        b(0,.104,.108,.025,.008,.006,INK)
        if index==12: o(0,.119,.086,.222,.012,.088,trim)
    if index==16:
        o(-.014,.124,-.023,.233,.065,.208,trim,(0,0,10)); b(-.030,.159,-.026,.012,.020,.013,INK,(0,0,-13))
    if index==17:
        # Readable disk shape worn as an open costume frame; the centre is real empty space.
        b(0,.127,-.003,.284,.074,.187,coat); b(0,-.103,-.016,.28,.031,.172,coat)
        for s in (-1,1): b(s*.131,.008,-.005,.032,.233,.181,coat)
        b(0,.131,.094,.174,.051,.012,STEEL); b(.046,.132,.102,.031,.033,.007,INK)
        b(0,.006,-.095,.267,.230,.014,coat); b(0,-.021,-.106,.203,.100,.008,CREAM)
        for j in range(3): b(0,-.003-j*.022,-.113,.145-j*.018,.004,.003,STEEL)
    if index==18:
        o(0,.120,-.011,.255,.125,.220,'a5b8c4'); o(0,.093,.096,.118,.035,.077,GOLD)
        for s in (-1,1):
            o(s*.074,.128,.077,.033,.034,.025,INK); o(s*.113,.046,-.027,.037,.110,.074,'8199a9')
        o(-.015,.181,-.050,.027,.051,.064,'76909e',(-26,0,18))
    if index==19:
        b(0,.124,-.011,.272,.083,.198,coat); b(0,.009,-.111,.26,.230,.022,coat)
        for s in (-1,1): b(s*.124,.021,-.006,.027,.159,.19,coat); b(s*.142,.008,0,.010,.052,.048,trim)
        b(0,.124,.090,.213,.051,.009,'48514d'); b(0,.125,.097,.141,.006,.003,TEAL)
        b(.077,.182,-.046,.009,.053,.01,STEEL,(0,0,-10)); o(.083,.212,-.046,.025,.025,.025,RED)
    if index in (20,21):
        shell='8398a2' if index==20 else 'c3cdc7'
        gear.loft([(.088,.117,.098,-.015),(.109,.121,.104,-.015),(.137,.105,.084,-.018),(.156,.072,.058,-.020),(.165,.019,.019,-.023)],shell,power=.86)
        for s in (-1,1): b(s*.113,.030,-.029,.022,.122,.099,shell); o(s*.126,.062,-.003,.019,.033,.033,trim)
        if index==20:
            b(0,.103,.090,.183,.029,.025,'607789'); c([(0,.154,.031),(0,.192,.003),(0,.202,-.054),(0,.17,-.105),(0,.138,-.111)],[.009,.024,.022,.014,.003],'ae5b68')
        else:
            b(0,.105,.095,.195,.036,.026,'425b68'); b(-.041,.110,.112,.048,.006,.004,TEAL)
    mount(model,gear,'Head',(1,1,1),(0,0,0))
    for s,side in ((-1,'L'),(1,'R')):
        upper=Figure(); lower=Figure()
        if index in (1,9,13,14,22):
            for j in (-1,1): upper.box(s*.0355,-.056,j*.014,.004,.081,.007,trim)
        if index in (2,5,8,16,22): upper.box(0,-.111,0,.077,.031,.077,mix(coat,CREAM,.33))
        if index in (6,20,21): upper.box(s*.008,-.039,0,.083,.057,.080,trim,bevel=.008)
        if index==18:
            for j in range(3): upper.oval(s*(.028+j*.006),-.080-j*.009,-.015,.038,.099,.057,['8ba2b2','6e869a','96adbb'][j],(14,0,-s*10))
        if index in (1,9): lower.box(s*.033,-.087,0,.006,.131,.012,trim)
        if index in (8,11,25): lower.box(s*.034,-.093,.011,.014,.075,.049,mix(pants,CREAM,.25),bevel=.003)
        mount(model,upper,'UpperArm'+side,(1,1,1),(0,0,0)); mount(model,lower,'Shin'+side,(1,1,1),(0,0,0))
    return model
