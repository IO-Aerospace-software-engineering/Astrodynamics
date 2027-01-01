import java.io.File;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.Arrays;
import java.util.List;

import org.hipparchus.CalculusFieldElement;
import org.hipparchus.geometry.euclidean.threed.FieldVector3D;
import org.hipparchus.geometry.euclidean.threed.Vector3D;
import org.hipparchus.ode.nonstiff.DormandPrince853Integrator;
import org.orekit.bodies.CelestialBody;
import org.orekit.data.DataContext;
import org.orekit.data.DirectoryCrawler;
import org.orekit.forces.ForceModel;
import org.orekit.forces.gravity.HolmesFeatherstoneAttractionModel;
import org.orekit.forces.gravity.NewtonianAttraction;
import org.orekit.forces.gravity.Relativity;
import org.orekit.forces.gravity.SolidTides;
import org.orekit.forces.gravity.ThirdBodyAttraction;
import org.orekit.forces.gravity.potential.EGMFormatReader;
import org.orekit.forces.gravity.potential.GravityFieldFactory;
import org.orekit.forces.gravity.potential.NormalizedSphericalHarmonicsProvider;
import org.orekit.forces.gravity.potential.TideSystem;
import org.orekit.frames.Frame;
import org.orekit.frames.FramesFactory;
import org.orekit.orbits.CartesianOrbit;
import org.orekit.orbits.OrbitType;
import org.orekit.propagation.SpacecraftState;
import org.orekit.propagation.numerical.NumericalPropagator;
import org.orekit.time.AbsoluteDate;
import org.orekit.time.FieldAbsoluteDate;
import org.orekit.time.TimeScalesFactory;
import org.orekit.utils.IERSConventions;
import org.orekit.utils.PVCoordinates;
import org.orekit.utils.TimeStampedFieldPVCoordinates;
import org.orekit.utils.TimeStampedPVCoordinates;

/**
 * The solid Earth tide, the pole tide and the relativistic correction by Orekit 13.1.9, with the constants of the library:
 * the references of SolidEarthTideReferenceTests (README.md).
 *
 * <p>Usage: java -cp jars:classes SolidTideReference data coefficients, or SolidTideReference data states orbits.txt, the data
 * directory being that of tools/backward_reference.
 *
 * <p>"coefficients" writes, at each date, "solid" or "pole" (the solid tide with the pole tide), "free" or "zero" (the tide
 * system of the model), the seconds from 2026-03-05T00:00:00Z, then n m dC dS in turn, normalized. "states" writes the state
 * of each orbit after 1, 3 and 7 days under a 10 x 10 field, the Sun and the Moon ("none"), with the tide ("tides", the solid
 * and the pole tides), with the relativistic correction ("relativity"), and with both ("both").
 */
public final class SolidTideReference {
    private static final double GM = 3.986004415e14;
    private static final double RADIUS = 6378136.3;
    private static final double SUN_GM = 1.3271244004127939E+20;
    private static final double MOON_GM = 4902800118457.549;
    private static final int DEGREE = 10;
    private static final double[] SECONDS = {-600000.0, -345678.0, -90000.0, 0.0, 1234.5, 40000.0, 86400.0, 300000.0, 612345.0};

    private final Frame gcrf = FramesFactory.getGCRF();
    private final Frame itrf = FramesFactory.getITRF(IERSConventions.IERS_2010, false);
    private final Table sun;
    private final Table moon;

    private SolidTideReference(Path data) throws Exception {
        sun = new Table("sun", SUN_GM, data.resolve("sun.txt"));
        moon = new Table("moon", MOON_GM, data.resolve("moon.txt"));
    }

    public static void main(String[] args) throws Exception {
        DataContext.getDefault().getDataProvidersManager().addProvider(new DirectoryCrawler(new File(args[0])));
        GravityFieldFactory.addPotentialCoefficientsReader(new EGMFormatReader("EGM2008.txt", true, false));
        var reference = new SolidTideReference(Path.of(args[0]));
        if (args[1].equals("coefficients")) {
            reference.coefficients();
        } else {
            reference.states(Files.readAllLines(Path.of(args[2])));
        }
    }

    private static AbsoluteDate epoch() {
        return new AbsoluteDate(2026, 3, 5, 0, 0, 0.0, TimeScalesFactory.getUTC());
    }

