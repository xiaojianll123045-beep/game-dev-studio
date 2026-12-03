"""The game's head and clothes on a two-pose rig. Rig dimensions are in gallery metres."""
import json
from pathlib import Path
import numpy as np
from figure import Figure, mix, unit

TEMPLATE = json.loads(Path(__file__).with_name('employee_template.json').read_text(encoding='utf-8-sig'))
SCALE = 2.0
HIP_HEIGHT = .82
THIGH_LENGTH = .38
SHIN_LENGTH = .33
UPPER_ARM_LENGTH = .273
FOREARM_LENGTH = .205


def capture_part(model, part, joint, origin, color):
    geometry = TEMPLATE['geometry'][part['shape']]
    indices = np.array(geometry['indices']).reshape(-1, 3)[:, ::-1].ravel()
    basis = np.array(part['basis'])
    points = (np.array(geometry['vertices']) * part['size']) @ basis + part['origin']
    normals = unit(np.array(geometry['normals']) @ np.linalg.inv(basis).T)
    coords = (points - origin) * SCALE
    model.faces[joint][color].extend(np.column_stack((coords, normals))[indices])


def leg(model, side, sign, pants, shoes):
    hip_offset = -.012
    ankle_height = HIP_HEIGHT + hip_offset - THIGH_LENGTH - SHIN_LENGTH
    model.joint('Thigh'+side,'Hips',(sign*.122,hip_offset,-.008))
    # The upper end is sunk into the pelvis. The hem overlaps the kneecap at 0 and 90 degrees.
    model.loft([(-THIGH_LENGTH-.012,.088,.091,.004),(-.327,.092,.099,.006),
                (-.110,.104,.112,0),(-.024,.106,.110,-.004),(.044,.096,.098,-.004)],pants,power=.41,sides=20)
    model.joint('Shin'+side,'Thigh'+side,(0,-THIGH_LENGTH,0))
    model.oval(0,0,0,.174,.167,.174,pants)
    model.loft([(-SHIN_LENGTH-.012,.074,.080,-.006),(-.255,.081,.087,-.004),
                (-.108,.087,.094,.002),(-.031,.088,.091,.002),(.018,.081,.082,0)],pants,power=.41,sides=20)
    model.joint('Foot'+side,'Shin'+side,(0,-SHIN_LENGTH,0))
    tread=mix(shoes,'867967',.32)
    model.loft([(-ankle_height,.090,.143,.048),(-ankle_height+.012,.095,.149,.048),
                (-ankle_height+.027,.095,.149,.048)],tread,power=.40,sides=20)
    model.loft([(-ankle_height+.019,.093,.148,.048),(-.049,.093,.145,.046),
                (-.024,.089,.125,.033),(.010,.077,.096,.004),(.044,.069,.077,-.005)],shoes,power=.44,sides=20)
    model.joint('Sole'+side,'Foot'+side,(0,-ankle_height,.048))


def arm(model, side, sign, index, coat):
    sleeve='ece2c9' if index in (3,13) else coat
    skin='ffd9b3'
    forearm=skin if index in (2,5,8,16,22) else sleeve
    model.joint('UpperArm'+side,'Chest',(sign*.286,.216,.003))
    # Shoulder and elbow share volume with both neighbouring segments in either pose.
    model.oval(0,-.012,0,.168,.172,.178,sleeve)
    model.loft([(-UPPER_ARM_LENGTH-.01,.065,.069,.004),(-.225,.072,.077,.001),
                (-.102,.080,.084,0),(-.041,.080,.084,0),(.013,.071,.074,0)],sleeve,power=.45,sides=20)
    model.joint('Forearm'+side,'UpperArm'+side,(0,-UPPER_ARM_LENGTH,.003))
    model.oval(0,0,0,.133,.132,.138,sleeve)
    model.loft([(-FOREARM_LENGTH-.006,.052,.056,.004),(-.156,.057,.061,.003),
                (-.087,.063,.068,.003),(-.014,.065,.069,0),(.019,.057,.062,0)],forearm,power=.45,sides=20)
    if forearm!=skin:
        model.loft([(-FOREARM_LENGTH-.006,.053,.058,.004),(-FOREARM_LENGTH+.022,.055,.059,.004)],mix(sleeve,'27313c',.18),power=.40,sides=20)
    model.joint('Hand'+side,'Forearm'+side,(0,-FOREARM_LENGTH,.003))
    model.oval(0,-.043,.005,.118,.142,.125,skin)
    model.oval(-sign*.047,-.033,.034,.042,.068,.052,skin,(10,0,sign*8))


def employee(coat=None, trousers=None, index=0):
    model = Figure()
    shirt = coat or '17191f'
    pants = trousers or 'c3bfc2'
    model.joint('Hips','Model',(0,HIP_HEIGHT,0))
    # The flat underside is an actual support surface, also used to position the chair.
    model.loft([(-.097,.175,.097,-.012),(-.078,.207,.119,-.006),
                (-.018,.220,.129,0),(.060,.214,.125,0),(.097,.202,.119,0)],pants,power=.44,sides=24)
    model.joint('SeatContact','Hips',(0,-.097,-.012))
    model.joint('Chest','Hips',(0,.34,0))
    model.joint('Head','Chest',(0,.52,.02))
    head_center=np.array([0,.47,.01]); chest_center=np.array([0,.21,0])
    for part in TEMPLATE['parts']:
        name=part['id']; idx=int(name[5:]) if name.startswith('body_') else -1
        if 0 <= idx < 6 or idx >= 24: continue
        if 6 <= idx <= 15:
            if 7<=idx<=15 and index and index not in (3,5,8,16,25): continue
            capture_part(model,part,'Chest',chest_center,shirt if idx==6 else part['color'])
        elif name in ('LeftEye','RightEye'):
            model.joint(name,'Head',tuple((np.array(part['origin'])-head_center)*SCALE))
            capture_part(model,part,name,np.array(part['origin']),part['color'])
        else:
            capture_part(model,part,'Head',head_center,part['color'])
    for sign, side in ((-1,'L'),(1,'R')):
        leg(model,side,sign,pants,'251f22')
        arm(model,side,sign,index,shirt)
    return model


def mount(model,decor,joint,scale,offset):
    """Attach authored wardrobe pieces in native employee joint space."""
    scale=np.array(scale,dtype=float); offset=np.array(offset,dtype=float)
    for color,faces in decor.faces['Model'].items():
        values=np.asarray(faces,dtype=float)
        coords=(values[:,:3]*scale+offset)*SCALE
        normals=unit(values[:,3:]/scale)
        model.faces[joint][color].extend(np.column_stack((coords,normals)))
