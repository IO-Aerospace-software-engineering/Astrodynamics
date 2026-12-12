"""Check P. Stone's interpolant for RK8(7)13M against the B-series order conditions, with the tableau of
RK78ButcherTableau.cs read from the library (rationals) and the extension at 40 digits. Design probe of #961,
removed before the merge. Usage: python3 order_conditions.py <path to RK78ButcherTableau.cs>"""
import re, sys
from fractions import Fraction
import mpmath as mp
from stone_rk87_dense import C_EXTRA, A_EXTRA, B_DENSE

mp.mp.dps = 50
src = open(sys.argv[1]).read()

def arr(name):
    m = re.search(r"public static readonly double\[\]\s+" + name + r"\s*=\s*\{(.*?)\};", src, re.S)
    return [parse(x) for x in re.findall(r"-?[\d.]+\s*/\s*[\d.]+|-?[\d.]+", strip(m.group(1)))]

def strip(s):
    return re.sub(r"//[^\n]*", "", s)

def parse(x):
    if "/" in x:
        p, q = x.split("/")
        return Fraction(p.strip().replace(".0", "")) / Fraction(q.strip().replace(".0", ""))
    return Fraction(x.replace(".0", "") if x.endswith(".0") else x)

C = arr("C"); B = arr("B"); BH = arr("BHat")
m = re.search(r"public static readonly double\[\]\[\]\s+A\s*=\s*\{(.*?)\n    \};", src, re.S)
rows = re.findall(r"new\[\]\s*\{(.*?)\}", strip(m.group(1)), re.S)
A = [[parse(x) for x in re.findall(r"-?[\d.]+\s*/\s*[\d.]+|-?[\d.]+", r)] for r in rows]
S0 = 13
assert len(C) == 13 and len(A) == 13

# Extended tableau, 21 stages, 1-based in Stone's numbering, 0-based here
S = 21
a = [[mp.mpf(0)] * S for _ in range(S)]
c = [mp.mpf(0)] * S
for i in range(S0):
    c[i] = mp.mpf(C[i].numerator) / C[i].denominator
    for j in range(i):
        a[i][j] = mp.mpf(A[i][j].numerator) / A[i][j].denominator
# stage 14: f(t + h, y1)
c[13] = mp.mpf(1)
for j in range(S0):
    a[13][j] = mp.mpf(B[j].numerator) / B[j].denominator
for s, row in A_EXTRA.items():
    c[s - 1] = mp.mpf(C_EXTRA[s])
    for j, v in row.items():
        a[s - 1][j - 1] = mp.mpf(v)

# row sums equal c (consistency of the transcription)
rowsum = [abs(sum(a[i]) - c[i]) for i in range(S)]
print("max |sum_j a_ij - c_i|, method stages:", mp.nstr(max(rowsum[:13]), 3), " extra stages:", mp.nstr(max(rowsum[13:]), 3))

# Rooted trees up to order 9: a tree is a sorted tuple of its children
def trees(n, memo={}):
    if n in memo: return memo[n]
    if n == 1:
        memo[1] = [()]; return memo[1]
    out = set()
    def forests(total, maxt):
        # multisets of trees with total order `total`, each child <= maxt in a fixed total order
        if total == 0:
            yield (); return
        for k in range(1, total + 1):
            for t in trees(k):
                key = (k, t)
                if maxt is not None and key > maxt: continue
                for rest in forests(total - k, key):
                    yield (t,) + rest
    for f in forests(n - 1, None):
        out.add(tuple(sorted(f, key=lambda t: (order(t), t))))
    memo[n] = sorted(out, key=str)
    return memo[n]

def order(t): return 1 + sum(order(u) for u in t)
def gamma(t):
    g = order(t)
    for u in t: g *= gamma(u)
    return g

phicache = {}
def phi(t):
    if t in phicache: return phicache[t]
    v = [mp.mpf(1)] * S
    for u in t:
        pu = phi(u)
        au = [sum(a[i][j] * pu[j] for j in range(S)) for i in range(S)]
        v = [v[i] * au[i] for i in range(S)]
    phicache[t] = v
    return v

all_trees = {n: trees(n) for n in range(1, 10)}
print("trees per order:", [len(all_trees[n]) for n in range(1, 10)])

# The method itself: order 8 for b, 7 for bhat
def worst(weights, n):
    return max(abs(sum(weights[i] * phi(t)[i] for i in range(len(weights))) - mp.mpf(1) / gamma(t)) for t in all_trees[n])
bw = [mp.mpf(x.numerator) / x.denominator for x in B] + [0] * 8
bh = [mp.mpf(x.numerator) / x.denominator for x in BH] + [0] * 8
print("b    residual by order:", [mp.nstr(worst(bw, n), 3) for n in range(1, 10)])
print("bhat residual by order:", [mp.nstr(worst(bh, n), 3) for n in range(1, 9)])

# Dense weights: rklib's DOPRI form with 8 columns, x(th) = y0 + h * sum_i B_i(th) k_i,
# B_i(th) = th (d1 + th1 (d2 + th (d3 + th1 (d4 + th (d5 + th1 (d6 + th (d7 + th1 d8)))))))
D = [[mp.mpf(0)] * 8 for _ in range(S)]
for i, r in B_DENSE.items():
    D[i - 1] = [mp.mpf(x) for x in r]

def dense_weights(th, form):
    th = mp.mpf(th); th1 = 1 - th
    out = []
    for i in range(S):
        d = D[i]
        if form == 8:
            acc = d[7]
            factors = [th1, th, th1, th, th1, th, th1]  # multipliers between d7..d1
        else:
            acc = d[6]
            factors = [th, th1, th, th1, th, th1]
        idx = 6 if form == 8 else 5
        for f in factors:
            acc = d[idx] + f * acc
            idx -= 1
        out.append(th * acc)
    return out

for form in (8, 7):
    w1 = dense_weights(1, form)
    diff_b = max(abs(w1[i] - (bw[i] if i < 13 else 0)) for i in range(S))
    res = []
    for n in range(1, 10):
        r = mp.mpf(0)
        for th in ("0.1", "0.25", "0.5", "0.7", "0.9"):
            w = dense_weights(th, form)
            thv = mp.mpf(th)
            r = max(r, max(abs(sum(w[i] * phi(t)[i] for i in range(S)) - thv ** n / gamma(t)) for t in all_trees[n]))
        res.append(mp.nstr(r, 3))
    print(f"form {form}: |B(1) - b| = {mp.nstr(diff_b, 3)}; residual by order at th in .1..0.9:", res)
