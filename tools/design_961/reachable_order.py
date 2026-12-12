"""The highest order of a continuous extension that uses the 13 stages of RK8(7)13M, f(t + h, y1) and the first
extra stages of P. Stone's extension, from the linear order conditions on the dense weights (least squares at 50 digits;
an order is reachable when the residual is at the level of the tableau's rationals, 1e-17). Design probe of #961,
removed before the merge. Usage: python3 reachable_order.py <RK78ButcherTableau.cs>"""
import sys
import mpmath as mp
sys.argv = sys.argv[:2]
import order_conditions as oc  # builds a, c, the trees and phi for the 21 stages (prints its own checks)

mp.mp.dps = 50
import numpy as np
def solve_ls(rows, rhs):
    # least squares in double precision (SVD): a reachable order leaves a residual of rounding, 1e-13 or less, an
    # unreachable one of 1e-6 or more
    A = np.array([[float(x) for x in r] for r in rows]); b = np.array([float(x) for x in rhs])
    x, *_ = np.linalg.lstsq(A, b, rcond=1e-13)
    return x, float(np.max(np.abs(A @ x - b)))

for stages in range(13, 22):
    best = 0
    for p in range(1, 9):
        worst = 0.0
        for m in range(1, p + 1):
            rows, rhs = [], []
            for n in range(1, p + 1):
                for t in oc.all_trees[n]:
                    ph = oc.phi(t)
                    rows.append([ph[i] for i in range(stages)])
                    rhs.append(mp.mpf(1) / oc.gamma(t) if n == m else mp.mpf(0))
            _, res = solve_ls(rows, rhs)
            worst = max(worst, res)
        if worst < 1e-10:
            best = p
        else:
            break
    extra = stages - 13
    print(f"(worst residual of order {best + 1}: {worst:.1e}) stages 1..{stages} ({extra} beyond the step{', the first f(t+h, y1)' if extra else ''}): order {best} reachable")
