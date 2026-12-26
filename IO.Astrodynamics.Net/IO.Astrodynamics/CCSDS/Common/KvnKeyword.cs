// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// A keyword of the text form (KVN) of a message: the element of the NDM/XML form it is, in the block that holds it.
/// </summary>
/// <param name="Name">The keyword, the name of its XML element.</param>
/// <param name="Block">The path of the block that holds it, from the root of the message, its names separated by '/'.</param>
/// <param name="IsReal">Whether its value is a real number, which the writer puts in the form of the standard.</param>
/// <param name="Unit">The one unit of its value, null for a value without a unit.</param>
/// <param name="Opens">The block of its path a new one of which it opens each time it is met, null for a keyword met once.</param>
internal sealed record KvnKeyword(string Name, string Block, bool IsReal = false, string? Unit = null, string? Opens = null);
