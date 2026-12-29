import bpy, sys, math, bmesh
from mathutils import Vector
def hexl(h):
    h=h.lstrip('#'); c=[int(h[i:i+2],16)/255 for i in(0,2,4)]
    return tuple((x/12.92 if x<=.04045 else((x+.055)/1.055)**2.4) for x in c)+(1,)
def mat(n,col,rough=.45,metal=0,coat=0,sss=0,emi=0):
    m=bpy.data.materials.new(n); m.use_nodes=True; b=m.node_tree.nodes['Principled BSDF']
    b.inputs['Base Color'].default_value=hexl(col); b.inputs['Roughness'].default_value=rough; b.inputs['Metallic'].default_value=metal
    b.inputs['Coat Weight'].default_value=coat; b.inputs['Coat Roughness'].default_value=.15
    if emi: b.inputs['Emission Color'].default_value=hexl(col); b.inputs['Emission Strength'].default_value=emi
    return m
SOLO=False
def inizio():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    s=bpy.context.scene; s.render.engine='CYCLES'; s.cycles.device='CPU'; s.cycles.use_denoising=True; s.view_settings.view_transform='Standard'
    s.world=bpy.data.worlds.new('w'); s.world.use_nodes=True; s.world.node_tree.nodes['Background'].inputs[0].default_value=(1,1,1,1); s.world.node_tree.nodes['Background'].inputs[1].default_value=.55
    return s
def luce(pos,forza,dim,col=(1,1,1),verso=(0,0,0)):
    l=bpy.data.lights.new('l','AREA'); l.energy=forza; l.size=dim; l.color=col; o=bpy.data.objects.new('l',l); o.location=pos
    o.rotation_euler=(Vector(verso)-Vector(pos)).to_track_quat('-Z','Y').to_euler(); bpy.context.collection.objects.link(o)
def camera(pos=(0,0,30),verso=(0,0,0),scala=7.2):
    c=bpy.data.cameras.new('c'); c.type='ORTHO'; c.ortho_scale=scala; o=bpy.data.objects.new('c',c); o.location=pos
    o.rotation_euler=(Vector(verso)-Vector(pos)).to_track_quat('-Z','Y').to_euler(); bpy.context.collection.objects.link(o); bpy.context.scene.camera=o
def estrudi(punti,z,sp,m,bev=.12,buchi=None):
    """Sagoma 2D (polilinea chiusa) estrusa con bordo morbido."""
    c=bpy.data.curves.new('s','CURVE'); c.dimensions='2D'; c.fill_mode='BOTH'; c.extrude=sp/2; c.bevel_depth=bev; c.bevel_resolution=6; c.offset=-bev
    for pt in [punti]+(buchi or []):
        sp_=c.splines.new('POLY'); sp_.points.add(len(pt)-1); sp_.use_cyclic_u=True
        for i,(x,y) in enumerate(pt): sp_.points[i].co=(x,y,0,1)
    o=bpy.data.objects.new('s',c); o.location.z=z; bpy.context.collection.objects.link(o); o.data.materials.append(m); return o
OMBRA=False
def piano(m,z=0): 
    if OMBRA:
        bpy.context.scene.render.film_transparent=True; bpy.ops.mesh.primitive_plane_add(size=60,location=(0,0,z)); bpy.context.object.is_shadow_catcher=True; return
    if SOLO: bpy.context.scene.render.film_transparent=True; return
    bpy.ops.mesh.primitive_plane_add(size=60,location=(0,0,z)); bpy.context.object.data.materials.append(m); return bpy.context.object
def scatta(out,px=640,camp=48):
    s=bpy.context.scene; s.render.resolution_x=s.render.resolution_y=px; s.cycles.samples=camp; s.render.filepath=out; s.render.image_settings.file_format='PNG'; bpy.ops.render.render(write_still=True)
def arco(cx,cy,r,a,b,n=24): return [(cx+r*math.cos(math.radians(a+(b-a)*i/n)),cy+r*math.sin(math.radians(a+(b-a)*i/n))) for i in range(n+1)]

def moneta(m,m2,r=1.55,sp=.34):
    o=[]
    bpy.ops.mesh.primitive_cylinder_add(vertices=128,radius=r,depth=sp); c=bpy.context.object; c.data.materials.append(m)
    b=c.modifiers.new('b','BEVEL'); b.width=.07; b.segments=5; b.limit_method='ANGLE'; bpy.ops.object.shade_smooth(); o.append(c)
    bpy.ops.mesh.primitive_torus_add(major_radius=r*.82,minor_radius=.055,major_segments=128,location=(0,0,sp/2)); t=bpy.context.object; t.data.materials.append(m2); bpy.ops.object.shade_smooth(); o.append(t)
    return o
