import numpy as np
def leb(nodes,x):
    s=0
    for i,xi in enumerate(nodes):
        l=1.0
        for j,xj in enumerate(nodes):
            if i!=j: l*=(x-xj)/(xi-xj)
        s+=abs(l)
    return s
def nearest8(t,x):
    d=sorted(range(len(t)), key=lambda i:(abs(t[i]-x), t[i]))
    return [t[i] for i in d[:8]]
worst=(0,None)
for r1 in np.linspace(0.1,1.0,19):
  for r2 in np.linspace(0.1,1.05,20):
    for n in (3,5,8,9,12,20):
      t=[0.0, r1]
      for i in range(1,n): t.append(t[-1]+1.0)
      t.append(t[-1]+r2)
      for x in np.linspace(t[0],t[-1],4001)[1:-1]:
        L=leb(nearest8(t,x),x)
        if L>worst[0]: worst=(L,(r1,r2,n,x))
print("uniform grids, ends 0.1..1.05:",worst)
t=list(range(8)); print("equispaced 8 nodes over [x0,x7]:", max(leb(t,x) for x in np.linspace(0,7,7001)))
