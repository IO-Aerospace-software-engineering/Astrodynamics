// The weeks of the campaign propagated by Orekit 13.1.9 with the forces of the library (README.md of the directory above).
//
//   java -cp <class path> Sentinel1.java <dir> <finals2000A directory> <EGM2008_to70_TideFree> <space weather> <every nth week> [part parts [cases]]
//
// Reads <dir>/measured and <dir>/bodies, which the probe writes, and writes <dir>/errors/<week>_<case>.txt: "orekit", the same forces, "tides", with
// the solid Earth tides, "tides-rel", with the tides and relativity: the forces of the library since 14.0.0. A case that ends with "48" has the space
// weather known two days after the start, then the rule of the library's table ("table48"), and one that ends with "-kernel" the GM of the Earth that
// the library had before 14.0.0.

import java.io.File;
import java.io.PrintWriter;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.HashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.stream.IntStream;
import org.hipparchus.CalculusFieldElement;
import org.hipparchus.geometry.euclidean.threed.FieldVector3D;
import org.hipparchus.geometry.euclidean.threed.Vector3D;
import org.hipparchus.ode.nonstiff.DormandPrince853Integrator;
import org.orekit.bodies.CelestialBody;
import org.orekit.bodies.OneAxisEllipsoid;
import org.orekit.data.DataContext;
import org.orekit.data.DirectoryCrawler;
import org.orekit.forces.drag.DragForce;
import org.orekit.forces.drag.IsotropicDrag;
import org.orekit.forces.gravity.HolmesFeatherstoneAttractionModel;
import org.orekit.forces.gravity.NewtonianAttraction;
import org.orekit.forces.gravity.Relativity;
import org.orekit.forces.gravity.SolidTides;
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
import org.orekit.time.DateComponents;
import org.orekit.time.FieldAbsoluteDate;
import org.orekit.time.OffsetModel;
import org.orekit.time.TimeScale;
import org.orekit.time.TimeScalesFactory;
import org.orekit.utils.IERSConventions;
import org.orekit.utils.PVCoordinates;
import org.orekit.utils.TimeStampedFieldPVCoordinates;
import org.orekit.utils.TimeStampedPVCoordinates;

public class Sentinel1 {
    static final double MASS = 2151.964;
    static final double AREA = 6.2;
    static final double CD = 2.2;
    static final double CR = 1.3;
    static final double EARTH_GM = 3.986004415e14; // TT, of a geocentric orbit, as the library since 14.0.0
    static final double KERNEL_GM = 398600.435507e9; // TDB, gm_de440.tpc, as the library before
    static final double SUN_LUMINOSITY = 3.828e26;  // W, as the library

    static TimeScale utc;
    static Frame gcrf;

