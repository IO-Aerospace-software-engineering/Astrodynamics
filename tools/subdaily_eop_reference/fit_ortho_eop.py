# Least-squares fit of the 71 harmonics of PMUT1_OCEANS (interp.f arguments) to ORTHO_EOP (columns 10-12 of the dump)
import sys, re, numpy as np
dump, interp = sys.argv[1], sys.argv[2]
d = np.loadtxt(dump)
src = open(interp).read()
blk = src[src.index('SUBROUTINE PMUT1_OCEANS'):]
blk = blk[blk.index('j=1,nlines)/') + len('j=1,nlines)/'):]
blk = blk[:blk.index('/')]
vals = [v.strip() for v in re.sub(r'\n\s*&', '', blk).split(',')]
rows = np.array([float(v) for v in vals]).reshape(71, 12)
n, coef = rows[:, :6].astype(int), rows[:, 6:]  # XSIN XCOS YSIN YCOS UTSIN UTCOS
mjd = d[:, 0]; T = (mjd - 51544.5) / 36525.0
sec = np.pi / 648000.0
a = np.zeros((len(mjd), 6))
a[:, 0] = np.mod((67310.54841 + (876600*3600 + 8640184.812866)*T + 0.093104*T**2 - 6.2e-6*T**3)*15 + 648000, 1296000)*sec
a[:, 1] = np.mod(-0.00024470*T**4 + 0.051635*T**3 + 31.8792*T**2 + 1717915923.2178*T + 485868.249036, 1296000)*sec
a[:, 2] = np.mod(-0.00001149*T**4 + 0.000136*T**3 - 0.5532*T**2 + 129596581.0481*T + 1287104.79305, 1296000)*sec
a[:, 3] = np.mod(0.00000417*T**4 - 0.001037*T**3 - 12.7512*T**2 + 1739527262.8478*T + 335779.526232, 1296000)*sec
a[:, 4] = np.mod(-0.00003169*T**4 + 0.006593*T**3 - 6.3706*T**2 + 1602961601.2090*T + 1072260.70369, 1296000)*sec
a[:, 5] = np.mod(-0.00005939*T**4 + 0.007702*T**3 + 7.4722*T**2 - 6962890.5431*T + 450160.398036, 1296000)*sec
ang = a @ n.T
A = np.hstack([np.sin(ang), np.cos(ang)])
for k, name, cs, cc in [(9, 'x', 0, 1), (10, 'y', 2, 3), (11, 'UT1', 4, 5)]:
    sol, res, *_ = np.linalg.lstsq(A, d[:, k], rcond=None)
    fs, fc = sol[:71], sol[71:]
    rms = np.sqrt(np.mean((A @ sol - d[:, k])**2))
    ds, dc = np.abs(fs - coef[:, cs]), np.abs(fc - coef[:, cc])
    j = np.argmax(np.maximum(ds, dc))
    print(f'{name}: fit residual rms {rms:.4f}; largest |fit - interp.f| {max(ds.max(), dc.max()):.3f} at row {j+1} {n[j].tolist()}: '
          f'fit sin {fs[j]:.3f} cos {fc[j]:.3f}, interp.f sin {coef[j, cs]} cos {coef[j, cc]}')
    if name == 'UT1':
        m2 = [i for i in range(71) if n[i].tolist() == [2, 0, 0, -2, 0, -2]][0]
        print(f'   M2 UT1: fit sin {fs[m2]:.4f} cos {fc[m2]:.4f}; interp.f {coef[m2,4]} {coef[m2,5]}; Table 8.3b -16.19 -7.25')
        big = np.argsort(-np.maximum(ds, dc))[:4]
        for i in big: print(f'   row {i+1} {n[i].tolist()} fit {fs[i]:.3f} {fc[i]:.3f} interp.f {coef[i,4]} {coef[i,5]}')
