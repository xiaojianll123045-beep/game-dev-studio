"""Build small, portable glTF meshes in metres (+Y up, +Z toward the observer)."""
import json
import math
import struct
from collections import defaultdict
from pathlib import Path

import numpy as np

OUT = Path(__file__).resolve().parents[1] / 'models'
INK = '243040'
CREAM = 'f6e8c7'
GOLD = 'f4b458'
TEAL = '50b9b0'
RED = 'e16b5a'
WOOD = 'a97150'
STEEL = '8ea0a5'
NAVY = '354762'


class Model:
    def __init__(self):
        self.groups = {'Model': (None, (0, 0, 0))}
        self.faces = defaultdict(lambda: defaultdict(list))
        self.active = 'Model'

    def joint(self, name, parent, pivot):
        self.groups[name] = (parent, pivot)
        self.active = name

    def shell(self, rings, color, pos, angle=(0, 0, 0)):
        rx, ry, rz = (math.radians(n) for n in angle)
        cx, cy, cz = map(math.cos, (rx, ry, rz))
        sx, sy, sz = map(math.sin, (rx, ry, rz))
        rotation = np.array([[cz, -sz, 0], [sz, cz, 0], [0, 0, 1]]) @ np.array([[cy, 0, sy], [0, 1, 0], [-sy, 0, cy]]) @ np.array([[1, 0, 0], [0, cx, -sx], [0, sx, cx]])
        rings = np.asarray(rings) @ rotation.T + pos
        middle = rings.mean(axis=(0, 1))
        polygons = [rings[0], rings[-1]]
        for low, high in zip(rings, rings[1:]):
            for i in range(len(low)):
                j = (i + 1) % len(low)
                polygons.append(np.array([low[i], low[j], high[j], high[i]]))
        target = self.faces[self.active][color]
        for poly in polygons:
            normal = np.cross(poly[1] - poly[0], poly[2] - poly[0]); length = np.linalg.norm(normal)
            if length < 1e-9: continue
            normal /= length
            if normal @ (poly.mean(axis=0) - middle) < 0:
                poly = poly[::-1]; normal = -normal
            for i in range(1, len(poly) - 1):
                for v in (poly[0], poly[i], poly[i+1]): target.append((*v, *normal))

    def box(self, x, y, z, w, h, d, color, angle=(0,0,0), bevel=.035):
        a, b, c = w/2, h/2, d/2
        edge = min(a*.34, b*.34, c*.34, bevel)
        def ring(y, a, c, k):
            return [(u,y,v) for u,v in [(-a+k,-c),(a-k,-c),(a,-c+k),(a,c-k),(a-k,c),(-a+k,c),(-a,c-k),(-a,-c+k)]]
        self.shell([ring(-b,a-edge*.55,c-edge*.55,edge*.45),ring(-b+edge,a,c,edge),ring(b-edge,a,c,edge),ring(b,a-edge*.55,c-edge*.55,edge*.45)], color, (x,y,z), angle)

    def round(self, x,y,z, w,h,d, color, profile=None, sides=12, angle=(0,0,0)):
        profile = profile or [(-.5,.88),(-.40,1),(.40,1),(.5,.88)]
        rings = [[(w*.5*r*math.cos(i*math.tau/sides), h*t, d*.5*r*math.sin(i*math.tau/sides)) for i in range(sides)] for t,r in profile]
        self.shell(rings,color,(x,y,z),angle)

    def oval(self, x,y,z,w,h,d,color,angle=(0,0,0)):
        self.round(x,y,z,w,h,d,color,[(-.5,.14),(-.42,.57),(-.25,.88),(0,1),(.25,.88),(.42,.57),(.5,.14)],12,angle)

    def save(self, file):
        binary = bytearray(); views=[]; acc=[]; meshes=[]; nodes=[]; mats=[]; colors={}
        def accessor(values):
            values = np.asarray(values, dtype='<f4'); offset=len(binary); binary.extend(values.tobytes())
            views.append(dict(buffer=0,byteOffset=offset,byteLength=values.nbytes,target=34962))
            acc.append(dict(bufferView=len(views)-1,componentType=5126,count=len(values),type='VEC3',min=values.min(axis=0).tolist(),max=values.max(axis=0).tolist())); return len(acc)-1
        names=list(self.groups)
        for name,(parent,pos) in self.groups.items():
            node=dict(name=name,translation=pos); nodes.append(node)
            if parent: nodes[names.index(parent)].setdefault('children',[]).append(len(nodes)-1)
            primitives=[]
            for color,vertices in self.faces[name].items():
                if color not in colors:
                    colors[color]=len(mats)
                    tint = 'a6d4d4' if color == 'glass' else color
                    srgb=[int(tint[i:i+2],16)/255 for i in (0,2,4)]
                    rgb=[v/12.92 if v<=.04045 else ((v+.055)/1.055)**2.4 for v in srgb]
                    mats.append(dict(name=color,pbrMetallicRoughness=dict(baseColorFactor=rgb+[.17 if color == 'glass' else 1],metallicFactor=0,roughnessFactor=.82)))
                    if color == 'glass': mats[-1].update(alphaMode='BLEND', doubleSided=False)
                unique, indices = np.unique(np.asarray(vertices, dtype='<f4'), axis=0, return_inverse=True)
                pos, normal = accessor(unique[:,:3]), accessor(unique[:,3:])
                raw = indices.astype('<u2').tobytes()
                views.append(dict(buffer=0, byteOffset=len(binary), byteLength=len(raw), target=34963))
                binary.extend(raw); binary.extend(b'\0' * (-len(binary)%4))
                acc.append(dict(bufferView=len(views)-1, componentType=5123, count=len(indices), type='SCALAR'))
                primitives.append(dict(attributes=dict(POSITION=pos,NORMAL=normal), indices=len(acc)-1, material=colors[color]))
            if primitives: node['mesh']=len(meshes); meshes.append(dict(name=name,primitives=primitives))
        doc=dict(asset=dict(version='2.0',generator='Studio Supporter Gallery'),scene=0,scenes=[dict(nodes=[0])],nodes=nodes,meshes=meshes,materials=mats,buffers=[dict(byteLength=len(binary))],bufferViews=views,accessors=acc)
        js=json.dumps(doc,separators=(',',':')).encode(); js+=b' '*(-len(js)%4)
        dest=OUT/(file+'.glb'); dest.write_bytes(struct.pack('<4sII',b'glTF',2,28+len(js)+len(binary))+struct.pack('<I4s',len(js),b'JSON')+js+struct.pack('<I4s',len(binary),b'BIN\0')+binary)