    public static void main(String[] args) throws Exception {
        Locale.setDefault(Locale.US);
        var root = Path.of(args[0]);
        int every = Integer.parseInt(args[4]);
        int part = args.length > 5 ? Integer.parseInt(args[5]) : 0;
        int parts = args.length > 6 ? Integer.parseInt(args[6]) : 1;
        var cases = (args.length > 7 ? args[7] : "orekit,tides-rel,tides-rel48").split(",");

        DataContext.getDefault().getDataProvidersManager().addProvider(new DirectoryCrawler(new File(args[1])));
        TimeScalesFactory.addUTCTAIOffsetsLoader(() -> List.of(
            new OffsetModel(new DateComponents(2015, 7, 1), 36), new OffsetModel(new DateComponents(2017, 1, 1), 37)));
        utc = TimeScalesFactory.getUTC();
        gcrf = FramesFactory.getGCRF();
        var itrf = FramesFactory.getITRF(IERSConventions.IERS_2010, false);
        var ut1 = TimeScalesFactory.getUT1(IERSConventions.IERS_2010, false);
        var earth = new OneAxisEllipsoid(6378136.6, 1 - 6356751.9 / 6378136.6, itrf);
        var weather = new Weather(Path.of(args[3]));

        var field = Path.of(args[2]).toAbsolutePath();
        DataContext.getDefault().getDataProvidersManager().addProvider(new DirectoryCrawler(field.getParent().toFile()));
        GravityFieldFactory.addPotentialCoefficientsReader(new EGMFormatReader(field.getFileName().toString(), true, false));
        var gravity = GravityFieldFactory.getNormalizedProvider(70, 70);

        var weeks = Files.readAllLines(root.resolve("weeks.txt"));
        for (int i = part * every; i < weeks.size(); i += parts * every) {
            var q = weeks.get(i).split(" ");
            var name = q[0] + "_" + q[1].substring(0, 10);
            var measured = Files.readAllLines(root.resolve("measured").resolve(name + ".txt"));
            var sun = new Table(root.resolve("bodies").resolve(name + "_sun.txt"));
            var moon = new Table(root.resolve("bodies").resolve(name + "_moon.txt"));
            for (var chosen : cases) {
                double gm = chosen.endsWith("-kernel") ? KERNEL_GM : EARTH_GM;
                var first = measured.get(0).split(" ");
                var start = new AbsoluteDate(first[0], utc);
                var tolerances = new double[] {1e-4, 1e-4, 1e-4, 1e-7, 1e-7, 1e-7, 1e-3};
                var propagator = new NumericalPropagator(new DormandPrince853Integrator(1e-3, 600, tolerances, new double[7]));
                propagator.setOrbitType(OrbitType.CARTESIAN);
                propagator.setInitialState(new SpacecraftState(new CartesianOrbit(state(first), gcrf, start, gm), MASS));
                propagator.addForceModel(new NewtonianAttraction(gm));
                propagator.addForceModel(new HolmesFeatherstoneAttractionModel(itrf, gravity));
                propagator.addForceModel(new ThirdBodyAttraction(sun, "sun", sun.getGM()));
                propagator.addForceModel(new ThirdBodyAttraction(moon, "moon", moon.getGM()));
                // The library gives NRLMSISE-00 the mean local solar time; Orekit's default is the apparent one
                var density = new NRLMSISE00(chosen.endsWith("48") ? weather.knownUntil(q[1].substring(0, 10), 1) : weather, sun, earth).withLocalSolarTimeMode(NRLMSISE00.LocalSolarTimeMode.MEAN);
                propagator.addForceModel(new DragForce(density, new IsotropicDrag(AREA, CD)));
                propagator.addForceModel(new SolarRadiationPressure(1.0, SUN_LUMINOSITY / (4 * Math.PI * 299792458.0), sun, earth,
                    new IsotropicRadiationSingleCoefficient(AREA, CR)));
                if (chosen.startsWith("tides")) {
                    propagator.addForceModel(new SolidTides(itrf, gravity.getAe(), gravity.getMu(), gravity.getTideSystem(),
                        IERSConventions.IERS_2010, ut1, sun, moon));
                }
                if (chosen.contains("rel")) {
                    propagator.addForceModel(new Relativity(gm));
                }

                try (var out = new PrintWriter(root.resolve("errors").resolve(name + "_" + chosen + ".txt").toFile())) {
                    for (var line : measured) {
                        var m = line.split(" ");
                        var date = new AbsoluteDate(m[0], utc);
                        var truth = state(m);
                        var error = propagator.propagate(date).getPVCoordinates(gcrf).getPosition().subtract(truth.getPosition());
                        var r = truth.getPosition().normalize();
                        var n = truth.getMomentum().normalize();
                        var t = Vector3D.crossProduct(n, r);
                        out.printf("%.5f %.3f %.3f %.3f%n", date.durationFrom(start) / 86400, error.dotProduct(r), error.dotProduct(t),
                            error.dotProduct(n));
                    }
                }
            }
        }
    }

    static PVCoordinates state(String[] q) {
        return new PVCoordinates(vector(q, 1), vector(q, 4));
    }

    static Vector3D vector(String[] q, int from) {
        return new Vector3D(Double.parseDouble(q[from]), Double.parseDouble(q[from + 1]), Double.parseDouble(q[from + 2]));
    }

    /** The Sun or the Moon of the library, from the centre of the Earth, one state every 30 minutes, cubic Hermite between two. */
    static class Table implements CelestialBody {
        private static final double STEP = 1800;
        private final String name;
        private final double gm;
        private final AbsoluteDate start;
        private final List<PVCoordinates> states = new ArrayList<>();

