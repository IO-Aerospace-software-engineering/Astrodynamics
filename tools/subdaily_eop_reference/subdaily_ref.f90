! Reference driver of the sub-daily EOP corrections (#993, scope item 3). A developer tool, run by hand; the build and the
! tests never run it. It links the IERS routines downloaded by the commands of README.md (not committed):
!   interp.f        PMUT1_OCEANS (ocean tides, 71 terms), PM_GRAVI (polar-motion libration, 10 diurnal terms)
!   PMSDNUT2.F      polar-motion libration of IERS Conventions 2010 Table 5.1a (10 diurnal terms with IBAND = 1)
!   UTLIBR.F        UT1 libration of Table 5.1b (11 semi-diurnal terms), not called by interp.f
!   ORTHO_EOP.F     ocean tides of Ray et al. (1994) through CNMTX.F, the source of Tables 8.2a-8.3b
!   FUNDARG.F       the Delaunay arguments of PMSDNUT2 and UTLIBR
!
! Usage:
!   subdaily_ref tests                         the test cases of the routine headers
!   subdaily_ref dump N MJD0 MJD1 FILE         N epochs (deterministic pseudo-random, MJD as given to every routine) and
!                                              the raw outputs of each routine, 17 significant digits
!   subdaily_ref stats MJD0 MJD1 STEPMIN [SHIFT_S]
!                                              max and RMS of each correction and of the differences between models over
!                                              a grid of STEPMIN minutes; with SHIFT_S, the change of each correction when
!                                              its MJD argument is moved by SHIFT_S seconds (UTC -> TT: 69.184 s)
!   subdaily_ref json N MJD0 MJD1 FILE         the reference of the library's IersSubdailyTerms: N epochs (the generator of
!                                              dump, another seed) and the corrections of `corrections`, as JSON
!   subdaily_ref at FILE                       one MJD of UTC per line of FILE; prints `mjd dxp dyp dut1` per line, the
!                                              corrections of `corrections` (for tools/sofa_reference/itrs_ref.c)
program subdaily_ref
  implicit none
  character(len=1024) :: mode, a1, a2, a3, a4, a5
  integer :: n
  double precision :: m0, m1, step, shift

  call get_command_argument(1, mode)
  select case (trim(mode))
  case ('tests')
    call tests()
  case ('dump')
    call get_command_argument(2, a1); read (a1, *) n
    call get_command_argument(3, a2); read (a2, *) m0
    call get_command_argument(4, a3); read (a3, *) m1
    call get_command_argument(5, a4)
    call dump(n, m0, m1, trim(a4))
  case ('stats')
    call get_command_argument(2, a1); read (a1, *) m0
    call get_command_argument(3, a2); read (a2, *) m1
    call get_command_argument(4, a3); read (a3, *) step
    shift = 0d0
    if (command_argument_count() >= 5) then
      call get_command_argument(5, a5); read (a5, *) shift
    end if
    call stats(m0, m1, step, shift)
  case ('json')
    call get_command_argument(2, a1); read (a1, *) n
    call get_command_argument(3, a2); read (a2, *) m0
    call get_command_argument(4, a3); read (a3, *) m1
    call get_command_argument(5, a4)
    call json(n, m0, m1, trim(a4))
  case ('at')
    call get_command_argument(2, a1)
    call at(trim(a1))
  case default
    print *, 'mode: tests | dump | stats | json | at'
  end select

