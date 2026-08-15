import json, struct, math
import numpy as np

P = r"C:\Users\Frank\source\GodotGame\GroveGodot\assets\models\props\weaver_spider.glb"
f=open(P,'rb'); struct.unpack('<III',f.read(12)); clen,_=struct.unpack('<II',f.read(8))
J=json.loads(f.read(clen).decode()); f.seek(12+8+clen+((4-clen%4)%4))
blen,_=struct.unpack('<II',f.read(8)); BIN=f.read(blen); f.close()
nodes=J['nodes']; par={}
for i,n in enumerate(nodes):
    for c in n.get('children',[]): par[c]=i
def mat(n):
    if 'matrix' in n: return np.array(n['matrix']).reshape(4,4).T
    T=np.eye(4)
    if 'scale' in n: T=np.diag(list(n['scale'])+[1.])@T
    if 'rotation' in n:
        x,y,z,w=n['rotation']
        T=np.array([[1-2*(y*y+z*z),2*(x*y-z*w),2*(x*z+y*w),0],[2*(x*y+z*w),1-2*(x*x+z*z),2*(y*z-x*w),0],[2*(x*z-y*w),2*(y*z+x*w),1-2*(x*x+y*y),0],[0,0,0,1]])@T
    if 'translation' in n:
        Tr=np.eye(4); Tr[:3,3]=n['translation']; T=Tr@T
    return T
G={}
def gm(i):
    if i in G: return G[i]
    M=mat(nodes[i])
    if i in par: M=gm(par[i])@M
    G[i]=M; return M
def acc(i):
    a=J['accessors'][i]; bv=J['bufferViews'][a['bufferView']]
    off=bv.get('byteOffset',0)+a.get('byteOffset',0); nc={'SCALAR':1,'VEC2':2,'VEC3':3,'VEC4':4}[a['type']]
    ct={5126:('f',4),5125:('I',4),5123:('H',2),5121:('B',1)}; fmt,sz=ct[a['componentType']]
    st=bv.get('byteStride') or nc*sz; o=np.empty((a['count'],nc))
    for k in range(a['count']): o[k]=struct.unpack_from('<'+fmt*nc,BIN,off+k*st)
    return o
joints=J['skins'][0]['joints']; nod={nodes[j].get('name'):j for j in joints}; ji={nodes[j].get('name'):k for k,j in enumerate(joints)}
prim=J['meshes'][0]['primitives'][0]
POS=acc(prim['attributes']['POSITION']); JT=acc(prim['attributes']['JOINTS_0']).astype(int); WT=acc(prim['attributes']['WEIGHTS_0'])
dom=JT[np.arange(len(POS)),np.argmax(WT,axis=1)]
gp=lambda n: gm(nod[n])[:3,3]; gb=lambda n: gm(nod[n])[:3,:3]

S = 0.455/1.7      # runtime-confirmed uniform scale
bo = gp('Bone_001')
ORDER=[('L',[27,36,33,15,21]),('R',[24,39,30,12,18])]   # front -> back, +X side then -X side

print("SCALE model->world = %.6f   (Build(0.455) / mesh AABB Y 1.70000)" % S)
print("Weaver node origin == model y=0 == mesh floor.  Runtime: body bone at weaver-local y=%.5f\n" % (bo[1]*S))
hdr = "leg  hip                          knee                         footbone                     visualtip                    L1     L2     Ltars  reach  rest_ext"
print(hdr)
rows=[]
for side,arr in ORDER:
    for k,n in enumerate(arr):
        h=f'Bone_{n:03d}'; kn=f'Bone_{n-1:03d}'; ft=f'Bone_{n-2:03d}'
        hp,kp,fp=gp(h),gp(kn),gp(ft)
        sel=np.where(dom==ji[ft])[0]; yax=gb(ft)[:,1]; yax/=np.linalg.norm(yax)
        tip=POS[sel][np.argmax((POS[sel]-fp)@yax)]
        l1=np.linalg.norm(kp-hp); l2=np.linalg.norm(fp-kp); l3=np.linalg.norm(tip-fp)
        ext=np.linalg.norm(fp-hp)/(l1+l2)
        rows.append((side,k,n,hp,kp,fp,tip,l1,l2,l3,ext))
        print(f"{side}{k}/{n:03d} {np.round(hp,3)} {np.round(kp,3)} {np.round(fp,3)} {np.round(tip,3)} {l1:.3f}  {l2:.3f}  {l3:.3f}  {l1+l2:.3f}  {ext*100:.0f}%")

print("\n--- SAME, WORLD UNITS (x %.6f), relative to the WEAVER NODE ORIGIN (= foot plane) ---" % S)
print("leg     hip(world)                    visualtip(world)              L1w    L2w    Ltarsw reachw  tip_r  tip_dy_from_hip")
for (side,k,n,hp,kp,fp,tip,l1,l2,l3,ext) in rows:
    hw=hp*S; tw=tip*S
    print(f"{side}{k}/{n:03d} {np.round(hw,4)} {np.round(tw,4)} {l1*S:.4f} {l2*S:.4f} {l3*S:.4f} {(l1+l2)*S:.4f} {math.hypot(tw[0],tw[2]):.4f} {tw[1]-hw[1]:+.4f}")

