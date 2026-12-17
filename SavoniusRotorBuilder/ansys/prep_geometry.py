# Runs inside SpaceClaim (IronPython). SRC, OUT and LOG are written above this line by mesh.py.
# Removes the solid rotor, names the fluid faces and joins the two fluid zones at their interface.
def say(s):
    f=open(LOG,'a'); f.write(s+'\n'); f.close()
def box(o):
    b=o.Shape.GetBoundingBox(Matrix.Identity,True)
    return (b.MinCorner.X,b.MinCorner.Y,b.MinCorner.Z,b.MaxCorner.X,b.MaxCorner.Y,b.MaxCorner.Z)
def name(label,items):
    if not items: raise Exception('No faces found for '+label+'.')
    r=NamedSelection.Create(Selection.Create(items),Selection.Empty())
    NamedSelection.Rename(r.CreatedNamedSelection.Name,label)
try:
    DocumentOpen.Execute(SRC)
    bodies=sorted(list(GetRootPart().GetAllBodies()),key=lambda b:b.Shape.Volume)
    if len(bodies)!=3: raise Exception('Expected 3 bodies (rotor, rotating fluid, stationary fluid) but found %d. Build with the scope "Rotor + fluid and rotating zones".'%len(bodies))
    solid,rot,sta=bodies
    S=box(solid); R=box(rot); B=box(sta)
    if B[3]-B[0]<=B[5]-B[2]: raise Exception('The channel does not run along X. This file is from an older builder version; build it again.')
    dims=(S[3]-S[0],S[4]-S[1],(B[3]-B[0])*(B[4]-B[1])*(B[5]-B[2]),(R[1]+R[4])/2,(R[3]-R[0]-S[3]+S[0])/2)
    Delete.Execute(Selection.Create(solid))
    rot.SetName('rotating_fluid'); sta.SetName('stationary_fluid')
    sides={'inlet':(0,B[0]),'outlet':(0,B[3]),'bottom':(1,B[1]),'top':(1,B[4]),'side_right':(2,B[2]),'side_left':(2,B[5])}
    groups={}
    for f in sta.Faces:
        q=box(f)
        for n,(ax,v) in sides.items():
            if abs(q[ax]-v)<1e-5 and abs(q[ax+3]-v)<1e-5: groups.setdefault(n,[]).append(f); break
        else:
            # faces on the rotating zone, or walls of the floater and cage around it
            end=abs(q[4]-q[1])<1e-5 and (abs(q[1]-R[1])<1e-5 or abs(q[1]-R[4])<1e-5) and q[3]>R[3]-1e-4
            side=q[3]<R[3]+1e-4 and q[0]>R[0]-1e-4 and abs(q[1]-R[1])<1e-4 and abs(q[4]-R[4])<1e-4
            wide=q[3]-q[0]>3*(R[3]-R[0])/2 or q[3]>1.45*R[3]
            groups.setdefault('interface' if (end and q[3]<R[3]+1e-4) or side else 'floater_wall' if wide else 'cage_wall',[]).append(f)
    for f in rot.Faces:
        q=box(f); outer=q[3]>R[3]-1e-4 or q[0]<R[0]+1e-4
        groups.setdefault('interface' if outer else 'rotor_wall',[]).append(f)
    extra=[n for n in ('cage_wall','floater_wall') if n in groups]
    for n in sides.keys()+['interface','rotor_wall']+extra: name(n,groups.get(n))
    say('FACES '+', '.join('%s %d'%(n,len(g)) for n,g in sorted(groups.items())))
    say('DIM '+' '.join(repr(v) for v in dims+(1.0 if extra else 0.0,)))
    o=ShareTopologyOptions(); o.Tolerance=MM(0.01)
    if not ShareTopology.FindAndFix(o).Success: raise Exception('The rotating and stationary zones could not be joined.')
    DocumentSave.Execute(OUT)
    say('OK')
except Exception as x: say('FAILED '+str(x))
