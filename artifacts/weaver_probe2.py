import json, struct, math
import numpy as np

P = r"C:\Users\Frank\source\GodotGame\GroveGodot\assets\models\props\weaver_spider.glb"
f = open(P, 'rb')
struct.unpack('<III', f.read(12))
clen, ctype = struct.unpack('<II', f.read(8))
J = json.loads(f.read(clen).decode('utf-8'))
padlen = (4 - clen % 4) % 4
f.seek(12 + 8 + clen + padlen)
blen, btype = struct.unpack('<II', f.read(8))
BIN = f.read(blen)
f.close()

nodes = J['nodes']
parent = {}
for i, n in enumerate(nodes):
    for c in n.get('children', []):
        parent[c] = i

def mat_of(n):
    if 'matrix' in n:
        return np.array(n['matrix'], dtype=float).reshape(4, 4).T
    T = np.eye(4)
    if 'scale' in n:
        T = np.diag(list(n['scale']) + [1.0]) @ T
    if 'rotation' in n:
        x, y, z, w = n['rotation']
        R = np.array([[1-2*(y*y+z*z), 2*(x*y-z*w), 2*(x*z+y*w), 0],
                      [2*(x*y+z*w), 1-2*(x*x+z*z), 2*(y*z-x*w), 0],
                      [2*(x*z-y*w), 2*(y*z+x*w), 1-2*(x*x+y*y), 0],
                      [0,0,0,1]], dtype=float)
        T = R @ T
    if 'translation' in n:
        Tr = np.eye(4); Tr[:3,3] = n['translation']; T = Tr @ T
    return T

glob = {}
def gm(i):
    if i in glob: return glob[i]
    M = mat_of(nodes[i])
    if i in parent: M = gm(parent[i]) @ M
    glob[i] = M
    return M

def acc(idx):
    a = J['accessors'][idx]
    bv = J['bufferViews'][a['bufferView']]
    off = bv.get('byteOffset', 0) + a.get('byteOffset', 0)
    ncomp = {'SCALAR':1,'VEC2':2,'VEC3':3,'VEC4':4,'MAT4':16}[a['type']]
    ct = {5126:('f',4),5125:('I',4),5123:('H',2),5121:('B',1),5122:('h',2),5120:('b',1)}
    fmt, sz = ct[a['componentType']]
    stride = bv.get('byteStride') or (ncomp*sz)
    out = np.empty((a['count'], ncomp), dtype=float)
    for i in range(a['count']):
        out[i] = struct.unpack_from('<'+fmt*ncomp, BIN, off + i*stride)
    if a.get('normalized') and a['componentType'] in (5121,5123):
        out /= (255.0 if a['componentType']==5121 else 65535.0)
    return out

skin = J['skins'][0]
joints = skin['joints']
name = {j: nodes[j].get('name') for j in joints}
idx_of_name = {nodes[j].get('name'): k for k, j in enumerate(joints)}   # index INTO joints array
node_of_name = {nodes[j].get('name'): j for j in joints}

prim = J['meshes'][0]['primitives'][0]
POS = acc(prim['attributes']['POSITION'])
JT = acc(prim['attributes']['JOINTS_0']).astype(int)
WT = acc(prim['attributes']['WEIGHTS_0'])
print("verts", len(POS))

# ---- dominant joint per vertex ----
dom = JT[np.arange(len(POS)), np.argmax(WT, axis=1)]

LEGS = {
 'L': [27, 36, 33, 15, 21],   # front -> back, +X side
 'R': [24, 39, 30, 12, 18],   # front -> back, -X side
}

def gpos(nm): return gm(node_of_name[nm])[:3, 3]
def gbas(nm): return gm(node_of_name[nm])[:3, :3]

bo = gpos('Bone_001')

print("\n=== VISUAL TIP of each foot bone (farthest skinned vertex along the foot bone's +Y) ===")
res = {}
for side, arr in LEGS.items():
    for k, n in enumerate(arr):
        ft = f'Bone_{n-2:03d}'
        ji = idx_of_name[ft]
        sel = np.where(dom == ji)[0]
        fp = gpos(ft)
        yax = gbas(ft)[:, 1]; yax = yax/np.linalg.norm(yax)
        if len(sel) == 0:
            print(ft, "NO dominant verts"); continue
        v = POS[sel] - fp
        proj = v @ yax
        far = sel[np.argmax(proj)]
        tip = POS[far]
        lowest = POS[sel][np.argmin(POS[sel][:,1])]
        res[(side,k)] = (ft, fp, tip, proj.max(), lowest)
        print(f"{side}{k} {ft}: nverts={len(sel)} bone_origin={np.round(fp,4)}")
        print(f"     visual tip (max along +Y) = {np.round(tip,4)}  extra bone length = {proj.max():.4f}")
        print(f"     LOWEST skinned vertex     = {np.round(lowest,4)}")

