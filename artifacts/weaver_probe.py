import json, struct, math, sys

P = r"C:\Users\Frank\source\GodotGame\GroveGodot\assets\models\props\weaver_spider.glb"
f = open(P, 'rb')
magic, ver, total = struct.unpack('<III', f.read(12))
clen, ctype = struct.unpack('<II', f.read(8))
J = json.loads(f.read(clen).decode('utf-8'))
# bin chunk
padlen = (4 - clen % 4) % 4
f.seek(12 + 8 + clen + padlen)
blen, btype = struct.unpack('<II', f.read(8))
BIN = f.read(blen)
f.close()

nodes = J['nodes']
print("== scene/nodes ==", len(nodes))
for i, n in enumerate(nodes[:6]):
    print(i, {k: v for k, v in n.items() if k != 'children'}, 'children' in n and len(n['children']))

def mat_of(n):
    import numpy as np
    if 'matrix' in n:
        m = n['matrix']
        # column major 4x4
        M = np.array(m, dtype=float).reshape(4, 4).T
        return M
    T = np.eye(4)
    if 'scale' in n:
        S = np.diag(list(n['scale']) + [1.0])
        T = T @ S
    if 'rotation' in n:
        x, y, z, w = n['rotation']
        R = np.array([
            [1-2*(y*y+z*z), 2*(x*y-z*w), 2*(x*z+y*w), 0],
            [2*(x*y+z*w), 1-2*(x*x+z*z), 2*(y*z-x*w), 0],
            [2*(x*z-y*w), 2*(y*z+x*w), 1-2*(x*x+y*y), 0],
            [0, 0, 0, 1]], dtype=float)
        T = R @ T
    if 'translation' in n:
        Tr = np.eye(4); Tr[:3, 3] = n['translation']
        T = Tr @ T
    return T

import numpy as np
parent = {}
for i, n in enumerate(nodes):
    for c in n.get('children', []):
        parent[c] = i

glob = {}
def gm(i):
    if i in glob: return glob[i]
    M = mat_of(nodes[i])
    if i in parent: M = gm(parent[i]) @ M
    glob[i] = M
    return M

name2idx = {}
for i, n in enumerate(nodes):
    nm = n.get('name', f'node{i}')
    name2idx[nm] = i

# skins
print("== skins ==")
for s in J.get('skins', []):
    print(s.get('name'), 'joints', len(s['joints']), 'skeleton', s.get('skeleton'))
skin = J['skins'][0]
joints = skin['joints']

# accessor reader
def acc(idx):
    a = J['accessors'][idx]
    bv = J['bufferViews'][a['bufferView']]
    off = bv.get('byteOffset', 0) + a.get('byteOffset', 0)
    ncomp = {'SCALAR':1,'VEC2':2,'VEC3':3,'VEC4':4,'MAT4':16}[a['type']]
    ctypes = {5126:('f',4),5125:('I',4),5123:('H',2),5121:('B',1),5122:('h',2),5120:('b',1)}
    fmt, sz = ctypes[a['componentType']]
    stride = bv.get('byteStride') or (ncomp*sz)
    out = []
    for i in range(a['count']):
        base = off + i*stride
        out.append(struct.unpack_from('<'+fmt*ncomp, BIN, base))
    return out

# mesh AABB from accessor min/max on POSITION
print("== meshes ==")
for mi, m in enumerate(J['meshes']):
    for pi, prim in enumerate(m['primitives']):
        pa = J['accessors'][prim['attributes']['POSITION']]
        print(m.get('name'), 'prim', pi, 'min', pa.get('min'), 'max', pa.get('max'), 'count', pa['count'])

# node that holds the mesh
for i, n in enumerate(nodes):
    if 'mesh' in n:
        print("mesh node", i, n.get('name'), 'M=\n', np.round(gm(i), 4))

print("\n== joint global rest transforms ==")
jn = {}
for j in joints:
    jn[nodes[j].get('name')] = j

def gpos(name):
    return gm(jn[name])[:3, 3]

def gbasis(name):
    M = gm(jn[name])[:3, :3]
    return M

body = 'Bone_001'
print("root Bone_000 pos", np.round(gpos('Bone_000'), 5))
print("body Bone_001 pos", np.round(gpos('Bone_001'), 5))
print("body Bone_001 basis (cols X,Y,Z)\n", np.round(gbasis('Bone_001'), 4))

