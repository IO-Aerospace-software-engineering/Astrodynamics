// Copyright 2024. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.TimeSystem;
using Quaternion = IO.Astrodynamics.DTO.Quaternion;
using StateOrientation = IO.Astrodynamics.OrbitalParameters.StateOrientation;

namespace IO.Astrodynamics.Surface;

/// <summary>
/// The topocentric frame of a site, <c>NAME_TOPO</c> of id 1000000 + NaifId: X toward the north, Y toward the west, Z
/// toward the zenith. For a site from coordinates, the frame of those coordinates; for a site from the kernels, the frame
/// the loaded kernels define for its id (DSS-13_TOPO for DSS-13, #690), or the frame of its J2000 coordinates when none
/// does (<see cref="GetStateOrientationToIcrf"/>). An ephemeris read in the frame of a site from coordinates, or of a site
/// from the kernels whose frame id no loaded kernel defines, is read in J2000 and rotated by that orientation (#682, third
/// review of #690); in a kernel frame, SPICE reads it by the kernel's name. <see cref="SpiceApi.TransformFrame(Time, Frame, Frame)"/>
/// with such a frame composes that orientation through ICRF, as for TEME (fourth round of #668; before, it threw).
/// </summary>
public class SiteFrame : Frame
{
    public Site Site { get; }

    internal SiteFrame(string name, Site site) : base(name, 1000000 + site.NaifId)
    {
        Site = site;
    }

    /// <summary>
    /// Writes the frame kernel of the topocentric frame of the site, whose kernel variable <c>FRAME_&lt;SITE&gt;_TOPO</c>
    /// holds the upper-cased name of the site: a TK frame of the frame of its body, the frame
    /// <see cref="GetStateOrientationToIcrf"/> gives. The names are upper-cased and the ids written in the invariant culture,
    /// whatever the culture of the thread (#798, #821, decisions 101 and 104 of #668, decided by S. Guillet, 2026-11-25).
    /// Synchronous since 11.0.0, <c>WriteAsync</c> before (decision 78 of #668, decided by S. Guillet, 2026-11-23).
    /// A file it replaces is unloaded first, under every name SPICE holds it by (a meta-kernel's included), and the new file is left unloaded, as the SPK and CK writers do (#799(c), decision 103 of #668, decided by S. Guillet, 2026-11-25).
    /// </summary>
    /// <remarks>
    /// For a site built from coordinates, or from the kernels when no loaded kernel defines its frame id, the frame of
    /// <see cref="Surface.Site.Planetodetic"/>, as angles. For a site from the kernels whose frame id, 1000000 + NaifId, the
    /// loaded kernels define, that kernel frame (#690, second review): its name in the kernels (DSS-13_TOPO for DSS-13,
    /// whatever the name of the site) and its rotation to the frame of the body read from SPICE (<c>pxform_c</c>), written
    /// as the matrix of a TK frame (<c>TKFRAME_&lt;id&gt;_MATRIX</c>, the rotation from the frame to the frame of the body,
    /// in column order), so that the file defines the frame the kernels define, to the rounding of the matrix; loaded
    /// beside those kernels it assigns their frame again. Before 11.0.0 it wrote the frame of
    /// <see cref="Surface.Site.Planetodetic"/> under the id and, for a site named as its kernel frame, the name of the
    /// kernel frame: 7.76e-8 rad from DSS-13_TOPO.
    /// The frame of the body the TK frame is relative to (<c>TKFRAME_&lt;id&gt;_RELATIVE</c>) is the frame of the body's
    /// data, a frame SPICE knows (ITRF93 for the Earth with the kernels), whatever the Earth orientation parameters (#994, G,
    /// decided by S. Guillet, 2026-12-17): for a site from coordinates of an Earth whose frame is the ITRS of
    /// <see cref="Configuration.SetEarthOrientationParameters"/>, the angles of its ITRS topocentric frame are written as they
    /// are relative to ITRF93, so that SPICE reads that frame within the rotation between the two, about 27 cm at most at
    /// the surface. Without the setting the file is the same as before, byte for byte.
    /// </remarks>
    /// <param name="outputFile">The frame kernel to write.</param>
    /// <exception cref="InvalidOperationException">The name of the site, or of its kernel frame, makes a kernel variable
    /// name SPICE cannot read: a blank, a tab or another whitespace or control character, a quote, a parenthesis, a comma or
    /// '=', or more than 32 bytes in UTF-8, so 21 ASCII characters at most for the name (Kernel Required Reading, "Variable
    /// Name Rules", #676); or the kernel frame of a site from the kernels is not fixed in the frame of its body, which a TK
    /// frame of that body cannot hold. Nothing is written.</exception>
    /// <exception cref="Exceptions.SpiceException">The file it replaces is loaded and its unload fails (SPICE's error): the
    /// file is kept as it was and nothing is written (#799(c), decision 103 of #668).</exception>
    public void Write(FileInfo outputFile)
    {
        var kernelFrameName = KernelFrameNameDefined();
        var frameName = kernelFrameName ?? Name;
        Kernels.TextKernelNames.Check("FRAME_" + frameName.ToUpperInvariant(), $"the site '{Site.Name}'");
        string matrix = kernelFrameName != null ? KernelFrameMatrix(kernelFrameName) : null;
        var template = matrix != null ? "IO.Astrodynamics.Templates.SiteKernelFrameTemplate.tf" : "IO.Astrodynamics.Templates.SiteFrameTemplate.tf";
        using var stream = this.GetType().Assembly.GetManifestResourceStream(template);
        using StreamReader sr = new StreamReader(stream ?? throw new InvalidOperationException());
        var templateData = sr.ReadToEnd();
        var data = templateData
            .Replace("{sitename}", Site.Name.ToUpperInvariant())
            .Replace("{siteid}", Site.NaifId.ToString(CultureInfo.InvariantCulture))
            .Replace("{sitenametopo}", frameName.ToUpperInvariant())
            .Replace("{frameid}", Id!.Value.ToString(CultureInfo.InvariantCulture))
            .Replace("{fixedframe}", Site.CelestialBody.DataFrame.SpiceName.ToUpperInvariant())
            .Replace("{matrix}", matrix)
            .Replace("{long}", (-Site.Planetodetic.Longitude).ToString(CultureInfo.InvariantCulture))
            .Replace("{colat}", (-(Constants.HalfPi - Site.Planetodetic.Latitude)).ToString(CultureInfo.InvariantCulture));
        SpiceApi.Instance.WriteTextKernel(outputFile, data);
    }

