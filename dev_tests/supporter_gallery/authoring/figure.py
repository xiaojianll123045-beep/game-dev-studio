"""Smooth lofts, curved piping and flush appliqués for articulated wardrobe figures."""
import math
import numpy as np
from mesh import Model


def mix(a, b, amount):
    return ''.join(f'{round(int(a[i:i+2],16)*(1-amount)+int(b[i:i+2],16)*amount):02x}' for i in (0,2,4))


def unit(v):
    return v / np.maximum(np.linalg.norm(v, axis=-1, keepdims=True), 1e-12)


class Figure(Model):
    def surface(self, rings, color, cap=True):
        """Smooth a stack of closed contours; cap normals stay independent of the sides."""
        points = np.asarray(rings, dtype=float)
        rows, cols, _ = points.shape
        across = np.roll(points,-1,axis=1) - np.roll(points,1,axis=1)
        normals = unit(np.cross(np.gradient(points,axis=0), across))
        outward = points - points.mean(axis=1,keepdims=True)
        reverse = float((normals*outward).sum()) < 0
        if reverse: normals *= -1
        data = np.concatenate((points,normals),axis=2).reshape(-1,6)
        a = (np.arange(rows-1)[:,None]*cols + np.arange(cols)).ravel()
        b = (a//cols)*cols + (a+1)%cols
        faces = np.stack((a,a+cols,b+cols,a,b+cols,b),axis=1).reshape(-1,3)
        target = self.faces[self.active][color]
        target.extend(data[faces[:,::-1] if reverse else faces].reshape(-1,6))
        if cap:
            for ring, direction in ((points[0],points[0].mean(0)-points[1].mean(0)),(points[-1],points[-1].mean(0)-points[-2].mean(0))):
                center=ring.mean(0)
                for v,w in zip(ring,np.roll(ring,-1,axis=0)):
                    normal=unit(np.cross(v-center,w-center))
                    if normal@direction<0: normal=-normal; v,w=w,v
                    target.extend([(*center,*normal),(*v,*normal),(*w,*normal)])

    def loft(self, profile, color, x=0, z=0, power=1, sides=24):
        angle=np.arange(sides)*math.tau/sides
        xx=np.sign(np.cos(angle))*np.abs(np.cos(angle))**power
        zz=np.sign(np.sin(angle))*np.abs(np.sin(angle))**power
        rings=[np.column_stack((x+w*xx,np.full(sides,y),z+offset+d*zz)) for y,w,d,offset in profile]
        self.surface(rings,color)

    def oval(self,x,y,z,w,h,d,color,angle=(0,0,0)):
        latitude=np.linspace(-math.pi/2+.018,math.pi/2-.018,11)
        longitude=np.arange(20)*math.tau/20
        points=np.array([np.column_stack((w*.5*math.cos(t)*np.cos(longitude),np.full(20,h*.5*math.sin(t)),d*.5*math.cos(t)*np.sin(longitude))) for t in latitude])
        rx,ry,rz=np.radians(angle); cx,cy,cz=np.cos([rx,ry,rz]); sx,sy,sz=np.sin([rx,ry,rz])
        transform=np.array([[cz,-sz,0],[sz,cz,0],[0,0,1]])@np.array([[cy,0,sy],[0,1,0],[-sy,0,cy]])@np.array([[1,0,0],[0,cx,-sx],[0,sx,cx]])
        self.surface(points@transform.T+(x,y,z),color)

    def cord(self, points, radius, color, width=1, depth=1):
        """Interpolating curves also support tapering individual locks and fabric folds."""
        pts=np.asarray(points,dtype=float)
        samples=[]; radii=[]
        sizes=np.broadcast_to(radius,(len(pts),))
        for i in range(len(pts)-1):
            a,b,c,d=pts[max(i-1,0)],pts[i],pts[i+1],pts[min(i+2,len(pts)-1)]
            for t in (0,.25,.5,.75):
                samples.append(.5*((2*b)+(-a+c)*t+(2*a-5*b+4*c-d)*t*t+(-a+3*b-3*c+d)*t**3))
                radii.append((1-t)*sizes[i]+t*sizes[i+1])
        samples=np.asarray(samples+[pts[-1]]); radii=np.array(radii+[sizes[-1]])
        tangent=unit(np.gradient(samples,axis=0)); guide=np.array([0.,0.,1.])
        if np.max(np.abs(tangent@guide))>.96: guide=np.eye(3)[np.argmin(np.max(np.abs(tangent),axis=0))]
        u=unit(np.cross(tangent,guide)); v=unit(np.cross(tangent,u)); angle=np.linspace(0,math.tau,10,endpoint=False)
        rings=samples[:,None,:]+radii[:,None,None]*(width*np.cos(angle)[None,:,None]*u[:,None,:]+depth*np.sin(angle)[None,:,None]*v[:,None,:])
        self.surface(rings,color)

    def applique(self, outline, surface, color, offset=.004):
        """A thin illustrated shape fitted to a curved surface (eye whites, embroidery)."""
        xy=np.array(outline); center=xy.mean(0); points=[]
        for t in (0,.38,.72,1):
            ring=center+(xy-center)*t
            points.append(np.array([(x,y,surface(x,y)+offset) for x,y in ring]))
        target=self.faces[self.active][color]
        for inner,outer in zip(points,points[1:]):
            for k in range(len(xy)):
                j=(k+1)%len(xy)
                for tri in ((inner[k],outer[k],outer[j]),(inner[k],outer[j],inner[j])):
                    a,b,c=tri; normal=np.cross(b-a,c-a)
                    if np.linalg.norm(normal)<1e-10: continue
                    if normal[2]*offset<0: b,c=c,b; normal=-normal
                    normal=unit(normal); target.extend([(*v,*normal) for v in (a,b,c)])


def ellipse(x,y,rx,ry):
    return [(x+rx*math.cos(t),y+ry*math.sin(t)) for t in np.arange(24)*math.tau/24]