contains

  ! The corrections of every routine at one MJD, in microarcseconds and microseconds:
  ! c(1:3) PMUT1_OCEANS x, y, UT1; c(4:5) PM_GRAVI x, y; c(6:7) PMSDNUT2 x, y; c(8) UTLIBR UT1; c(9:11) ORTHO_EOP x, y, UT1
  subroutine all(mjd, c)
    double precision, intent(in) :: mjd
    double precision, intent(out) :: c(11)
    double precision :: cx, cy, cu, cl, pm(2), du, dl, eop(3)
    call PMUT1_OCEANS(mjd, cx, cy, cu, cl)
    c(1) = cx * 1d6; c(2) = cy * 1d6; c(3) = cu * 1d6
    call PM_GRAVI(mjd, cx, cy)
    c(4) = cx * 1d6; c(5) = cy * 1d6
    call PMSDNUT2(mjd, pm)
    c(6) = pm(1); c(7) = pm(2)
    call UTLIBR(mjd, du, dl)
    c(8) = du
    call ORTHO_EOP(mjd, eop)
    c(9) = eop(1); c(10) = eop(2); c(11) = eop(3)
  end subroutine all

  ! The corrections the library adds to the interpolated EOP (#993, choice D), at an MJD of UTC: x_p, y_p the sum
  ! PMUT1_OCEANS + PM_GRAVI of interp.f in radians (the Fortran's arcseconds times pi / 648000, in double), UT1 the
  ! PMUT1_OCEANS correction (s) plus UTLIBR (us times 1e-6), in seconds
  subroutine corrections(mjd, xp, yp, ut1)
    double precision, intent(in) :: mjd
    double precision, intent(out) :: xp, yp, ut1
    double precision, parameter :: as2r = 3.141592653589793238462643d0 / 648000d0
    double precision :: cx, cy, cu, cl, gx, gy, du, dl
    call PMUT1_OCEANS(mjd, cx, cy, cu, cl)
    call PM_GRAVI(mjd, gx, gy)
    call UTLIBR(mjd, du, dl)
    xp = (cx + gx) * as2r
    yp = (cy + gy) * as2r
    ut1 = cu + du * 1d-6
  end subroutine corrections

  subroutine json(n, m0, m1, file)
    integer, intent(in) :: n
    double precision, intent(in) :: m0, m1
    character(len=*), intent(in) :: file
    integer :: i, u
    integer(kind=8) :: s
    double precision :: mjd, r, xp, yp, ut1
    open (newunit=u, file=file, status='replace', action='write')
    write (u, '(a)') '{'
    write (u, '(a)') '"source": "tools/subdaily_eop_reference/subdaily_ref.f90 json: interp.f PMUT1_OCEANS + PM_GRAVI '// &
      '(xp, yp, rad), PMUT1_OCEANS + UTLIBR (ut1, s), at the MJD of UTC, gfortran",'
    write (u, '(a)') '"epochs": ['
    s = 20261217_8
    do i = 1, n
      s = s * 6364136223846793005_8 + 1442695040888963407_8
      r = dble(ishft(s, -11)) / 9007199254740992d0
      mjd = m0 + (m1 - m0) * r
      call corrections(mjd, xp, yp, ut1)
      if (i < n) then
        write (u, '(a,es25.17e3,a,es25.17e3,a,es25.17e3,a,es25.17e3,a)') '{"mjd": ', mjd, ', "xp": ', xp, ', "yp": ', yp, &
          ', "ut1": ', ut1, '},'
      else
        write (u, '(a,es25.17e3,a,es25.17e3,a,es25.17e3,a,es25.17e3,a)') '{"mjd": ', mjd, ', "xp": ', xp, ', "yp": ', yp, &
          ', "ut1": ', ut1, '}'
      end if
    end do
    write (u, '(a)') ']'
    write (u, '(a)') '}'
    close (u)
  end subroutine json

  subroutine at(file)
    character(len=*), intent(in) :: file
    integer :: u, ios
    double precision :: mjd, xp, yp, ut1
    open (newunit=u, file=file, status='old', action='read')
    do
      read (u, *, iostat=ios) mjd
      if (ios /= 0) exit
      call corrections(mjd, xp, yp, ut1)
      write (*, '(4es26.17e3)') mjd, xp, yp, ut1
    end do
    close (u)
  end subroutine at

  subroutine tests()
    double precision :: pm(2), du, dl, eop(3), l, lp, f, d, om, h(12), cx, cy, cu, cl
    call PMSDNUT2(54335d0, pm)
    write (*, '(a,2es26.17)') 'PMSDNUT2 54335    ', pm
    write (*, '(a)') '        expected      2.48314423827336483E+01 -1.40924069204183766E+01'
    call UTLIBR(44239.1d0, du, dl)
    write (*, '(a,2es26.17)') 'UTLIBR 44239.1    ', du, dl
    write (*, '(a)') '        expected      2.44114383438676175E+00 -1.47897124734944949E+01'
    call UTLIBR(55227.4d0, du, dl)
    write (*, '(a,2es26.17)') 'UTLIBR 55227.4    ', du, dl
    write (*, '(a)') '        expected     -2.65570584433568024E+00  2.73944582659984697E+01'
    call ORTHO_EOP(47100d0, eop)
    write (*, '(a,3es26.17)') 'ORTHO_EOP 47100   ', eop
    write (*, '(a)') '        expected     -1.62838637327963653E+02  1.17790752584266897E+02 -2.33909237060980821E+01'
    call FUNDARG(0.07995893223819302d0, l, lp, f, d, om)
    write (*, '(a,5es26.17)') 'FUNDARG           ', l, lp, f, d, om
    write (*, '(a)') '        expected      2.291187512612069099  6.212931111003726414  3.658025792050572989'// &
                     '  4.554139562402433228 -0.5167379217231804489'
    call CNMTX(54964d0, h)
    write (*, '(a,3es26.17)') 'CNMTX 54964 h1-3  ', h(1:3)
    write (*, '(a)') '        expected      15.35873641938967360  9.784941251812741214 -5.520740128266865554'
    call PMUT1_OCEANS(47100d0, cx, cy, cu, cl)
    write (*, '(a,3es26.17)') 'PMUT1_OCEANS 47100', cx * 1d6, cy * 1d6, cu * 1d6
  end subroutine tests

  subroutine dump(n, m0, m1, file)
    integer, intent(in) :: n
    double precision, intent(in) :: m0, m1
    character(len=*), intent(in) :: file
    integer :: i, u
    integer(kind=8) :: s
    double precision :: mjd, c(11), r
    open (newunit=u, file=file, status='replace', action='write')
    s = 20261216_8
    do i = 1, n
      ! 64-bit LCG (Knuth's MMIX constants), top 53 bits as a fraction
      s = s * 6364136223846793005_8 + 1442695040888963407_8
      r = dble(ishft(s, -11)) / 9007199254740992d0
      mjd = m0 + (m1 - m0) * r
      call all(mjd, c)
      write (u, '(es26.17e3,11es26.17e3)') mjd, c
    end do
    close (u)
  end subroutine dump

  subroutine stats(m0, m1, step, shift)
    double precision, intent(in) :: m0, m1, step, shift
    integer, parameter :: nq = 16
    character(len=40) :: names(nq)
    double precision :: mx(nq), ss(nq), q(nq), c(11), cs(11), mjd, a, om, w
    integer(kind=8) :: k, nk
    integer :: j
    a = 6378137d0
    om = 7.292115d-5
    w = 4.84813681109535994d-12   ! 1 microarcsecond in rad
    names = [character(len=40) :: &
      'ocean interp.f x (uas)', 'ocean interp.f y (uas)', 'ocean interp.f UT1 (us)', &
      'PM_GRAVI x (uas)', 'PM_GRAVI y (uas)', 'PMSDNUT2 x (uas)', 'PMSDNUT2 y (uas)', 'UTLIBR UT1 (us)', &
      'ORTHO_EOP-PMUT1 x (uas)', 'ORTHO_EOP-PMUT1 y (uas)', 'ORTHO_EOP-PMUT1 UT1 (us)', &
      'PMSDNUT2-PM_GRAVI x (uas)', 'PMSDNUT2-PM_GRAVI y (uas)', &
      'ground interp.f set (m)', 'ground Conventions set (m)', 'ground UTLIBR alone (m)']
    mx = 0d0; ss = 0d0
    nk = int((m1 - m0) * 1440d0 / step, 8)
    do k = 0, nk
      mjd = m0 + dble(k) * step / 1440d0
      call all(mjd, c)
      if (shift /= 0d0) then
        call all(mjd + shift / 86400d0, cs)
        c = cs - c
      end if
      q(1:8) = c(1:8)
      q(9:11) = c(9:11) - c(1:3)
      q(12:13) = c(6:7) - c(4:5)
      ! the largest displacement on the ground of the rotation (dx, dy, Omega dUT1), at the equatorial radius
      q(14) = a * sqrt(((c(1) + c(4)) * w)**2 + ((c(2) + c(5)) * w)**2 + (om * c(3) * 1d-6)**2)
      q(15) = a * sqrt(((c(9) + c(6)) * w)**2 + ((c(10) + c(7)) * w)**2 + (om * (c(11) + c(8)) * 1d-6)**2)
      q(16) = a * om * abs(c(8)) * 1d-6
      do j = 1, nq
        mx(j) = max(mx(j), abs(q(j)))
        ss(j) = ss(j) + q(j)**2
      end do
    end do
    write (*, '(a,f10.2,a,f10.2,a,f8.3,a,i10,a,f8.3,a)') 'MJD ', m0, ' to ', m1, ', step ', step, ' min, ', nk + 1, &
      ' epochs, shift ', shift, ' s'
    do j = 1, nq
      write (*, '(a40,2es14.5)') names(j), mx(j), sqrt(ss(j) / dble(nk + 1))
    end do
  end subroutine stats

end program subdaily_ref
