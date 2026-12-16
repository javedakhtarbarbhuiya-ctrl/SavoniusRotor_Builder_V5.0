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
    say('DIM %r %r %r %r'%(S[3]-S[0],S[4]-S[1],(B[3]-B[0])*(B[4]-B[1])*(B[5]-B[2]),(R[1]+R[4])/2))
    Delete.Execute(Selection.Create(solid))
    rot.SetName('rotating_fluid'); sta.SetName('stationary_fluid')
    sides={'inlet':(0,B[0]),'outlet':(0,B[3]),'bottom':(1,B[1]),'top':(1,B[4]),'side_right':(2,B[2]),'side_left':(2,B[5])}
    groups={}
    for f in sta.Faces:
        q=box(f)
        for n,(ax,v) in sides.items():
            if abs(q[ax]-v)<1e-5 and abs(q[ax+3]-v)<1e-5: groups.setdefault(n,[]).append(f); break
        else: groups.setdefault('interface',[]).append(f)
    for f in rot.Faces:
        q=box(f); outer=q[3]>R[3]-1e-4 or q[0]<R[0]+1e-4
        groups.setdefault('interface' if outer else 'rotor_wall',[]).append(f)
    for n in sides.keys()+['interface','rotor_wall']: name(n,groups.get(n))
    o=ShareTopologyOptions(); o.Tolerance=MM(0.01)
    if not ShareTopology.FindAndFix(o).Success: raise Exception('The rotating and stationary zones could not be joined.')
    DocumentSave.Execute(OUT)
    say('OK')
except Exception as x: say('FAILED '+str(x))