def gruppo(ogg,pos,rot):
    e=bpy.data.objects.new('e',None); bpy.context.collection.objects.link(e)
    for x in ogg: x.parent=e
    e.location=pos; e.rotation_euler=[math.radians(a) for a in rot]; return e

def tasca():
    inizio(); piano(mat('f','#D22F2B',.6)); 
    oro=mat('o','#FFC04A',.24,.85); oro2=mat('o2','#FFD680',.2,.85)
    # tasca: bocca incurvata, fondo tondo, con cucitura
    def sag(k):
        w=2.3; r=1.25; q=.2
        bocca=[(-w+q*2+(2*w-4*q)*i/30, .36-.5*(1-((i-15)/15)**2)) for i in range(31)]
        return arco(w-q,.18,q,0,75,8)+bocca[::-1]+arco(-w+q,.18,q,105,180,8)+arco(-w+r,-1.3,r,180,270,16)+arco(w-r,-1.3,r,270,360,16)
    estrudi(sag(1),.85,.42,mat('t','#FF7557',.5,coat=.15),.13)
    filo=mat('c','#FFE1C4',.6)
    path=[(x*.86,(y+.95)*.86-.95) for x,y in sag(1)[47:]+sag(1)[:1]]
    # punti di cucitura lungo il bordo
    L=[0]; 
    for a,b in zip(path,path[1:]): L.append(L[-1]+math.dist(a,b))
    def at(s):
        for i in range(len(L)-1):
            if L[i+1]>=s: t=(s-L[i])/max(L[i+1]-L[i],1e-6); return tuple(path[i][j]+(path[i+1][j]-path[i][j])*t for j in(0,1))
        return path[-1]
    n=17; pas=L[-1]/n
    for i in range(n):
        a,b=at(i*pas+pas*.2),at(i*pas+pas*.8); bpy.ops.mesh.primitive_cylinder_add(radius=.062,depth=math.dist(a,b),location=((a[0]+b[0])/2,(a[1]+b[1])/2,1.28)); q=bpy.context.object
        q.rotation_euler=(math.pi/2,0,math.atan2(b[1]-a[1],b[0]-a[0])+math.pi/2); q.data.materials.append(filo)
    g=moneta(oro,oro2,1.62); 
    # C in rilievo sulla moneta
    cu=bpy.data.curves.new('cc','CURVE'); cu.dimensions='3D'; cu.bevel_depth=.19; cu.bevel_resolution=8; cu.use_fill_caps=True; sp=cu.splines.new('POLY'); pp=arco(0,0,.74,50,310,48); sp.points.add(len(pp)-1)
    for i,(x,y) in enumerate(pp): sp.points[i].co=(x,y,0,1)
    co=bpy.data.objects.new('cc',cu); co.location.z=.17; co.scale.z=.6; bpy.context.collection.objects.link(co); co.data.materials.append(oro2); g.append(co)
    for x,y in(pp[0],pp[-1]): bpy.ops.mesh.primitive_uv_sphere_add(radius=.19,location=(x,y,.17)); bo=bpy.context.object; bo.scale.z=.6; bpy.ops.object.shade_smooth(); bo.data.materials.append(oro2); g.append(bo)
    gruppo(g,(.1,.95,.38),(0,0,-14))
    luce((-5,6,9),900,5); luce((6,2,7),260,6,(1,.85,.75)); luce((0,-7,6),120,6,(1,.7,.7)); camera((0,-3.2,30),(0,-.28,.4))