    /// <summary>
    /// The name of the frame <see cref="Write"/> defines: the name the loaded kernels give the frame id of a site from the
    /// kernels, or the name of this frame (#690). Read from SPICE for a site from the kernels.
    /// </summary>
    internal string KernelFrameName() => KernelFrameNameDefined() ?? Name;

    // The name the loaded kernels give the frame id of a site from the kernels; null for another site, or when none does
    private string KernelFrameNameDefined() => Site.IsSpiceBacked ? SpiceApi.KernelFrameNameOf(Id!.Value) : null;

    // The rotation from the kernel frame of the site to the frame of its body, as SPICE reads it, in column order: column i
    // the axis i of the kernel frame in the frame of the body. Read at J2000 TDB and 6 h later, half a turn of the Earth:
    // a frame that is not fixed in the frame of the body is rejected (a TK frame of the body is the same at both)
    private string KernelFrameMatrix(string kernelFrameName)
    {
        // The frame of the body's data, which the kernel frame is a TK frame of, whatever the Earth orientation parameters (#994, D)
        var bodyFrame = Site.CelestialBody.DataFrame;
        var atJ2000 = SpiceApi.Instance.TransformFrame(Time.J2000Tdb, this, bodyFrame).Rotation;
        var later = SpiceApi.Instance.TransformFrame(Time.J2000Tdb.AddSeconds(6.0 * 3600.0), this, bodyFrame).Rotation;
        var difference = atJ2000.Conjugate() * later;
        double angle = 2.0 * System.Math.Atan2(difference.VectorPart.Magnitude(), System.Math.Abs(difference.W));
        if (angle > KernelFrameFixedTolerance)
        {
            throw new InvalidOperationException(
                $"The frame {kernelFrameName} the loaded kernels define for the site '{Site.Name}' is not fixed in {bodyFrame.Name} " +
                $"(it turns by {angle.ToString("E3", CultureInfo.InvariantCulture)} rad relative to it in 6 h): a TK frame of {bodyFrame.Name} " +
                "cannot hold it. Use the frame kernel that defines it.");
        }

        // One column per line: CSPICE reads the first 132 characters of a line of a text kernel (the nine components on one
        // line, 240 characters, gave 6)
        var columns = new[] { Vector3.VectorX, Vector3.VectorY, Vector3.VectorZ }.Select(axis => axis.Rotate(atJ2000));
        return string.Join(Environment.NewLine + "                               ",
            columns.Select(c => string.Join(" ", new[] { c.X, c.Y, c.Z }.Select(x => x.ToString("R", CultureInfo.InvariantCulture)))));
    }

    // A TK chain gives the same rotation at every epoch, to the bit; a frame that moves relative to the body by less than
    // this in 6 h is taken as fixed in it
    private const double KernelFrameFixedTolerance = 1e-12;