# children of body
bidx = jn['Bone_001']
print("children of body:", [nodes[c].get('name') for c in nodes[bidx].get('children', [])])

LEFT = [21, 36, 27, 9, 18]
RIGHT = [24, 33, 30, 12, 15]

print("\n=== LEG TABLE (skeleton/model space, unscaled GLB units) ===")
rows = []
for side, arr in (('L', LEFT), ('R', RIGHT)):
    for k, n in enumerate(arr):
        h = f'Bone_{n:03d}'; kn = f'Bone_{n-1:03d}'; ft = f'Bone_{n-2:03d}'
        hp, kp, fp = gpos(h), gpos(kn), gpos(ft)
        # tip: does foot bone have a child?
        fch = nodes[jn[ft]].get('children', [])
        tip = gpos(nodes[fch[0]].get('name')) if fch else fp
        l1 = np.linalg.norm(kp-hp); l2 = np.linalg.norm(fp-kp); l3 = np.linalg.norm(tip-fp)
        rows.append((side, k, h, kn, ft, hp, kp, fp, tip, l1, l2, l3))
        print(f"{side}{k} {h}->{kn}->{ft} tipchild={[nodes[c].get('name') for c in fch]}")
        print(f"   hip  {np.round(hp,4)}")
        print(f"   knee {np.round(kp,4)}")
        print(f"   foot {np.round(fp,4)}")
        print(f"   tip  {np.round(tip,4)}")
        print(f"   L1={l1:.4f} L2={l2:.4f} L3={l3:.4f} reach(L1+L2)={l1+l2:.4f} full={l1+l2+l3:.4f}")
        # hip->knee direction in the HIP's own rest basis
        B = gbasis(h)
        # orthonormalize columns
        Q, _ = np.linalg.qr(B)
        d = (kp-hp)/max(l1, 1e-9)
        loc = np.linalg.inv(B) @ d
        loc = loc/np.linalg.norm(loc)
        print(f"   hip->knee in hip local basis: {np.round(loc,4)}")
        Bk = gbasis(kn)
        dk = (fp-kp)/max(l2, 1e-9)
        lock = np.linalg.inv(Bk) @ dk; lock = lock/np.linalg.norm(lock)
        print(f"   knee->foot in knee local basis: {np.round(lock,4)}")

np.save if False else None

# summary stats relative to body origin
bo = gpos('Bone_001')
print("\n=== TIPS relative to BODY ORIGIN Bone_001 ===")
for (side, k, h, kn, ft, hp, kp, fp, tip, l1, l2, l3) in rows:
    r = tip - bo
    print(f"{side}{k}: dx={r[0]:+.4f} dy={r[1]:+.4f} dz={r[2]:+.4f}  horiz={math.hypot(r[0],r[2]):.4f}")
print("\n=== HIPS relative to BODY ORIGIN ===")
for (side, k, h, kn, ft, hp, kp, fp, tip, l1, l2, l3) in rows:
    r = hp - bo
    print(f"{side}{k}: dx={r[0]:+.4f} dy={r[1]:+.4f} dz={r[2]:+.4f}")

tipsY = [r[8][1] for r in rows]
print("\nfoot-tip Y: min %.4f max %.4f mean %.4f" % (min(tipsY), max(tipsY), sum(tipsY)/len(tipsY)))
print("body origin Y %.4f  -> body above mean tip plane: %.4f" % (bo[1], bo[1]-sum(tipsY)/len(tipsY)))
print("root Bone_000 Y %.4f" % gpos('Bone_000')[1])

# other chains
print("\n=== NON-LEG CHAINS off body ===")
legset = set()
for arr in (LEFT, RIGHT):
    for n in arr:
        legset.add(f'Bone_{n:03d}')
for c in nodes[bidx].get('children', []):
    nm = nodes[c].get('name')
    if nm in legset: continue
    # walk chain
    chain = []
    cur = c
    while True:
        chain.append(nodes[cur].get('name'))
        ch = nodes[cur].get('children', [])
        if not ch: break
        cur = ch[0]
    p0 = gpos(chain[0]); pe = gpos(chain[-1])
    print(nm, "chain", chain, "start", np.round(p0-bo,4), "end", np.round(pe-bo,4), "len %.4f" % np.linalg.norm(pe-p0))
