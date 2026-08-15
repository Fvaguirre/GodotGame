import math, pickle, json, struct

rad, C, A, E = pickle.load(open('artifacts/_rockmap.pkl', 'rb'))

def sub(a,b): return (a[0]-b[0],a[1]-b[1],a[2]-b[2])
def add(a,b): return (a[0]+b[0],a[1]+b[1],a[2]+b[2])
def mul(a,s): return (a[0]*s,a[1]*s,a[2]*s)
def dot(a,b): return a[0]*b[0]+a[1]*b[1]+a[2]*b[2]
def cross(a,b): return (a[1]*b[2]-a[2]*b[1],a[2]*b[0]-a[0]*b[2],a[0]*b[1]-a[1]*b[0])
def ln(v): return math.sqrt(dot(v,v))
def norm(v):
    L = ln(v)
    return mul(v,1.0/L) if L > 1e-9 else (0.0,1.0,0.0)

def R(a01,e01):
    af = a01*A-0.5; ef = max(0.0,min(1.0,e01))*E-0.5
    a0 = math.floor(af); e0 = math.floor(ef); ta = af-a0; te = ef-e0
    A0 = a0 % A; A1 = (A0+1) % A; E0 = max(0,min(E-1,e0)); E1 = max(0,min(E-1,e0+1))
    if e0 < 0 or e0 >= E-1: te = max(0.0,min(1.0,te))
    return (rad[A0][E0]*(1-ta)+rad[A1][E0]*ta)*(1-te) + (rad[A0][E1]*(1-ta)+rad[A1][E1]*ta)*te

def Rd(d): return R((math.atan2(d[0],d[2]) % (2*math.pi))/(2*math.pi), math.asin(max(-1,min(1,d[1])))/math.pi+0.5)
def surfdir(d): return add(C, mul(d, Rd(d)))
def tosurf(p):
    d = sub(p,C)
    if dot(d,d) < 1e-8: d = (0.0,1.0,0.0)
    return surfdir(norm(d))

def SN(p):
    d = norm(sub(p,C)); t1 = cross(d,(0,1,0))
    if dot(t1,t1) < 1e-6: t1 = cross(d,(1,0,0))
    t1 = norm(t1); t2 = norm(cross(d,t1)); eps = 0.09
    n = cross(sub(surfdir(norm(add(d,mul(t1,eps)))), surfdir(norm(sub(d,mul(t1,eps))))),
              sub(surfdir(norm(add(d,mul(t2,eps)))), surfdir(norm(sub(d,mul(t2,eps))))))
    if dot(n,d) < 0: n = mul(n,-1)
    return norm(n)

def Drop(p,n):
    for _ in range(4):
        d = sub(p,C); r = ln(d)
        if r < 1e-5: return p
        dr = mul(d,1.0/r); gap = r - Rd(dr)
        if abs(gap) < 5e-4: break
        p = sub(p, mul(n, gap/max(0.25, dot(dr,n))))
    return p

b = open('assets/models/props/weaver_spider.glb','rb').read(); off = 12; ch = []
while off < len(b):
    l,t = struct.unpack_from('<II',b,off); off += 8; ch.append(b[off:off+l]); off += l
J = json.loads(ch[0].decode()); nodes = J['nodes']; nmm = {i:x.get('name','?') for i,x in enumerate(nodes)}
par = {}
for i,x in enumerate(nodes):
    for c in x.get('children',[]): par[c] = i
def trs(x):
    t = x.get('translation',[0,0,0]); r = x.get('rotation',[0,0,0,1]); s = x.get('scale',[1,1,1])
    q0,q1,q2,w = r
    RM = [[1-2*(q1*q1+q2*q2),2*(q0*q1-q2*w),2*(q0*q2+q1*w)],
          [2*(q0*q1+q2*w),1-2*(q0*q0+q2*q2),2*(q1*q2-q0*w)],
          [2*(q0*q2-q1*w),2*(q1*q2+q0*w),1-2*(q0*q0+q1*q1)]]
    return [[RM[i][j]*s[j] for j in range(3)]+[t[i]] for i in range(3)]+[[0,0,0,1]]
def mm(X,Y): return [[sum(X[i][k]*Y[k][j] for k in range(4)) for j in range(4)] for i in range(4)]
G = {}
def glob(i):
    if i in G: return G[i]
    M = trs(nodes[i])
    if i in par: M = mm(glob(par[i]),M)
    G[i] = M; return M
bn = {nmm[i]:i for i in range(len(nodes))}
def O(x):
    M = glob(bn[x]); return (M[0][3],M[1][3],M[2][3])