    /// <summary>
    /// The orientation of the topocentric frame of the site relative to ICRF: X toward the north, Y toward the west and Z
    /// toward the zenith.
    /// </summary>
    /// <remarks>
    /// The frame of a site from the kernels (<see cref="Surface.Site.IsSpiceBacked"/>) whose id, 1000000 + NaifId, the
    /// loaded kernels define is that kernel frame (DSS-13_TOPO of earth_topo_201023.tf for DSS-13), read from SPICE at each
    /// call and not stored, as the frame of a kernel-backed spacecraft (#690): the same frame as the one SPICE reads by
    /// name, on every path. Before 11.0.0 it was built, as the frame of a site from coordinates still is, from
    /// <see cref="Surface.Site.Planetodetic"/>, the position of the site at J2000 TDB on the ellipsoid of the body, which
    /// for DSS-13 departs from DSS-13_TOPO (the coordinates of the station at 2020-10-23 on the WGS84 spheroid) by 7.76e-8
    /// rad, most of it the plate motion between the two epochs. A site from the kernels whose frame no loaded kernel
    /// defines keeps the frame of <see cref="Surface.Site.Planetodetic"/>, computed at each call, and an ephemeris read in
    /// it rotates by that frame, as for a site from coordinates (third review of #690; before, it reached SPICE by the
    /// site's own name and threw SPICE(UNKNOWNFRAME)).
    /// The frame of the coordinates is fixed in the body's <see cref="Body.CelestialBody.Frame"/> for a site from
    /// coordinates, the ITRS of the Earth orientation parameters when they are set, and in the frame of the body's data
    /// (ITRF93 for the Earth with the kernels) for a site from the kernels, whatever the setting (#994, D).
    /// </remarks>
    public override StateOrientation GetStateOrientationToIcrf(Time epoch)
    {
        if (Site.IsSpiceBacked)
        {
            // The decision and the read under one lock (#983); the frame of the coordinates after it
            return SpiceApi.KernelSiteFrameToIcrf(epoch, this) ?? FromPlanetodetic(epoch);
        }

        return LastOrientation(epoch, FromPlanetodetic);
    }

    private CoordinatesSiteFrame _coordinatesFrame;

    /// <summary>
    /// The frame of the J2000 coordinates of the site (<see cref="Surface.Site.Planetodetic"/>), whatever the loaded kernels
    /// define: the frame an ephemeris read in the frame of a site from the kernels rotates by, and a transform composes
    /// through ICRF, once <see cref="SpiceApi.ManagedReadFrame"/> found, under the SPICE lock, that no loaded kernel defines
    /// its frame id (#983: the rotation, which runs after that lock, asked the kernel pool again through
    /// <see cref="GetStateOrientationToIcrf"/>). Its name and id are this frame's, and its orientation labelled with this frame.
    /// </summary>
    internal SiteFrame CoordinatesFrame =>
        Volatile.Read(ref _coordinatesFrame) ?? Interlocked.CompareExchange(ref _coordinatesFrame, new CoordinatesSiteFrame(this), null) ?? _coordinatesFrame;

    // The frame of the coordinates of a site: the orientation of FromPlanetodetic of its site frame, read from no kernel pool decision
    private sealed class CoordinatesSiteFrame : SiteFrame
    {
        private readonly SiteFrame _owner;

        internal CoordinatesSiteFrame(SiteFrame owner) : base(owner.Name, owner.Site)
        {
            _owner = owner;
        }

        public override StateOrientation GetStateOrientationToIcrf(Time epoch) => _owner.FromPlanetodetic(epoch);
    }

    // The frame of the planetodetic coordinates of the site: north, west and zenith, fixed in the frame of its body
    private StateOrientation FromPlanetodetic(Time epoch)
    {
        var celestialBodyFrameToICRF = Site.BodyFixedFrame.ToFrame(ICRF, epoch);
        double[,] rotationMatrix = new double[3, 3];
        rotationMatrix[0, 0] = -System.Math.Sin(Site.Planetodetic.Latitude) * System.Math.Cos(Site.Planetodetic.Longitude);
        rotationMatrix[0, 1] = -System.Math.Sin(Site.Planetodetic.Latitude) * System.Math.Sin(Site.Planetodetic.Longitude);
        rotationMatrix[0, 2] = System.Math.Cos(Site.Planetodetic.Latitude);
        rotationMatrix[1, 0] = System.Math.Sin(Site.Planetodetic.Longitude);
        rotationMatrix[1, 1] = -System.Math.Cos(Site.Planetodetic.Longitude);
        rotationMatrix[1, 2] = 0.0;
        rotationMatrix[2, 0] = System.Math.Cos(Site.Planetodetic.Latitude) * System.Math.Cos(Site.Planetodetic.Longitude);
        rotationMatrix[2, 1] = System.Math.Cos(Site.Planetodetic.Latitude) * System.Math.Sin(Site.Planetodetic.Longitude);
        rotationMatrix[2, 2] = System.Math.Sin(Site.Planetodetic.Latitude);
        Matrix mtx = Matrix.Wrap(rotationMatrix);

        var bodyToTopocentric = mtx.ToQuaternion();
        var rotation = celestialBodyFrameToICRF.Rotation * bodyToTopocentric.Conjugate();
        // The site frame is fixed in the body frame: same angular velocity of ICRF relative to it, which comes
        // in body axes (SPICE convention, see Frame.GetStateOrientationToIcrf) and goes to topocentric axes.
        var angularVelocity = celestialBodyFrameToICRF.AngularVelocity.Rotate(bodyToTopocentric);
        return new StateOrientation(rotation, angularVelocity, epoch, this);
    }
}
