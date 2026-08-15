import json, struct, zlib
import numpy as np

P = r"C:\Users\Frank\source\GodotGame\GroveGodot\assets\models\props\weaver_spider.glb"
f = open(P,'rb'); struct.unpack('<III', f.read(12))
clen,_ = struct.unpack('<II', f.read(8))
J = json.loads(f.read(clen).decode('utf-8'))
f.seek(12+8+clen+((4-clen%4)%4))
blen,_ = struct.unpack('<II', f.read(8)); BIN = f.read(blen); f.close()

def acc(i):
    a=J['accessors'][i]; bv=J['bufferViews'][a['bufferView']]
    off=bv.get('byteOffset',0)+a.get('byteOffset',0)
    nc={'SCALAR':1,'VEC2':2,'VEC3':3,'VEC4':4}[a['type']]
    ct={5126:('f',4),5125:('I',4),5123:('H',2),5121:('B',1)}
    fmt,sz=ct[a['componentType']]; st=bv.get('byteStride') or nc*sz
    o=np.empty((a['count'],nc))
    for k in range(a['count']): o[k]=struct.unpack_from('<'+fmt*nc,BIN,off+k*st)
    return o

nodes=J['nodes']; joints=J['skins'][0]['joints']
idx_of={nodes[j].get('name'):k for k,j in enumerate(joints)}
prim=J['meshes'][0]['primitives'][0]
POS=acc(prim['attributes']['POSITION']); NRM=acc(prim['attributes']['NORMAL'])
IDX=acc(prim['indices']).astype(int).ravel(); tris=IDX.reshape(-1,3)
JT=acc(prim['attributes']['JOINTS_0']).astype(int); WT=acc(prim['attributes']['WEIGHTS_0'])
dom=JT[np.arange(len(POS)),np.argmax(WT,axis=1)]

GRP={}
for n in ('Bone_002','Bone_003'): GRP[idx_of[n]]=np.array([255,60,60])      # chain 003  RED
for n in ('Bone_004','Bone_005','Bone_006'): GRP[idx_of[n]]=np.array([60,255,60])  # chain 006 GREEN
for n in ('Bone_007','Bone_008','Bone_009'): GRP[idx_of[n]]=np.array([60,140,255]) # chain 009 BLUE
DEF=np.array([215,205,190])
vcol=np.array([GRP.get(int(d),DEF) for d in dom],dtype=float)

W,H=900,500
def render(path,ah,av,flip):
    ad=3-ah-av
    x0,x1=POS[:,ah].min(),POS[:,ah].max(); y0,y1=POS[:,av].min(),POS[:,av].max()
    s=min((W-20)/(x1-x0),(H-20)/(y1-y0)); ox=(W-(x1-x0)*s)*.5; oy=(H-(y1-y0)*s)*.5
    img=np.zeros((H,W,3),np.uint8); zb=np.full((H,W),-1e9)
    L=np.array([.4,.7,.55]); L/=np.linalg.norm(L)
    for t in np.argsort(POS[tris][:,:,ad].mean(axis=1)):
        tr=tris[t]; p=POS[tr]
        px=((p[:,ah]-x0)*s+ox).astype(int); py=((p[:,av]-y0)*s+oy).astype(int)
        if flip: py=H-1-py
        px=np.clip(px,0,W-1); py=np.clip(py,0,H-1)
        n=NRM[tr].mean(axis=0); nl=np.linalg.norm(n); n=n/nl if nl>1e-6 else np.array([0,1,0])
        sh=.3+.7*max(0.,abs(float(n@L)))
        c=np.clip(vcol[tr].mean(axis=0)*sh,0,255).astype(np.uint8)
        d=float(p[:,ad].mean())
        for yy in range(py.min(),py.max()+1):
            for xx in range(px.min(),px.max()+1):
                if zb[yy,xx]<d: zb[yy,xx]=d; img[yy,xx]=c
    raw=b''.join(b'\x00'+img[r].tobytes() for r in range(H))
    def ch(t,d):
        c=t+d; return struct.pack('>I',len(d))+c+struct.pack('>I',zlib.crc32(c)&0xffffffff)
    open(path,'wb').write(b'\x89PNG\r\n\x1a\n'+ch(b'IHDR',struct.pack('>IIBBBBB',W,H,8,2,0,0,0))+ch(b'IDAT',zlib.compress(raw,6))+ch(b'IEND',b''))
    print(path)

render(r"C:\Users\Frank\source\GodotGame\GroveGodot\artifacts\weaver_top_grp.png",2,0,True)