s = 0.455/1.70; TIP = 0.394; tipDrop = TIP*s
legs = [24,39,30,12,18,27,36,33,15,21]
HOME = []; HIP = []; L = []; TRIG = []; REACH = []
for h in legs:
    ft = O('Bone_%03d'%(h-2)); hp = O('Bone_%03d'%h); kn = O('Bone_%03d'%(h-1))
    HOME.append((ft[0]*s, ft[1]*s-tipDrop, ft[2]*s)); HIP.append((hp[0]*s,hp[1]*s,hp[2]*s))
    Lw = (math.dist(hp,kn)+math.dist(kn,ft))*s; L.append(Lw)
    REACH.append(0.95*Lw); TRIG.append(max(0.02, 0.95*Lw - math.dist(hp,ft)*s))

span = max(math.hypot(h[0],h[2]) for h in HOME); tipY = sum(h[1] for h in HOME)/10
arc = 0.5*tipDrop; StepDur = 0.09; Duty = 0.45; MaxSwing = 5; TurnGate = 0.30
vMax = Duty*2*(sum(TRIG)/10)/StepDur; turn = vMax/span
arriveR = O('Bone_006')[2]*s
print('span %.3f tipY %.4f vMax %.3f turn %.3f arriveR %.3f arc %.4f'%(span,tipY,vMax,turn,arriveR,arc))

def basis_from(f,n):
    z = norm(f); y = norm(n); x = norm(cross(y,z)); z = cross(x,y)
    return (x,y,z)
def bmul(B,v): return (B[0][0]*v[0]+B[1][0]*v[1]+B[2][0]*v[2],
                       B[0][1]*v[0]+B[1][1]*v[1]+B[2][1]*v[2],
                       B[0][2]*v[0]+B[1][2]*v[1]+B[2][2]*v[2])

def plant(base, B, i, n, extra):
    h = HOME[i]
    for it in range(4):
        p = Drop(add(add(base, bmul(B,h)), extra), n)
        hw = add(base, bmul(B,HIP[i]))
        if ln(sub(add(p,mul(n,tipDrop)), hw)) <= REACH[i] or it == 3: return p
        h = tuple(HIP[i][j] + (h[j]-HIP[i][j])*0.78 for j in range(3))
    return p

def standable(cand):
    n = SN(cand); f = cross(n,(0,1,0))
    if dot(f,f) < 1e-6: f = cross(n,(1,0,0))
    B = basis_from(norm(f),n)
    toe = [Drop(add(cand,bmul(B,HOME[i])),n) for i in range(10)]
    cen = mul((sum(t[0] for t in toe),sum(t[1] for t in toe),sum(t[2] for t in toe)),0.1)
    body = add(cand, mul(n, dot(sub(cen,cand),n)-tipY))
    for i in range(10):
        if ln(sub(add(toe[i],mul(n,tipDrop)), add(body,bmul(B,HIP[i])))) > REACH[i]: return False
    return True

def seat(p):
    d = norm(sub(p,C)); a01 = (math.atan2(d[0],d[2]) % (2*math.pi))/(2*math.pi)
    e = math.asin(max(-1,min(1,d[1])))/math.pi+0.5
    run = 0; first = None
    while e > 0.5:
        el = (e-0.5)*math.pi; az = a01*2*math.pi
        dd = (math.cos(el)*math.sin(az), math.sin(el), math.cos(el)*math.cos(az))
        cand = add(C, mul(dd, R(a01,e)))
        if standable(cand):
            if run == 0: first = cand
            run += 1
            if run >= 3: return first
        else:
            run = 0; first = None
        e -= 0.5/E
    return tosurf(p)

pos = seat((0,4.368,0))
print('SEAT', ['%.3f'%c for c in pos])
n = SN(pos); f = cross(n,(0,1,0))
if dot(f,f) < 1e-6: f = cross(n,(1,0,0))
head = norm(f); B = basis_from(head,n)
fp = [None]*10; fn = [None]*10
for _ in range(8):
    n = SN(pos)
    ff = sub(head, mul(n, dot(head,n)))
    if dot(ff,ff) > 1e-6: head = norm(ff)
    B = basis_from(head,n)
    for i in range(10):
        fp[i] = plant(pos,B,i,n,(0.0,0.0,0.0)); fn[i] = n
    cen = mul((sum(t[0] for t in fp),sum(t[1] for t in fp),sum(t[2] for t in fp)),0.1)
    pos = add(pos, mul(n, dot(sub(cen,pos),n)-tipY))
print('SETTLED', ['%.3f'%c for c in pos])
hprev = [plant(pos,B,i,n,(0.0,0.0,0.0)) for i in range(10)]
stepping = [False]*10; stepT = [0.0]*10; sfrom = [None]*10; sto = [None]*10; snn = [None]*10

tgt = tosurf((-0.801,2.893,1.869))
print('target on rock', ['%.3f'%c for c in tgt], 'dist %.3f'%math.dist(pos,tgt))

