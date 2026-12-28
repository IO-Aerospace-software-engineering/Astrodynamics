import java.io.File;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.Arrays;
import java.util.List;

import org.hipparchus.CalculusFieldElement;
import org.hipparchus.geometry.euclidean.threed.FieldVector3D;
import org.hipparchus.geometry.euclidean.threed.Vector3D;
import org.hipparchus.ode.nonstiff.DormandPrince853Integrator;
import org.orekit.bodies.OneAxisEllipsoid;
import org.orekit.data.DataContext;
import org.orekit.data.DirectoryCrawler;
import org.orekit.forces.drag.DragForce;
import org.orekit.forces.drag.IsotropicDrag;
import org.orekit.forces.gravity.HolmesFeatherstoneAttractionModel;
import org.orekit.forces.gravity.NewtonianAttraction;
import org.orekit.forces.gravity.ThirdBodyAttraction;
import org.orekit.forces.gravity.potential.EGMFormatReader;
import org.orekit.forces.gravity.potential.GravityFieldFactory;
import org.orekit.forces.radiation.IsotropicRadiationSingleCoefficient;
import org.orekit.forces.radiation.SolarRadiationPressure;
import org.orekit.frames.Frame;
import org.orekit.frames.FramesFactory;
import org.orekit.models.earth.atmosphere.NRLMSISE00;
import org.orekit.models.earth.atmosphere.NRLMSISE00InputParameters;
import org.orekit.orbits.CartesianOrbit;
import org.orekit.orbits.OrbitType;
import org.orekit.propagation.SpacecraftState;
import org.orekit.propagation.numerical.NumericalPropagator;
import org.orekit.time.AbsoluteDate;
import org.orekit.time.FieldAbsoluteDate;
import org.orekit.time.TimeScalesFactory;
import org.orekit.utils.ExtendedPositionProvider;
import org.orekit.utils.IERSConventions;
import org.orekit.utils.PVCoordinates;
import org.orekit.utils.TimeStampedPVCoordinates;

/**
 * The orbits of orbits.txt carried 1, 3 and 7 days back and forwards by Orekit, the constants and models those of the
 * library. Usage: BackwardReference data-directory orbits.txt orbit forces shadow tolerance, forces holding T (Sun and
 * Moon), S (solar radiation pressure) and D (drag), or "-" for the field alone; shadow "sphere" (the Earth of the
 * library's shadow, of its equatorial radius) or "ellipsoid"; tolerance the position tolerance in m. One line a date:
 * orbit forces days x y z vx vy vz (m, m/s, ICRF axes).
 */
public final class BackwardReference {

    private static final double EARTH_GM = 398600.435507e9;
    private static final double EARTH_RADIUS = 6378136.6;
    private static final double EARTH_POLAR_RADIUS = 6356751.9;
    private static final double SUN_GM = 1.3271244004127939E+20;
    private static final double MOON_GM = 4902800118457.549;
    private static final double SUN_LUMINOSITY = 3.828e26;
    private static final double LIGHT_SPEED = 299792458.0;
    private static final double MASS = 1000.0;
    private static final double DRAG_COEFFICIENT = 2.2;
    private static final double REFLECTIVITY = 1.3;
    private static final int DEGREE = 10;

    private BackwardReference() {
    }

