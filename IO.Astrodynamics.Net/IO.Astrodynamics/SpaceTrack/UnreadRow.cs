// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
namespace IO.Astrodynamics.SpaceTrack;

/// <summary>A row of a <see cref="PublicConjunctionList"/> that holds no encounter the library can read.</summary>
/// <param name="Row">Its rank in the list, from 1, the line of the names of a CSV file not counted.</param>
/// <param name="Reason">What is wrong with it.</param>
public readonly record struct UnreadRow(int Row, string Reason);