tips=np.array([r[6] for r in rows]); hips=np.array([r[3] for r in rows])
print("\n=== REST STANCE (the number the failed IK did not have) ===")
print("model units:")
print("  body bone Bone_001 Y                       %.4f" % bo[1])
print("  mean VISUAL toe Y                          %.4f  (min %.4f max %.4f)" % (tips[:,1].mean(), tips[:,1].min(), tips[:,1].max()))
print("  body bone ABOVE toe plane                  %.4f" % (bo[1]-tips[:,1].mean()))
print("  mean hip Y                                 %.4f" % hips[:,1].mean())
print("  hip ABOVE toe plane                        %.4f" % (hips[:,1].mean()-tips[:,1].mean()))
print("  mean toe horizontal radius from body axis  %.4f" % np.mean([math.hypot(t[0]-bo[0],t[2]-bo[2]) for t in tips]))
print("  mean hip horizontal radius                 %.4f" % np.mean([math.hypot(h[0]-bo[0],h[2]-bo[2]) for h in hips]))
print("  mean hip->toe horizontal run               %.4f" % np.mean([math.hypot(t[0]-h[0],t[2]-h[2]) for t,h in zip(tips,hips)]))
print("  mean hip->toe vertical drop                %.4f" % np.mean([h[1]-t[1] for t,h in zip(tips,hips)]))
print("  mean hip->toe straight distance            %.4f" % np.mean([np.linalg.norm(t-h) for t,h in zip(tips,hips)]))
print("  mean full reach L1+L2+Ltarsus              %.4f" % np.mean([r[7]+r[8]+r[9] for r in rows]))
print("  rest extension (hip->toe / full reach)     %.1f%%" % (100*np.mean([np.linalg.norm(t-h) for t,h in zip(tips,hips)])/np.mean([r[7]+r[8]+r[9] for r in rows])))
print("world units (x %.6f):" % S)
for lbl,v in (("body bone above toe plane",bo[1]-tips[:,1].mean()),("hip above toe plane",hips[:,1].mean()-tips[:,1].mean()),
              ("body bone above WEAVER ORIGIN",bo[1]),("toe plane above WEAVER ORIGIN",tips[:,1].mean()),
              ("toe ring radius",np.mean([math.hypot(t[0]-bo[0],t[2]-bo[2]) for t in tips])),
              ("hip ring radius",np.mean([math.hypot(h[0]-bo[0],h[2]-bo[2]) for h in hips])),
              ("hip->toe horiz run",np.mean([math.hypot(t[0]-h[0],t[2]-h[2]) for t,h in zip(tips,hips)])),
              ("hip->toe vert drop",np.mean([h[1]-t[1] for t,h in zip(tips,hips)])),
              ("hip->toe distance",np.mean([np.linalg.norm(t-h) for t,h in zip(tips,hips)])),
              ("full reach L1+L2+Lt",np.mean([r[7]+r[8]+r[9] for r in rows])),
              ("2-bone reach L1+L2",np.mean([r[7]+r[8] for r in rows]))):
    print("  %-32s %.4f" % (lbl, v*S))

print("\n=== which local axis runs DOWN each bone ===")
for (side,k,n,hp,kp,fp,tip,l1,l2,l3,ext) in rows:
    h=f'Bone_{n:03d}'; kn=f'Bone_{n-1:03d}'; ft=f'Bone_{n-2:03d}'
    a=np.linalg.inv(gb(h))@((kp-hp)/l1); a/=np.linalg.norm(a)
    b=np.linalg.inv(gb(kn))@((fp-kp)/l2); b/=np.linalg.norm(b)
    c=np.linalg.inv(gb(ft))@((tip-fp)/l3); c/=np.linalg.norm(c)
    print(f"{side}{k}/{n:03d} hip->knee {np.round(a,4)}  knee->foot {np.round(b,4)}  foot->tip {np.round(c,4)}")

print("\n=== knee pole (rest bend offset from the hip->foot line), model units ===")
for (side,k,n,hp,kp,fp,tip,l1,l2,l3,ext) in rows:
    sd=(fp-hp); sd/=np.linalg.norm(sd); off=kp-hp; pol=off-sd*(off@sd)
    print(f"{side}{k}/{n:03d} pole={np.round(pol/np.linalg.norm(pol),4)} |pole|={np.linalg.norm(pol):.4f}  (knee is {'ABOVE' if pol[1]>0 else 'below'} the hip->foot line by {pol[1]:+.4f})")

print("\n=== phase order check: hip Z (front->back) and hip X (side) rel body ===")
for side,arr in ORDER:
    print(side, [(n, round(float(gp(f'Bone_{n:03d}')[2]-bo[2]),3), round(float(gp(f'Bone_{n:03d}')[0]-bo[0]),3)) for n in arr])
