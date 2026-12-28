// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;

namespace IO.Astrodynamics.Atmosphere;

/// <summary>The space weather measured on one day, an entry of a <see cref="SpaceWeatherTable"/>.</summary>
/// <param name="Date">The day, in UTC.</param>
/// <param name="F107">The F10.7 solar radio flux of the day itself, as observed (not adjusted to 1 au), in 10⁻²² W·m⁻²·Hz⁻¹,
/// above 0; null when it was not measured, or not yet.</param>
/// <param name="Ap">The daily geomagnetic index Ap of the day, 0 or more; null when it was not measured, or not yet.</param>
public readonly record struct SpaceWeatherDay(DateOnly Date, double? F107, double? Ap);