print("\n=== FOOT-TIP (visual) relative to BODY ORIGIN, model units ===")
tips = []
for side, arr in LEGS.items():
    for k, n in enumerate(arr):
        ft, fp, tip, ext, low = res[(side,k)]
        r = tip - bo
        tips.append(tip)
        print(f"{side}{k}: dx={r[0]:+.4f} dy={r[1]:+.4f} dz={r[2]:+.4f} horiz={math.hypot(r[0],r[2]):.4f}  tipY_abs={tip[1]:.4f}")
tips = np.array(tips)
print("visual tip Y: min %.4f max %.4f mean %.4f" % (tips[:,1].min(), tips[:,1].max(), tips[:,1].mean()))
print("body origin Y %.4f -> above mean VISUAL tip plane %.4f" % (bo[1], bo[1]-tips[:,1].mean()))
print("mesh min Y = %.6f (AABB floor)" % POS[:,1].min())
print("body origin above MESH FLOOR: %.4f" % bo[1])

# ---- FORWARD AXIS PROOF: where is the mass? ----
print("\n=== FORWARD AXIS EVIDENCE ===")
# body-only verts (dominant joint == Bone_001) and abdomen chain
def vsel(names):
    ids = [idx_of_name[n] for n in names if n in idx_of_name]
    return np.where(np.isin(dom, ids))[0]

grp = {
 'Bone_001 (body/thorax)': ['Bone_001'],
 'chain003 (002,003)':     ['Bone_002','Bone_003'],
 'chain006 (004,005,006)': ['Bone_004','Bone_005','Bone_006'],
 'chain009 (007,008,009)': ['Bone_007','Bone_008','Bone_009'],
}
for gname, names in grp.items():
    s = vsel(names)
    if len(s)==0: print(gname, 'none'); continue
    c = POS[s].mean(axis=0)
    mn = POS[s].min(axis=0); mx = POS[s].max(axis=0)
    print(f"{gname}: n={len(s)} centroid={np.round(c-bo,3)} size={np.round(mx-mn,3)}")

# gross vertex mass fore/aft of body origin
zf = POS[:,2] > bo[2]
print(f"verts with z > body z: {zf.sum()}  z < body z: {(~zf).sum()}")
print("mesh z range %.3f .. %.3f (body z %.3f)" % (POS[:,2].min(), POS[:,2].max(), bo[2]))
# widest cross-section slice along z
for z0 in np.arange(-2.0, 2.01, 0.4):
    s = np.where((POS[:,2] >= z0) & (POS[:,2] < z0+0.4))[0]
    if len(s)==0: continue
    print(f"  z[{z0:+.1f},{z0+0.4:+.1f}) n={len(s):5d} |x|max={np.abs(POS[s,0]).max():.2f} ymax={POS[s,1].max():.2f}")

# ---- per-bone lengths for chain 039 to confirm it is a LEG ----
print("\n=== chain 039 bone lengths ===")
for a,b in (('Bone_039','Bone_038'),('Bone_038','Bone_037')):
    print(a,'->',b, "%.4f" % np.linalg.norm(gpos(b)-gpos(a)))
print("Bone_039 hip rel body", np.round(gpos('Bone_039')-bo,4))

# ---- scale ----
h = POS[:,1].max()-POS[:,1].min()
print("\nmesh AABB size", np.round(POS.max(axis=0)-POS.min(axis=0),4), " Y used for scaling =", round(h,5))
for target in (0.455,):
    s = target/h
    print(f"target height {target} -> scale {s:.6f}")
    print("  body origin above mesh floor  : %.4f world" % (bo[1]*s))
    print("  body origin above VISUAL tips : %.4f world" % ((bo[1]-tips[:,1].mean())*s))
    print("  body origin above BONE tips   : %.4f world" % ((bo[1]-0.4997)*s))
    print("  mean tip horiz radius         : %.4f world" % (np.mean([math.hypot(*(t-bo)[[0,2]]) for t in tips])*s))