moving = True; dt = 1/60.0; t = 0.0
trace=[]
maxext = 0.0; slip = 0.0; prev = list(fp); turned = None; maxair = 0
while t < 10:
    n = SN(pos)
    if moving:
        to = sub(tgt,pos); togo = ln(to)
        if togo < arriveR: moving = False
        else:
            to = sub(to, mul(n,dot(to,n))); d = ln(to)
            if d < 1e-5: moving = False
            else:
                want = mul(to,1.0/d)
                cs = max(-1,min(1,dot(head,want))); ang = math.acos(cs); st = min(ang, turn*dt)
                if st > 1e-5:
                    ax = cross(head,want)
                    if dot(ax,ax) < 1e-8: ax = n
                    ax = norm(ax); co = math.cos(st); si = math.sin(st)
                    head = norm(add(add(mul(head,co), mul(cross(ax,head),si)), mul(ax, dot(ax,head)*(1-co))))
                if ang <= TurnGate:
                    if turned is None: turned = t
                    v = vMax*max(0.3, min(1.0, (togo-arriveR)/max(span,0.05)))
                    pos = add(pos, mul(head, min(v*dt,d))); pos = Drop(pos,n)
    ff = sub(head, mul(n, dot(head,n)))
    if dot(ff,ff) < 1e-6: ff = cross((0,1,0),n)
    head = norm(ff); B = basis_from(head,n)

    hnow = [plant(pos,B,i,n,(0.0,0.0,0.0)) for i in range(10)]
    air = sum(1 for x in stepping if x)
    for i in range(10):
        if not stepping[i]: continue
        stepT[i] += dt; u = min(1.0, stepT[i]/StepDur); e = u*u*(3-2*u)
        fp[i] = add(add(mul(sfrom[i],1-e), mul(sto[i],e)), mul(snn[i], math.sin(u*math.pi)*arc))
        if u >= 1.0: stepping[i] = False; air -= 1; fp[i] = sto[i]; fn[i] = snn[i]
    for i in range(10):
        if stepping[i] or air >= MaxSwing: continue
        home = hnow[i]
        if ln(sub(fp[i],home)) <= TRIG[i]: continue
        side = 0 if i < 5 else 1; k = i-side*5
        if k > 0 and stepping[side*5+k-1]: continue
        if k < 4 and stepping[side*5+k+1]: continue
        if stepping[(i+5)%10]: continue
        lead = mul(head,TRIG[i]) if moving else (0.0,0.0,0.0)
        hv = mul(sub(home, hprev[i]), 1.0/dt)
        hs = ln(hv); vcap = vMax + turn*span
        if hs > vcap: hv = mul(hv, vcap/hs)
        sfrom[i] = fp[i]; sto[i] = plant(pos,B,i,n,add(lead,mul(hv,StepDur))); snn[i] = n
        stepT[i] = 0.0; stepping[i] = True; air += 1
    maxair = max(maxair, air)

    cen = (0.0,0.0,0.0); c = 0
    for i in range(10):
        if not stepping[i]: cen = add(cen,fp[i]); c += 1
    if c:
        cen = mul(cen,1.0/c); pos = add(pos, mul(n, dot(sub(cen,pos),n)-tipY))
        d = sub(pos,C); r = ln(d)
        if r > 1e-5 and r < Rd(mul(d,1.0/r)): pos = Drop(pos,n)

    hprev = hnow
    mf = 0.0; worstleg=-1; worstdrift=0
    for i in range(10):
        hw = add(pos, bmul(B,HIP[i])); tg = add(fp[i], mul(n,tipDrop))
        rr = ln(sub(tg,hw))/L[i]
        if rr>mf: mf=rr; worstleg=i; worstdrift=ln(sub(fp[i],hnow[i]))
        if not stepping[i]: slip = max(slip, ln(sub(fp[i],prev[i])))
        prev[i] = fp[i]
    maxext = max(maxext, mf)
    trace.append((t, mf, pos[1], air, worstleg, worstdrift, stepping[worstleg]))
    t += dt
    if not moving: break

print('t=%.2fs  translation began at %s  final pos %s  dist to target %.3f'
      % (t, ('%.2f'%turned) if turned is not None else 'never',
         ['%.3f'%c for c in pos], math.dist(pos,tgt)))
print('max leg extension over the walk: %.3f L   max planted-foot slip per frame: %.6f   max legs airborne: %d'
      % (maxext, slip, maxair))

print('t     maxExt bodyY air')
for i,(tt,me,by,ai,wl,wd,st) in enumerate(trace):
    if i%8==0 or me>1.25: print('%.2f ext=%.3f y=%.3f air=%d leg=%d drift=%.3f swinging=%s'%(tt,me,by,ai,wl,wd,st))
