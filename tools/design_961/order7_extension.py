"""An order-7 continuous extension of RK8(7)13M on the 13 stages, f(t + h, y1) and the first three extra stages of
P. Stone's extension (17 stages): the weights of degree 8 that meet every condition up to order 7, y(1) = y1,
y'(0) = h f0 and y'(1) = h f1, and minimise the residuals of the 115 conditions of order 8. Not published: derived here
to measure what an extension of 3 extra evaluations would cost in accuracy. Design probe of #961, removed before the
merge. Usage: python3 order7_extension.py <RK78ButcherTableau.cs> > order7.cs"""
import sys
import numpy as np
import mpmath as mp
sys.argv = sys.argv[:2]
import contextlib, io
with contextlib.redirect_stdout(io.StringIO()):
    import order_conditions as oc

S7, M = 17, 8
idx = lambda i, m: i * M + (m - 1)
def phi(t): return list(oc.phi(t)[:S7])
eq_rows, eq_rhs, obj_rows, obj_rhs = [], [], [], []
for n in range(1, 9):
    for t in oc.all_trees[n]:
        ph = phi(t); g = float(oc.gamma(t))
        for m in range(1, M + 1):
            row = [mp.mpf(0)] * (S7 * M)
            for i in range(S7): row[idx(i, m)] = ph[i]
            rhs = (mp.mpf(1) / oc.gamma(t)) if m == n else mp.mpf(0)
            (eq_rows if n <= 7 else obj_rows).append(row); (eq_rhs if n <= 7 else obj_rhs).append(rhs)
bx = list(oc.bw[:S7]); b = [float(v) for v in bx]
one, zero = mp.mpf(1), mp.mpf(0)
for i in range(S7):
    row = [zero] * (S7 * M)
    for m in range(1, M + 1): row[idx(i, m)] = one
    eq_rows.append(row); eq_rhs.append(bx[i])                             # B_i(1) = b_i
    row = [zero] * (S7 * M); row[idx(i, 1)] = one
    eq_rows.append(row); eq_rhs.append(one if i == 0 else zero)           # B_i'(0) = delta_i1
    row = [zero] * (S7 * M)
    for m in range(1, M + 1): row[idx(i, m)] = mp.mpf(m)
    eq_rows.append(row); eq_rhs.append(one if i == 13 else zero)          # B_i'(1) = delta_i14
Cx, dx = eq_rows, eq_rhs
C = np.array([[float(v) for v in r] for r in eq_rows]); d = np.array([float(v) for v in eq_rhs])
E = np.array([[float(v) for v in r] for r in obj_rows]); e = np.array([float(v) for v in obj_rhs])
x0, *_ = np.linalg.lstsq(C, d, rcond=1e-12)
print(f"// constraint residual {np.max(np.abs(C @ x0 - d)):.1e}", file=sys.stderr)
U, s, Vt = np.linalg.svd(C)
rank = int(np.sum(s > 1e-10 * s[0]))
N = Vt[rank:].T
z, *_ = np.linalg.lstsq(E @ N, e - E @ x0, rcond=1e-12)
x = x0 + N @ z
# Iterative refinement of the constraints at 50 digits: the weights then meet them to the tableau's rationals
xm = [mp.mpf(float(v)) for v in x]
for it in range(6):
    r = [sum(Cx[k][j] * xm[j] for j in range(len(xm)) if Cx[k][j] != 0) - dx[k] for k in range(len(Cx))]
    worst = max(abs(v) for v in r)
    print(f"// refinement {it}: constraint residual {mp.nstr(worst, 3)}", file=sys.stderr)
    if worst < mp.mpf("1e-25"): break
    corr, *_ = np.linalg.lstsq(C, np.array([float(v) for v in r]), rcond=1e-12)
    xm = [xm[j] - mp.mpf(float(corr[j])) for j in range(len(xm))]
x = np.array([float(v) for v in xm])
print(f"// rank {rank} of {C.shape[1]}, constraints residual {np.max(np.abs(C @ x - d)):.1e}, order-8 residual "
      f"{np.max(np.abs(E @ x - e)):.2e} (Stone's order 8: 0)", file=sys.stderr)
beta = [[xm[idx(i, m)] for m in range(1, M + 1)] for i in range(S7)]
# DOPRI basis: th, th th1, th^2 th1, th^2 th1^2, th^3 th1^2, th^3 th1^3, th^4 th1^3, th^4 th1^4
P = np.polynomial.polynomial
basis = []
f = np.array([0.0, 1.0]); g = np.array([1.0, -1.0])
cur = f.copy()
for k in range(8):
    basis.append(np.pad(cur, (0, 9 - len(cur))))
    cur = P.polymul(cur, g if k % 2 == 0 else f)
Bm = mp.matrix([[mp.mpf(float(v)) for v in row] for row in np.array(basis).T[1:9]])  # exact small integers
D = []
for i in range(S7):
    sol = mp.lu_solve(Bm, mp.matrix(beta[i]))
    D.append([sol[k] for k in range(8)])
print("    internal static readonly double[][] D7 =\n    {")
for i in range(21):
    r = D[i] if i < S7 else [0.0] * 8
    print("        new[] {", ", ".join(repr(float(v)) for v in r), "},")
print("    };")
print(f"// check: d1 = b {mp.nstr(max(abs(D[i][0] - bx[i]) for i in range(S7)), 3)}, d2 = e1 - b "
      f"{mp.nstr(max(abs(D[i][1] - ((1 if i == 0 else 0) - bx[i])) for i in range(S7)), 3)}", file=sys.stderr)