    // The default interpolation in time of the tool: 12 points, 600 s apart
    private SolidTides tides(TideSystem system, boolean poleTide) {
        return new SolidTides(itrf, RADIUS, GM, system, poleTide, SolidTides.DEFAULT_STEP, SolidTides.DEFAULT_POINTS,
            IERSConventions.IERS_2010, TimeScalesFactory.getUT1(IERSConventions.IERS_2010, false), sun, moon);
    }

    /** The corrections to the coefficients, those of the pole tide from the secular pole of the 2018 update of the Conventions. */
    private static NormalizedSphericalHarmonicsProvider provider(SolidTides tides, boolean poleTide) throws Exception {
        var model = tides.getUnderlyingModel();
        var field = model.getClass().getDeclaredField("provider");
        field.setAccessible(true);
        var provider = (NormalizedSphericalHarmonicsProvider) field.get(model);
        return poleTide ? new SecularPole(provider) : provider;
    }

    /**
     * The tool counts the pole from the mean pole of the IERS Conventions (2010), table 7.7, x = 23.513 + 7.6141 t and
     * y = 358.891 - 0.6287 t mas after 2010, the library from the secular pole that replaced it in 2018, x = 55.0 + 1.677 t and
     * y = 320.5 + 3.460 t mas, t in years from 2000. The correction is linear in the pole (equation 6.24), so the change of
     * origin adds a term to C21 and S21.
     */
    private record SecularPole(NormalizedSphericalHarmonicsProvider tool) implements NormalizedSphericalHarmonicsProvider {
        private static final double AMPLITUDE = -1.333e-9;
        private static final double PHASE = 0.0115;

        @Override
        public NormalizedSphericalHarmonics onDate(AbsoluteDate date) {
            var harmonics = tool.onDate(date);
            double t = date.durationFrom(AbsoluteDate.J2000_EPOCH) / (365.25 * 86400.0);
            double m1 = 1e-3 * (23.513 + 7.6141 * t - (55.0 + 1.677 * t));
            double m2 = -1e-3 * (358.891 - 0.6287 * t - (320.5 + 3.460 * t));
            return new NormalizedSphericalHarmonics() {
                @Override
                public double getNormalizedCnm(int n, int m) {
                    return harmonics.getNormalizedCnm(n, m) + (n == 2 && m == 1 ? AMPLITUDE * (m1 + PHASE * m2) : 0.0);
                }

                @Override
                public double getNormalizedSnm(int n, int m) {
                    return harmonics.getNormalizedSnm(n, m) + (n == 2 && m == 1 ? AMPLITUDE * (m2 - PHASE * m1) : 0.0);
                }

                @Override
                public AbsoluteDate getDate() {
                    return date;
                }
            };
        }

        @Override
        public int getMaxDegree() {
            return tool.getMaxDegree();
        }

        @Override
        public int getMaxOrder() {
            return tool.getMaxOrder();
        }

        @Override
        public double getMu() {
            return tool.getMu();
        }

        @Override
        public double getAe() {
            return tool.getAe();
        }

        @Override
        public AbsoluteDate getReferenceDate() {
            return tool.getReferenceDate();
        }

        @Override
        public TideSystem getTideSystem() {
            return tool.getTideSystem();
        }
    }

    private void coefficients() throws Exception {
        for (var system : new TideSystem[] {TideSystem.TIDE_FREE, TideSystem.ZERO_TIDE}) {
            for (boolean poleTide : new boolean[] {false, true}) {
                var provider = provider(tides(system, poleTide), poleTide);
                for (double seconds : SECONDS) {
                    var harmonics = provider.onDate(epoch().shiftedBy(seconds));
                    var line = new StringBuilder((poleTide ? "pole " : "solid ")
                        + (system == TideSystem.TIDE_FREE ? "free " : "zero ") + seconds);
                    for (int n = 2; n <= 4; n++) {
                        for (int m = 0; m <= n; m++) {
                            line.append(" ").append(harmonics.getNormalizedCnm(n, m)).append(" ").append(harmonics.getNormalizedSnm(n, m));
                        }
                    }

                    System.out.println(line);
                }
            }
        }
    }

