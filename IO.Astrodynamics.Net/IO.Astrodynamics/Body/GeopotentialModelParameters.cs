// Copyright 2024. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Physics;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Body
{
    /// <summary>
    /// A gravity model of one body: its coefficients (a model file, a stream, or EGM2008 embedded in the library), the degree
    /// of the field, and what the coefficients mean: the body they describe, the body-fixed axes they were determined in, and
    /// the gravitational parameter and the reference radius they are normalized to. A value: immutable, equal to another of
    /// the same source, degree, body, axes, constants and central term.
    /// </summary>
    /// <remarks>
    /// The coefficient file carries none of this, so a model is not complete without it: the publication of the model gives the
    /// four. <see cref="Egm2008"/> has those of EGM2008 and is the model of the Earth. A model is refused on another body than
    /// its own, and its field is computed in its own axes whatever the body-fixed frame the kernels give the body: a model of
    /// the Moon determined in the principal axes (<c>MOON_PA</c>) is evaluated there, also where <see cref="CelestialBody.Frame"/>
    /// is <c>MOON_ME</c> or <c>IAU_MOON</c>, about 0.03° (900 m on the surface) away. The central term takes the GM of the body by
    /// default, or the GM of the model with <see cref="CentralTerm"/> set to
    /// <see cref="GeopotentialCentralTerm.ModelGravitationalParameter"/>.
    /// <para>
    /// One instance builds any number of bodies, on any thread, and is given to any number of propagations
    /// (<see cref="Propagator.PropagationOptions.Geopotential"/>): the coefficients are read once and shared, and each body
    /// and each propagation gets its own field (<see cref="GeopotentialGravitationalField"/>, not thread-safe), as from a
    /// fresh instance (#674; R06 of #668).
    /// </para>
    /// <para>
    /// Two parameters are equal when they read the same source (the same full path of a model file, EGM2008 embedded, or
    /// streams of the same bytes) with the same degree, body, axes, constants and central term (R06 of #668: before 11.0.0 a class
    /// compared by reference, which held the <see cref="StreamReader"/> of its file). Two equal parameters give equal
    /// fields; a propagation also takes as one model two parameters of different sources whose fields hold the same
    /// coefficients (<see cref="Propagator.PropagationOptions.Geopotential"/>).
    /// </para>
    /// </remarks>
    public sealed record GeopotentialModelParameters
    {
        /// <summary>
        /// The gravitational parameter of EGM2008, 3.986004415e14 m³/s², to which its coefficients are normalized: the
        /// <c>earth_gravity_constant</c> of the ICGEM distribution of the model (Pavlis, Holmes, Kenyon and Factor,
        /// 2012, Journal of Geophysical Research 117, B04406; verified by S. Guillet, 2026-10-23). A TT-compatible value.
        /// </summary>
        internal const double Egm2008GravitationalParameter = 3.986004415e14;

        /// <summary>
        /// The reference radius of EGM2008, 6378136.3 m, to which its coefficients are normalized: the <c>radius</c> of
        /// the ICGEM distribution of the model (Pavlis et al., 2012; verified by S. Guillet, 2026-10-23).
        /// </summary>
        internal const double Egm2008ReferenceRadius = 6378136.3;

        /// <summary>
        /// The highest degree of the EGM2008 coefficients embedded in the library (<see cref="Egm2008"/>): 70, those of
        /// <c>EGM2008_to70_TideFree</c>, the file of the tests (<c>Data/SolarSystem</c>), byte for byte.
        /// </summary>
        public const int Egm2008MaximumDegree = 70;

        // The logical name of the embedded EGM2008 coefficients (IO.Astrodynamics.csproj)
        private const string Egm2008Resource = "IO.Astrodynamics.Physics.Models.EGM2008_to70_TideFree";

        // The key of the source: the full path of a model file, the embedded EGM2008, or the bytes of a stream
        private readonly string _path;
        private readonly bool _embedded;
        private readonly byte[] _content;

        // Read once, by the first body or propagation built from these parameters, on any thread; a parse error is kept
        // and thrown again by every body built from them (#674). A copy made by `with` shares it
        private readonly Lazy<GeopotentialModelReader> _modelReader;

        private readonly int _degree;
        private readonly GeopotentialCentralTerm _centralTerm;

        // The body the coefficients describe, and the axes they were determined in: null for those of the body itself
        private readonly NaifObject _body;

        /// <summary>
        /// The gravity model of the file at <paramref name="geopotentialModelPath"/>, with the body, the axes and the constants
        /// its publication gives.
        /// </summary>
        /// <param name="geopotentialModelPath">The path of the model file, compared by its full path.</param>
        /// <param name="geopotentialDegree">The degree of the field.</param>
        /// <param name="body">The body the model describes, <c>PlanetsAndMoons.Moon</c> for instance.</param>
        /// <param name="frame">The body-fixed axes in which the coefficients were determined, <c>new Frame("MOON_PA")</c> for
        /// instance. Axes the data provider does not know are refused when a propagation is built.</param>
        /// <param name="gravitationalParameter">The gravitational parameter to which the coefficients are normalized, with the
        /// time scale its publication gives.</param>
        /// <param name="referenceRadius">The reference radius to which the coefficients are normalized, in m.</param>
        /// <exception cref="ArgumentNullException"><paramref name="geopotentialModelPath"/>, <paramref name="body"/> or
        /// <paramref name="frame"/> is null.</exception>
        /// <exception cref="ArgumentException"><paramref name="gravitationalParameter"/> has no value (<c>default</c>).</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="geopotentialDegree"/> is negative, or
        /// <paramref name="referenceRadius"/> is not finite and above 0.</exception>
        /// <exception cref="FileNotFoundException">No file is at <paramref name="geopotentialModelPath"/>.</exception>
        public GeopotentialModelParameters(string geopotentialModelPath, int geopotentialDegree, INaifObject body, Frame frame,
            GravitationalParameter gravitationalParameter, double referenceRadius)
            : this(FullPathOf(geopotentialModelPath), false, null, geopotentialDegree, KnownObject(body),
                frame ?? throw new ArgumentNullException(nameof(frame)), gravitationalParameter, referenceRadius)
        {
        }

        /// <summary>
        /// The gravity model read from <paramref name="geopotentialModelStream"/>, with the body, the axes and the constants its
        /// publication gives. The stream is read to its end here and left open; the parameters keep its bytes, compared by value.
        /// </summary>
        /// <param name="geopotentialModelStream">The stream of the model.</param>
        /// <param name="geopotentialDegree">The degree of the field.</param>
        /// <param name="body">The body the model describes, <c>PlanetsAndMoons.Moon</c> for instance.</param>
        /// <param name="frame">The body-fixed axes in which the coefficients were determined, <c>new Frame("MOON_PA")</c> for
        /// instance. Axes the data provider does not know are refused when a propagation is built.</param>
        /// <param name="gravitationalParameter">The gravitational parameter to which the coefficients are normalized, with the
        /// time scale its publication gives.</param>
        /// <param name="referenceRadius">The reference radius to which the coefficients are normalized, in m.</param>
        /// <exception cref="ArgumentNullException"><paramref name="geopotentialModelStream"/>, <paramref name="body"/> or
        /// <paramref name="frame"/> is null.</exception>
        /// <exception cref="ArgumentException"><paramref name="gravitationalParameter"/> has no value (<c>default</c>).</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="geopotentialDegree"/> is negative, or
        /// <paramref name="referenceRadius"/> is not finite and above 0.</exception>
        public GeopotentialModelParameters(Stream geopotentialModelStream, int geopotentialDegree, INaifObject body, Frame frame,
            GravitationalParameter gravitationalParameter, double referenceRadius)
            : this(null, false, ContentOf(geopotentialModelStream), geopotentialDegree, KnownObject(body),
                frame ?? throw new ArgumentNullException(nameof(frame)), gravitationalParameter, referenceRadius)
        {
        }

        private GeopotentialModelParameters(string path, bool embedded, byte[] content, int degree, NaifObject body, Frame frame,
            GravitationalParameter gravitationalParameter, double referenceRadius)
        {
            if (degree < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(GeopotentialDegree), degree,
                    "The degree of a geopotential must be 0 or more.");
            }

            _path = path;
            _embedded = embedded;
            _content = content;
            _degree = degree;
            _body = body;
            Frame = frame;
            GravitationalParameter = gravitationalParameter.Required(nameof(gravitationalParameter));
            ReferenceRadius = Positive(referenceRadius, nameof(referenceRadius));
            _modelReader = new Lazy<GeopotentialModelReader>(() => new GeopotentialModelReader(OpenSource()),
                LazyThreadSafetyMode.ExecutionAndPublication);
        }

        /// <summary>
        /// EGM2008, tide free, embedded in the library to degree <see cref="Egm2008MaximumDegree"/> (70), to degree
        /// <paramref name="degree"/>: the model of the Earth, the coefficients of <c>EGM2008_to70_TideFree</c> with EGM2008's
        /// constants (3.986004415e14 m³/s² in TT, 6378136.3 m), in the body-fixed frame of the Earth (<see cref="CelestialBody.Frame"/>,
        /// the ITRS once the application has set its Earth orientation parameters), without a file to ship (R06 of #668).
        /// </summary>
        /// <param name="degree">The degree of the field, from 0 to 70.</param>
        /// <returns>The parameters.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="degree"/> is negative or above 70.</exception>
        public static GeopotentialModelParameters Egm2008(int degree)
        {
            if (degree > Egm2008MaximumDegree)
            {
                throw new ArgumentOutOfRangeException(nameof(degree), degree,
                    $"The embedded EGM2008 goes to degree {Egm2008MaximumDegree}: pass a degree of at most " +
                    $"{Egm2008MaximumDegree}, or the parameters of a model file that goes further.");
            }

            return new GeopotentialModelParameters(null, true, null, degree, PlanetsAndMoons.Earth, null,
                new GravitationalParameter(Egm2008GravitationalParameter, TimeScale.TT), Egm2008ReferenceRadius);
        }

        /// <summary>
        /// The coefficients of the model, read once and shared, read only, by the fields of every body and propagation
        /// built from these parameters (#674).
        /// </summary>
        internal GeopotentialModelReader ModelReader => _modelReader.Value;

        /// <summary>
        /// Gets the degree of the geopotential model (an <see cref="int"/> since 11.0.0, a <see cref="ushort"/> before).
        /// </summary>
        /// <remarks>
        /// At most the highest degree of the model file (70 for EGM2008_to70_TideFree), whose every coefficient (n, m) with
        /// 2 ≤ n ≤ degree must be present. It is checked when a body or a propagation is built from these parameters, which
        /// reads the file once (#674): it throws <see cref="ArgumentOutOfRangeException"/> (<c>maxDegrees</c>) for a degree
        /// above the file, and <see cref="ArgumentException"/> for a missing coefficient (#689; before 11.0.0 both were
        /// read as zeros).
        /// </remarks>
        public int GeopotentialDegree => _degree;

        /// <summary>Gets the NAIF identifier of the body the model describes, the only one it is accepted on.</summary>
        public int BodyNaifId => _body.NaifId;

        /// <summary>The name of the body, for the messages.</summary>
        internal string BodyName => _body.Name;

        /// <summary>The name of the model for a CDM, or null when it is not known.</summary>
        internal string ModelName => _embedded ? "EGM2008" : null;

        /// <summary>
        /// Gets the body-fixed axes in which the coefficients were determined and the field is computed; null for
        /// <see cref="Egm2008"/>, whose axes are those of the Earth (<see cref="CelestialBody.Frame"/>).
        /// </summary>
        public Frame Frame { get; }

        /// <summary>Gets the gravitational parameter to which the coefficients are normalized, with its time scale.</summary>
        public GravitationalParameter GravitationalParameter { get; }

        /// <summary>Gets the reference radius to which the coefficients are normalized, in m.</summary>
        public double ReferenceRadius { get; }

        /// <summary>
        /// Gets or initializes the gravitational parameter of the central term of the field: the GM of the body
        /// (<see cref="GeopotentialCentralTerm.BodyGravitationalParameter"/>, the default), or the GM of the model,
        /// with which the harmonics are evaluated (<see cref="GeopotentialCentralTerm.ModelGravitationalParameter"/>),
        /// so that the whole field takes the constants of the model, as GMAT applies a <c>.cof</c> header.
        /// </summary>
        /// <remarks>
        /// The option changes the field only: <see cref="CelestialItem.GM"/>, the
        /// third-body perturbations and the conversions of orbital parameters keep the GM of the body.
        /// </remarks>
        /// <exception cref="ArgumentOutOfRangeException">The value is not a member of
        /// <see cref="GeopotentialCentralTerm"/>.</exception>
        public GeopotentialCentralTerm CentralTerm
        {
            get => _centralTerm;
            init
            {
                if (!Enum.IsDefined(value))
                {
                    throw new ArgumentOutOfRangeException(nameof(CentralTerm), value,
                        "The central term must be a member of GeopotentialCentralTerm.");
                }

                _centralTerm = value;
            }
        }

        /// <summary>
        /// Whether <paramref name="other"/> reads the same source (the same full path, EGM2008 embedded, or streams of the
        /// same bytes) with the same degree, body, axes, constants and central term.
        /// </summary>
        /// <param name="other">The other parameters.</param>
        /// <returns>Whether both are the same model.</returns>
        public bool Equals(GeopotentialModelParameters other)
        {
            if (ReferenceEquals(this, other))
            {
                return true;
            }

            return other is not null && _degree == other._degree && _embedded == other._embedded &&
                   string.Equals(_path, other._path, StringComparison.Ordinal) &&
                   (ReferenceEquals(_content, other._content) ||
                    (_content != null && other._content != null && _content.AsSpan().SequenceEqual(other._content))) &&
                   BodyNaifId == other.BodyNaifId && Frame == other.Frame &&
                   GravitationalParameter.Equals(other.GravitationalParameter) &&
                   ReferenceRadius.Equals(other.ReferenceRadius) && _centralTerm == other._centralTerm;
        }

        /// <summary>
        /// The model in words, for the messages of a propagation: its source, degree, axes, constants and central term.
        /// </summary>
        internal string Description =>
            (_embedded ? "EGM2008 (embedded)" : _path != null ? $"'{_path}'" : $"a stream of {_content.Length} bytes") +
            $" to degree {_degree}" +
            (_embedded ? string.Empty : string.Create(CultureInfo.InvariantCulture, $" in {Frame}, GM {GravitationalParameter}, radius {ReferenceRadius:R} m")) +
            (_centralTerm == GeopotentialCentralTerm.ModelGravitationalParameter ? ", central term of the model" : string.Empty);

        /// <inheritdoc />
        public override int GetHashCode() =>
            HashCode.Combine(_degree, _path, _content?.Length ?? -1, BodyNaifId, Frame, GravitationalParameter, ReferenceRadius,
                _centralTerm);

        private static NaifObject KnownObject(INaifObject body)
        {
            ArgumentNullException.ThrowIfNull(body);
            return new NaifObject(body.NaifId, body.Name);
        }

        private StreamReader OpenSource()
        {
            if (_embedded)
            {
                var stream = typeof(GeopotentialModelParameters).Assembly.GetManifestResourceStream(Egm2008Resource) ??
                             throw new InvalidOperationException(
                                 $"The embedded EGM2008 coefficients ({Egm2008Resource}) are missing from the library.");
                return new StreamReader(stream);
            }

            return _content != null
                ? new StreamReader(new MemoryStream(_content, false))
                : new StreamReader(new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read));
        }

        private static string FullPathOf(string path)
        {
            ArgumentNullException.ThrowIfNull(path, "geopotentialModelPath");
            var fullPath = Path.GetFullPath(path);
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException($"The geopotential model file '{path}' does not exist.", fullPath);
            }

            return fullPath;
        }

        private static byte[] ContentOf(Stream stream)
        {
            ArgumentNullException.ThrowIfNull(stream, "geopotentialModelStream");
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            return copy.ToArray();
        }

        private static double Positive(double value, string name)
        {
            if (!double.IsFinite(value) || value <= 0.0)
            {
                throw new ArgumentOutOfRangeException(name, value, "The constant of the model must be finite and positive.");
            }

            return value;
        }
    }
}
