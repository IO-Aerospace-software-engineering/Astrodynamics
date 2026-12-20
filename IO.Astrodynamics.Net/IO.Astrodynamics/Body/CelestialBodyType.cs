namespace IO.Astrodynamics.Body;

/// <summary>
/// The type of a celestial body, the one classification of <see cref="CelestialBody.ToString"/> and of the type the
/// command-line tool writes (#1038, decided by S. Guillet, 2026-12-20), so that the two cannot drift.
/// </summary>
internal enum CelestialBodyType
{
    /// <summary>A planet (NAIF identifier k99).</summary>
    Planet,

    /// <summary>A natural satellite.</summary>
    Moon,

    /// <summary>An asteroid or a comet (above 1000, below the stars).</summary>
    Asteroid,

    /// <summary>The barycentre of a system (0 to 9).</summary>
    Barycenter,

    /// <summary>The Sun or a star of the library.</summary>
    Star,

    /// <summary>A Lagrange point (391 to 395).</summary>
    LagrangePoint,

    /// <summary>A site of a body SPICE names (body × 1000 + site, as #651 classifies it).</summary>
    Site,

    /// <summary>An identifier no category holds, as a body built from custom parameters may have.</summary>
    Unknown
}