    private void states(List<String> orbits) throws Exception {
        for (var line : orbits) {
            if (line.startsWith("#")) {
                continue;
            }

            var words = line.split(" ");
            var v = Arrays.stream(words).skip(1).mapToDouble(Double::parseDouble).toArray();
            var start = new PVCoordinates(new Vector3D(v[0], v[1], v[2]), new Vector3D(v[3], v[4], v[5]));
            for (var chosen : new String[] {"none", "tides", "relativity", "both"}) {
                double[] tolerances = {1e-8, 1e-8, 1e-8, 1e-11, 1e-11, 1e-11, 1e-3};
                var propagator = new NumericalPropagator(new DormandPrince853Integrator(1e-3, 600.0, tolerances, new double[7]));
                propagator.setOrbitType(OrbitType.CARTESIAN);
                propagator.setInitialState(new SpacecraftState(new CartesianOrbit(start, gcrf, epoch(), GM), 1000.0));
                for (ForceModel force : new ForceModel[] {new NewtonianAttraction(GM),
                    new HolmesFeatherstoneAttractionModel(itrf, GravityFieldFactory.getNormalizedProvider(DEGREE, DEGREE)),
                    new ThirdBodyAttraction(sun, "sun", SUN_GM), new ThirdBodyAttraction(moon, "moon", MOON_GM)}) {
                    propagator.addForceModel(force);
                }

                if (chosen.equals("tides") || chosen.equals("both")) {
                    propagator.addForceModel(new HolmesFeatherstoneAttractionModel(itrf,
                        provider(tides(TideSystem.TIDE_FREE, true), true)));
                }

                if (chosen.equals("relativity") || chosen.equals("both")) {
                    propagator.addForceModel(new Relativity(GM));
                }

                for (int days : new int[] {1, 3, 7}) {
                    var end = propagator.propagate(epoch().shiftedBy(days * 86400.0)).getPVCoordinates(gcrf);
                    var p = end.getPosition();
                    var w = end.getVelocity();
                    System.out.println(words[0] + " " + chosen + " " + days + " " + p.getX() + " " + p.getY() + " " + p.getZ() + " "
                        + w.getX() + " " + w.getY() + " " + w.getZ());
                }
            }
        }
    }

    /** A body from a table of tools/backward_reference/bodies.py, by the cubic Hermite of its states. */
    private static final class Table implements CelestialBody {
        private final String name;
        private final double gm;
        private final double[][] rows;
        private final double step;
        private final Frame frame = FramesFactory.getGCRF();

        Table(String name, double gm, Path file) throws Exception {
            this.name = name;
            this.gm = gm;
            rows = Files.readAllLines(file).stream()
                .map(line -> Arrays.stream(line.split(" ")).mapToDouble(Double::parseDouble).toArray()).toArray(double[][]::new);
            step = rows[1][0] - rows[0][0];
        }

        @Override
        public Vector3D getPosition(AbsoluteDate date, Frame asked) {
            double s = (date.durationFrom(epoch()) - rows[0][0]) / step;
            int i = (int) Math.floor(s);
            double u = s - i;
            double[] r = new double[3];
            for (int k = 0; k < 3; k++) {
                r[k] = (1 + 2 * u) * (1 - u) * (1 - u) * rows[i][1 + k] + u * (1 - u) * (1 - u) * step * rows[i][4 + k]
                    + u * u * (3 - 2 * u) * rows[i + 1][1 + k] + u * u * (u - 1) * step * rows[i + 1][4 + k];
            }

            var position = new Vector3D(r);
            return asked == frame ? position : frame.getStaticTransformTo(asked, date).transformPosition(position);
        }

        @Override
        public TimeStampedPVCoordinates getPVCoordinates(AbsoluteDate date, Frame asked) {
            return new TimeStampedPVCoordinates(date, getPosition(date, asked), Vector3D.ZERO);
        }

        @Override
        public <T extends CalculusFieldElement<T>> FieldVector3D<T> getPosition(FieldAbsoluteDate<T> date, Frame asked) {
            throw new UnsupportedOperationException();
        }

        @Override
        public <T extends CalculusFieldElement<T>> TimeStampedFieldPVCoordinates<T> getPVCoordinates(FieldAbsoluteDate<T> date, Frame asked) {
            throw new UnsupportedOperationException();
        }

        @Override
        public Frame getInertiallyOrientedFrame() {
            return frame;
        }

        @Override
        public Frame getBodyOrientedFrame() {
            return frame;
        }

        @Override
        public String getName() {
            return name;
        }

        @Override
        public double getGM() {
            return gm;
        }
    }
}