        Table(Path path) throws Exception {
            var lines = Files.readAllLines(path);
            name = path.getFileName().toString();
            gm = Double.parseDouble(lines.get(0));
            start = new AbsoluteDate(lines.get(1).split(" ")[0], utc);
            for (var line : lines.subList(1, lines.size())) {
                states.add(state(line.split(" ")));
            }
        }

        public Vector3D getPosition(AbsoluteDate date, Frame frame) {
            double steps = date.durationFrom(start) / STEP;
            int i = (int) Math.floor(steps);
            double u = steps - i;
            var a = states.get(i);
            var b = states.get(i + 1);
            var position = new Vector3D((1 + 2 * u) * (1 - u) * (1 - u), a.getPosition(), u * (1 - u) * (1 - u) * STEP, a.getVelocity(),
                u * u * (3 - 2 * u), b.getPosition(), u * u * (u - 1) * STEP, b.getVelocity());
            return frame == gcrf ? position : gcrf.getStaticTransformTo(frame, date).transformPosition(position);
        }

        public TimeStampedPVCoordinates getPVCoordinates(AbsoluteDate date, Frame frame) {
            return new TimeStampedPVCoordinates(date, getPosition(date, frame), Vector3D.ZERO);
        }

        public <T extends CalculusFieldElement<T>> FieldVector3D<T> getPosition(FieldAbsoluteDate<T> date, Frame frame) {
            throw new UnsupportedOperationException();
        }

        public <T extends CalculusFieldElement<T>> TimeStampedFieldPVCoordinates<T> getPVCoordinates(FieldAbsoluteDate<T> date, Frame frame) {
            throw new UnsupportedOperationException();
        }

        public Frame getInertiallyOrientedFrame() {
            return gcrf;
        }

        public Frame getBodyOrientedFrame() {
            return gcrf;
        }

        public String getName() {
            return name;
        }

        public double getGM() {
            return gm;
        }
    }

    /** The space weather observed each day, as the probe takes it; past a last day known, the rule of the library's SpaceWeatherTable. */
    static class Weather implements NRLMSISE00InputParameters {
        private final Map<String, double[]> days = new HashMap<>();
        private DateComponents last;

        private Weather() {
        }

        Weather knownUntil(String start, int daysAfter) {
            var known = new Weather();
            known.days.putAll(days);
            known.last = new DateComponents(DateComponents.parseDate(start), daysAfter);
            return known;
        }

        private static DateComponents day(AbsoluteDate date) {
            return date.getComponents(utc).getDate();
        }

        private double[] on(DateComponents day) {
            return days.get(day.toString());
        }

        private boolean ahead(DateComponents day) {
            return last != null && day.compareTo(last) > 0;
        }

        Weather(Path path) throws Exception {
            boolean observed = false;
            for (var line : Files.readAllLines(path)) {
                if (line.startsWith("BEGIN OBSERVED")) {
                    observed = true;
                } else if (line.startsWith("END OBSERVED")) {
                    break;
                } else if (observed) {
                    days.put(line.substring(0, 10).replace(' ', '-'), new double[] {Double.parseDouble(line.substring(113, 119)),
                        Double.parseDouble(line.substring(119, 125)), Double.parseDouble(line.substring(79, 83))});
                }
            }
        }

        public AbsoluteDate getMinDate() {
            return AbsoluteDate.PAST_INFINITY;
        }

        public AbsoluteDate getMaxDate() {
            return AbsoluteDate.FUTURE_INFINITY;
        }

        public double getDailyFlux(AbsoluteDate date) {
            var day = day(date);
            return on(ahead(day) ? last : new DateComponents(day, -1))[0];
        }

        public double getAverageFlux(AbsoluteDate date) {
            var day = day(date);
            if (last == null) {
                return on(day)[1];
            }

            var centre = ahead(day) ? last : day;
            return IntStream.rangeClosed(-40, 40).mapToObj(k -> new DateComponents(centre, k)).filter(d -> !ahead(d)).mapToDouble(d -> on(d)[0])
                .average().getAsDouble();
        }

        public double[] getAp(AbsoluteDate date) {
            var ap = new double[7];
            var day = day(date);
            Arrays.fill(ap, ahead(day) ? IntStream.range(0, 81).mapToDouble(k -> on(new DateComponents(last, -k))[2]).average().getAsDouble() : on(day)[2]);
            return ap;
        }
    }
}
