import java.io.File;
import java.util.stream.Collectors;
import java.util.stream.IntStream;

import org.hipparchus.geometry.euclidean.threed.Rotation;
import org.hipparchus.geometry.euclidean.threed.RotationConvention;
import org.hipparchus.geometry.euclidean.threed.Vector3D;
import org.hipparchus.linear.MatrixUtils;
import org.hipparchus.linear.RealMatrix;
import org.orekit.orbits.CartesianOrbit;
import org.orekit.orbits.Orbit;
import org.orekit.orbits.OrbitType;
import org.orekit.propagation.MatricesHarvester;
import org.orekit.propagation.SpacecraftState;
import org.orekit.propagation.StateCovariance;
import org.orekit.propagation.numerical.NumericalPropagator;
import org.orekit.ssa.collision.shorttermencounter.probability.twod.Patera2005;
import org.orekit.time.AbsoluteDate;
import org.orekit.utils.PVCoordinates;

/**
 * A state known at a date, and a burn 12 hours before that date: the state, which is that of the object without the burn,
 * is carried back to it, then forwards from it with the burn, by Orekit, with its covariance. Usage, as BackwardReference:
 * JoinedReference data-directory orbits.txt orbit forces shadow tolerance. Lines (m, m/s, ICRF axes; days and dates
 * counted from the date of the state):
 * <ul>
 * <li>state orbit forces days x y z vx vy vz: the object after its burn;</li>
 * <li>covariance orbit forces 0.25: the 21 terms of its lower triangle, 6 hours after the date;</li>
 * <li>second orbit forces 0 x y z vx vy vz: the state, at the date, of an object that it meets 6 hours after;</li>
 * <li>risk orbit forces 0.25 miss probability: that encounter, of combined radius 20 m, by Patera (2005).</li>
 * </ul>
 */
public final class JoinedReference {

    private static final double BURN = -43200.0;
    private static final double ENCOUNTER = 21600.0;
    private static final Vector3D DELTA_V = new Vector3D(0.3, -0.2, 0.1);
    private static final double EXHAUST_VELOCITY = 300.0 * 9.80665;
    private static final double[] SIGMAS = {50.0, 0.01};
    private static final double[] SECOND_SIGMAS = {100.0, 0.02};
    private static final double COMBINED_RADIUS = 20.0;

    private JoinedReference() {
    }

    public static void main(String[] args) throws Exception {
        BackwardReference.load(new File(args[0]));
        double[] orbit = BackwardReference.orbit(args[1], args[2]);
        String name = args[2] + " " + args[3];
        AbsoluteDate epoch = BackwardReference.epoch();

        // The state without the burn, back to the burn
        Leg back = new Leg(args, orbit);
        PVCoordinates before = back.run(BackwardReference.state(orbit), BackwardReference.MASS, epoch, BURN);
        PVCoordinates after = new PVCoordinates(before.getPosition(), before.getVelocity().add(DELTA_V));
        double mass = BackwardReference.MASS * Math.exp(-DELTA_V.getNorm() / EXHAUST_VELOCITY);

        for (int days : new int[] {0, 1, 3, 7}) {
            PVCoordinates end = new Leg(args, orbit).run(after, mass, epoch.shiftedBy(BURN), days * 86400.0 - BURN);
            System.out.println("state " + name + " " + days + " " + BackwardReference.text(end));
        }

        // The encounter: at right angles to the relative velocity, so its closest approach is at that date
        Leg forwards = new Leg(args, orbit);
        PVCoordinates first = forwards.run(after, mass, epoch.shiftedBy(BURN), ENCOUNTER - BURN);
        RealMatrix covariance = carried(forwards.phi.multiply(back.phi), SIGMAS);
        System.out.println("covariance " + name + " 0.25 " + IntStream.range(0, 6).boxed()
            .flatMap(i -> IntStream.rangeClosed(0, i).mapToObj(j -> Double.toString(covariance.getEntry(i, j))))
            .collect(Collectors.joining(" ")));
        Vector3D radial = first.getPosition().normalize();
        Vector3D velocity = new Rotation(radial, Math.toRadians(60.0), RotationConvention.VECTOR_OPERATOR)
            .applyTo(first.getVelocity());
        Vector3D across = velocity.subtract(first.getVelocity()).crossProduct(radial).normalize();
        PVCoordinates meeting = new PVCoordinates(
            first.getPosition().add(new Vector3D(80.0, radial, 90.0, across)), velocity);
        AbsoluteDate date = epoch.shiftedBy(ENCOUNTER);
        PVCoordinates known = new Leg(args, orbit).run(meeting, BackwardReference.MASS, date, -ENCOUNTER);
        System.out.println("second " + name + " 0 " + BackwardReference.text(known));
        Leg other = new Leg(args, orbit);
        PVCoordinates second = other.run(known, BackwardReference.MASS, epoch, ENCOUNTER);
        double probability = new Patera2005().compute(orbit(first, date), covariance(covariance, date), orbit(second, date),
            covariance(carried(other.phi, SECOND_SIGMAS), date), COMBINED_RADIUS, 1e-10).getValue();
        System.out.println("risk " + name + " 0.25 " + second.getPosition().distance(first.getPosition()) + " " + probability);
    }

    private static Orbit orbit(PVCoordinates state, AbsoluteDate date) {
        return new CartesianOrbit(state, BackwardReference.gcrf(), date, BackwardReference.EARTH_GM);
    }

    private static StateCovariance covariance(RealMatrix matrix, AbsoluteDate date) {
        return new StateCovariance(matrix, date, BackwardReference.gcrf(), OrbitType.CARTESIAN, null);
    }

    private static RealMatrix carried(RealMatrix phi, double[] sigmas) {
        double[] variances = new double[6];
        for (int i = 0; i < 6; i++) {
            variances[i] = sigmas[i / 3] * sigmas[i / 3];
        }

        return phi.multiply(MatrixUtils.createRealDiagonalMatrix(variances)).multiplyTransposed(phi);
    }

    /** One run and its state transition matrix. */
    private static final class Leg {
        private final NumericalPropagator propagator;
        private RealMatrix phi;

        Leg(String[] args, double[] orbit) throws Exception {
            propagator = BackwardReference.propagator(new File(args[0]), args[3], args[4], BackwardReference.area(orbit),
                Double.parseDouble(args[5]));
        }

        PVCoordinates run(PVCoordinates state, double mass, AbsoluteDate date, double seconds) {
            MatricesHarvester harvester = propagator.setupMatricesComputation("stm", null, null);
            propagator.setInitialState(new SpacecraftState(orbit(state, date), mass));
            SpacecraftState end = propagator.propagate(date.shiftedBy(seconds));
            phi = harvester.getStateTransitionMatrix(end);
            return end.getPVCoordinates(BackwardReference.gcrf());
        }
    }
}