def barca():
    inizio(); piano(mat('f','#0A4A63',.55))
    lato=mat('p1','#F4FFF6',.6); omb=mat('p2','#A8E6C9',.6); vela=mat('v','#D5F0E4',.6); arr=mat('a','#FF7A3D',.55); lin=mat('l','#2FA98C',.6)
    def faccia(v,m):
        me=bpy.data.meshes.new('m'); me.from_pydata(v,[],[list(range(len(v)))]); o=bpy.data.objects.new('m',me); bpy.context.collection.objects.link(o); me.materials.append(m)
        s=o.modifiers.new('s','SOLIDIFY'); s.thickness=.06; return o
    # vela (dietro), due falde
    faccia([(0,2.15,1.1),(-1.35,-.55,.95),(0,-.55,1.55)],vela); faccia([(0,2.15,1.1),(0,-.55,1.55),(1.35,-.55,.95)],omb)
    # scafo: due falde che si aprono, piegate al centro
    faccia([(-2.75,.55,.7),(0,-.35,1.95),(0,-1.75,1.95),(-1.45,-1.75,1.29)],lato); faccia([(2.75,.55,.7),(1.45,-1.75,1.29),(0,-1.75,1.95),(0,-.35,1.95)],omb)
    # disegno della banconota: fascia e tondo sulla falda sinistra
    def su(p,q,t,s=0): return tuple(a+(b-a)*t for a,b in zip(p,q))
    A,B,C,D=(-2.75,.55,.7),(0,-.35,1.95),(0,-1.75,1.95),(-1.45,-1.75,1.29)
    def uv(u,v,dz=.07): 
        x=[ (1-v)*((1-u)*A[i]+u*B[i])+v*((1-u)*D[i]+u*C[i]) for i in range(3)]; return (x[0]-.02,x[1],x[2]+dz)
    faccia([uv(.0,.3),uv(1,.3),uv(1,.47),uv(.0,.47)],arr)
    A,B,C,D=(0,-.35,1.95),(2.75,.55,.7),(1.45,-1.75,1.29),(0,-1.75,1.95); faccia([uv(0,.3),uv(1,.3),uv(1,.47),uv(0,.47)],mat('a2','#E05A20',.6))
    if not SOLO: gruppo(moneta(mat('so','#FFB52E',.3,.6),mat('so2','#FFDE8A',.25,.6),1.3,.3),(1.15,1.2,.3),(0,0,0))
    if SOLO: luce((-5,6,9),850,4); luce((6,3,8),220,6,(.8,1,1)); camera((0,-1,30),(0,.15,1),6); return
    # onde
    for i,(y,col,z) in enumerate([(-1.45,'#19A7A8',2.15),(-2.15,'#5FD3C4',2.6)]):
        pt=[(-6+12*k/120,y+.2*math.sin(k/120*12*2.1+i*1.9)) for k in range(121)]; estrudi(pt+[(6,-7),(-6,-7)],z,.12,mat('w%d'%i,col,.35,coat=.3),.05)
    luce((-5,6,9),850,4); luce((6,3,8),220,6,(.8,1,1)); camera((0,-1,30),(0,-.05,1))
def solomoneta():
    inizio(); piano(None); g=moneta(mat('o','#FF8A1F',.25,.1,coat=.6),mat('o2','#FFC37A',.3),1.12,.4); gruppo(g,(0,0,1),(-14,18,0)); luce((-5,6,9),900,5); camera(scala=2.6)
def cmoneta():
    inizio(); piano(mat('f','#BDB0FF',.6))
    c=bpy.data.curves.new('c','CURVE'); c.dimensions='3D'; c.bevel_depth=.74; c.bevel_resolution=16; c.use_fill_caps=True; sp=c.splines.new('POLY'); pt=arco(-.3,0,1.8,52,308,90); sp.points.add(len(pt)-1)
    for i,(x,y) in enumerate(pt): sp.points[i].co=(x,y,0,1)
    m=mat('t','#2A17C9',.28,coat=.6); o=bpy.data.objects.new('c',c); o.location=(0,-.1,.95); bpy.context.collection.objects.link(o); o.data.materials.append(m)
    for x,y in(pt[0],pt[-1]): bpy.ops.mesh.primitive_uv_sphere_add(radius=.74,segments=64,ring_count=32,location=(x,y-.1,.95)); bpy.ops.object.shade_smooth(); bpy.context.object.data.materials.append(m)
    g=moneta(mat('o','#FF8A1F',.25,.1,coat=.6),mat('o2','#FFC37A',.3),1.0,.42); gruppo(g,(1.5,-.1,1.35),(-10,20,0))
    luce((-5,6,9),900,5); luce((6,2,7),300,6,(1,.9,1)); camera()

# Uso: scena.py <cartella>  -> tutti i formati del logo «C con moneta».
def tutto(d):
    global SOLO,OMBRA
    c=lambda k:setattr(bpy.context.scene.camera.data,'ortho_scale',k)
    cmoneta(); c(7.2); scatta(d+'/icona.png',1024,96)                       # icona intera (72 dp visibili)
    cmoneta(); c(10.8); scatta(d+'/adattiva.png',432,128)                      # 108 dp: sfondo dell'icona adattiva
    SOLO=True; cmoneta(); bpy.context.scene.world.node_tree.nodes['Background'].inputs[0].default_value=hexl('#7D6BFF'); c(5.9); scatta(d+'/logo.png',768,96); SOLO=False              # solo la C, senza ombra
if __name__=='__main__': tutto(sys.argv[1])