    public static void main(String[] args) throws Exception {
        File data = new File(args[0]);
        String orbitName = args[2];
        String forces = args[3];
        double tolerance = Double.parseDouble(args[5]);
        DataContext.getDefault().getDataProvidersManager().addProvider(new DirectoryCrawler(data));
        GravityFieldFactory.addPotentialCoefficientsReader(new EGMFormatReader("EGM2008.txt", true, false));

        AbsoluteDate epoch = new AbsoluteDate(2026, 3, 5, 0, 0, 0.0, TimeScalesFactory.getUTC());
        Frame gcrf = FramesFactory.getGCRF();
        Frame itrf = FramesFactory.getITRF(IERSConventions.IERS_2010, false);
        OneAxisEllipsoid earth = new OneAxisEllipsoid(EARTH_RADIUS, 1.0 - EARTH_POLAR_RADIUS / EARTH_RADIUS, itrf);
        OneAxisEllipsoid shadow = args[4].equals("ellipsoid") ? earth : new OneAxisEllipsoid(EARTH_RADIUS, 0.0, itrf);
        Table sun = new Table(data.toPath().resolve("sun.txt"), epoch, gcrf);
        Table moon = new Table(data.toPath().resolve("moon.txt"), epoch, gcrf);

        double[] orbit = Files.readAllLines(Path.of(args[1])).stream().filter(line -> line.startsWith(orbitName + " "))
            .findFirst().map(line -> Arrays.stream(line.split(" ")).skip(1).mapToDouble(Double::parseDouble).toArray())
            .orElseThrow();
        double area = orbit[0] * MASS / DRAG_COEFFICIENT;
        PVCoordinates start = new PVCoordinates(new Vector3D(orbit[1], orbit[2], orbit[3]),
            new Vector3D(orbit[4], orbit[5], orbit[6]));

        for (int direction : new int[] {-1, 1}) {
            double[] absolute = new double[7];
            Arrays.fill(absolute, 0, 3, tolerance);
            Arrays.fill(absolute, 3, 6, tolerance * 1e-3);
            absolute[6] = 1e-3;
            NumericalPropagator propagator = new NumericalPropagator(
                new DormandPrince853Integrator(1e-3, 600.0, absolute, new double[7]));
            propagator.setOrbitType(OrbitType.CARTESIAN);
            propagator.setInitialState(new SpacecraftState(new CartesianOrbit(start, gcrf, epoch, EARTH_GM), MASS));
            propagator.addForceModel(new NewtonianAttraction(EARTH_GM));
            propagator.addForceModel(new HolmesFeatherstoneAttractionModel(itrf,
                GravityFieldFactory.getNormalizedProvider(DEGREE, DEGREE)));
            if (forces.contains("T")) {
                propagator.addForceModel(new ThirdBodyAttraction(sun, "sun", SUN_GM));
                propagator.addForceModel(new ThirdBodyAttraction(moon, "moon", MOON_GM));
            }

            if (forces.contains("D")) {
                // The library reads the mean solar time of the model; Orekit's default is the apparent one
                propagator.addForceModel(new DragForce(new NRLMSISE00(new ConstantWeather(), sun, earth)
                    .withLocalSolarTimeMode(NRLMSISE00.LocalSolarTimeMode.MEAN), new IsotropicDrag(area, DRAG_COEFFICIENT)));
            }

            if (forces.contains("S")) {
                propagator.addForceModel(new SolarRadiationPressure(1.0, SUN_LUMINOSITY / (4.0 * Math.PI * LIGHT_SPEED), sun,
                    shadow, new IsotropicRadiationSingleCoefficient(area, REFLECTIVITY)));
            }

            for (int days : new int[] {1, 3, 7}) {
                PVCoordinates end = propagator.propagate(epoch.shiftedBy(direction * days * 86400.0)).getPVCoordinates(gcrf);
                Vector3D p = end.getPosition();
                Vector3D v = end.getVelocity();
                System.out.println(String.join(" ", orbitName, forces, Integer.toString(direction * days),
                    Double.toString(p.getX()), Double.toString(p.getY()), Double.toString(p.getZ()),
                    Double.toString(v.getX()), Double.toString(v.getY()), Double.toString(v.getZ())));
            }
        }
    }

    /** F10.7 = F10.7A = 150 and Ap = 4, the nominal space weather of the library. */
    private static final class ConstantWeather implements NRLMSISE00InputParameters {
        @Override
        public AbsoluteDate getMinDate() {
            return AbsoluteDate.PAST_INFINITY;
        }

        @Override
        public AbsoluteDate getMaxDate() {
            return AbsoluteDate.FUTURE_INFINITY;
        }

        @Override
        public double getDailyFlux(AbsoluteDate date) {
            return 150.0;
        }

        @Override
        public double getAverageFlux(AbsoluteDate date) {
            return 150.0;
        }

        @Override
        public double[] getAp(AbsoluteDate date) {
            double[] ap = new double[7];
            Arrays.fill(ap, 4.0);
            return ap;
        }
    }

    /** A body from a table of bodies.py, by the cubic Hermite of its states. */
    private static final class Table implements ExtendedPositionProvider {
        private final AbsoluteDate epoch;
        private final Frame frame;
        private final double[][] rows;
        private final double step;

        Table(Path file, AbsoluteDate epoch, Frame frame) throws Exception {
            this.epoch = epoch;
            this.frame = frame;
            List<String> lines = Files.readAllLines(file);
            rows = lines.stream().map(line -> Arrays.stream(line.split(" ")).mapToDouble(Double::parseDouble).toArray())
                .toArray(double[][]::new);
            step = rows[1][0] - rows[0][0];
        }

        @Override
        public Vector3D getPosition(AbsoluteDate date, Frame asked) {
            double s = (date.durationFrom(epoch) - rows[0][0]) / step;
            int i = (int) Math.floor(s);
            double u = s - i;
            double[] r = new double[3];
            for (int k = 0; k < 3; k++) {
                r[k] = (1 + 2 * u) * (1 - u) * (1 - u) * rows[i][1 + k] + u * (1 - u) * (1 - u) * step * rows[i][4 + k]
                    + u * u * (3 - 2 * u) * rows[i + 1][1 + k] + u * u * (u - 1) * step * rows[i + 1][4 + k];
            }

            Vector3D position = new Vector3D(r);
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
    }
}
