import json, struct, zlib, math
import numpy as np

P = r"C:\Users\Frank\source\GodotGame\GroveGodot\assets\models\props\weaver_spider.glb"
f = open(P, 'rb'); struct.unpack('<III', f.read(12))
clen, _ = struct.unpack('<II', f.read(8))
J = json.loads(f.read(clen).decode('utf-8'))
f.seek(12 + 8 + clen + ((4 - clen % 4) % 4))
blen, _ = struct.unpack('<II', f.read(8)); BIN = f.read(blen); f.close()

def acc(idx):
    a = J['accessors'][idx]; bv = J['bufferViews'][a['bufferView']]
    off = bv.get('byteOffset',0)+a.get('byteOffset',0)
    nc = {'SCALAR':1,'VEC2':2,'VEC3':3,'VEC4':4}[a['type']]
    ct = {5126:('f',4),5125:('I',4),5123:('H',2),5121:('B',1)}
    fmt, sz = ct[a['componentType']]; stride = bv.get('byteStride') or nc*sz
    o = np.empty((a['count'], nc))
    for i in range(a['count']): o[i] = struct.unpack_from('<'+fmt*nc, BIN, off+i*stride)
    return o

prim = J['meshes'][0]['primitives'][0]
POS = acc(prim['attributes']['POSITION'])
IDX = acc(prim['indices']).astype(int).ravel()
NRM = acc(prim['attributes']['NORMAL'])
tris = IDX.reshape(-1,3)
print("tris", len(tris))

W, H = 900, 500
def render(path, ax_h, ax_v, flip_v, title):
    # painter's algorithm on triangles, depth = remaining axis
    ax_d = 3 - ax_h - ax_v
    xs = POS[:,ax_h]; ys = POS[:,ax_v]
    x0,x1 = xs.min(), xs.max(); y0,y1 = ys.min(), ys.max()
    s = min((W-20)/(x1-x0), (H-20)/(y1-y0))
    ox = (W - (x1-x0)*s)*0.5; oy = (H - (y1-y0)*s)*0.5
    pad = 0.0
    img = np.zeros((H, W, 3), dtype=np.uint8)
    zbuf = np.full((H, W), -1e9)
    order = np.argsort(POS[tris][:,:,ax_d].mean(axis=1))
    light = np.array([0.4, 0.7, 0.55]); light /= np.linalg.norm(light)
    for t in order:
        tri = tris[t]
        p = POS[tri]
        px = ((p[:,ax_h]-x0)*s + ox).astype(int)
        py = ((p[:,ax_v]-y0)*s + oy).astype(int)
        if flip_v: py = H-1-py
        px = np.clip(px, 0, W-1); py = np.clip(py, 0, H-1)
        n = NRM[tri].mean(axis=0)
        nl = np.linalg.norm(n); n = n/nl if nl>1e-6 else np.array([0,1,0])
        sh = 0.25 + 0.75*max(0.0, abs(float(n@light)))
        c = np.array([sh*235, sh*225, sh*205], dtype=np.uint8)
        d = float(p[:,ax_d].mean())
        x_lo, x_hi = px.min(), px.max()+1; y_lo, y_hi = py.min(), py.max()+1
        for yy in range(y_lo, y_hi):
            for xx in range(x_lo, x_hi):
                if zbuf[yy,xx] < d:
                    zbuf[yy,xx] = d; img[yy,xx] = c
    # PNG
    raw = b''.join(b'\x00'+img[r].tobytes() for r in range(H))
    def chunk(t, d):
        c = t+d
        return struct.pack('>I', len(d))+c+struct.pack('>I', zlib.crc32(c)&0xffffffff)
    png = b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR', struct.pack('>IIBBBBB', W,H,8,2,0,0,0))+chunk(b'IDAT', zlib.compress(raw,6))+chunk(b'IEND', b'')
    open(path,'wb').write(png)
    print(path, title, "h-axis", 'XYZ'[ax_h], "->right, v-axis", 'XYZ'[ax_v])

# SIDE view: horizontal = Z (so +Z is to the RIGHT), vertical = Y up
render(r"C:\Users\Frank\source\GodotGame\GroveGodot\artifacts\weaver_side.png", 2, 1, True, "side: +Z right, +Y up")
# TOP view: horizontal = Z (+Z right), vertical = X
render(r"C:\Users\Frank\source\GodotGame\GroveGodot\artifacts\weaver_top.png", 2, 0, True, "top: +Z right, +X up")
