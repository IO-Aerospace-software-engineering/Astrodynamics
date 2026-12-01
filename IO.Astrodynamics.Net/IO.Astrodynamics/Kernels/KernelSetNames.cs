// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Surface;

namespace IO.Astrodynamics.Kernels;

/// <summary>
/// The rule of the names the frame kernels of one set of kernels define (#812, #825, step 8 of #850): each body name and
/// each frame name, upper-cased in the invariant culture as the writers write it (#798), is defined by one object of the
/// set. A spacecraft S defines the body S (<c>NAIF_BODY_NAME</c>) and its frame S_FRAME, as a frame (<c>FRAME_S_FRAME</c>)
/// and as a body (FrameTemplate.tf); an instrument I of S the frame S_I, as a frame and as a body
/// (InstrumentFrameTemplate.tf); a site T the body T and its frame, T_TOPO or the name its kernel frame has
/// (SiteFrameTemplate.tf, SiteKernelFrameTemplate.tf). Two definitions of one name, with two codes, make SPICE read
/// whichever kernel it loads last: an instrument named FRAME against its spacecraft's own frame (#812), the instrument B
/// of a spacecraft A against a spacecraft A_B (#825). A body name and a frame name are two name spaces of SPICE, so the
/// body X_TOPO of a spacecraft and the frame X_TOPO of a site X define no name twice.
/// </summary>
/// <remarks>
/// Checked where the set is known, before anything is written: <see cref="Spacecraft"/>'s <c>Add*Instrument</c> for the
/// names of one spacecraft, <see cref="Spacecraft.WriteKernels"/> against the sets it loaded that SPICE still holds, and
/// the Cosmographia export across the objects of its scenario. A kernel-backed spacecraft defines no name of its own
/// here: the library writes none of its kernels.
/// </remarks>
internal static class KernelSetNames
{
    /// <summary>The name space of a definition: SPICE's body names or its frame names.</summary>
    internal enum Space
    {
        Body,
        Frame
    }

    /// <summary>
    /// One name a frame kernel defines: its name space, the upper-cased name, the code it maps to (a NAIF id or a frame
    /// id), the object that defines it, for the message, and the source that object is, compared by reference: the
    /// definitions of one source never conflict with each other.
    /// </summary>
    internal sealed record Definition(Space Space, string Name, int Code, string Owner, object Source);

    /// <summary>
    /// The names the frame kernel of <paramref name="spacecraft"/> defines: its body name, and its frame name as a frame
    /// and as a body; none for a kernel-backed spacecraft.
    /// </summary>
    internal static IEnumerable<Definition> OfSpacecraft(Spacecraft spacecraft)
    {
        if (spacecraft.IsSpiceBacked)
        {
            yield break;
        }

        string frame = spacecraft.Frame.Name.ToUpperInvariant();
        int frameId = spacecraft.Frame.Id!.Value;
        string frameOwner = $"the frame of the spacecraft '{spacecraft.Name}'";
        yield return new Definition(Space.Body, spacecraft.Name.ToUpperInvariant(), spacecraft.NaifId, $"the spacecraft '{spacecraft.Name}'", spacecraft);
        yield return new Definition(Space.Body, frame, frameId, frameOwner, spacecraft);
        yield return new Definition(Space.Frame, frame, frameId, frameOwner, spacecraft);
    }

    /// <summary>
    /// The names the frame kernel of an instrument named <paramref name="instrumentName"/> of id
    /// <paramref name="instrumentId"/> on <paramref name="spacecraft"/> defines: the frame
    /// &lt;SPACECRAFT&gt;_&lt;INSTRUMENT&gt; as a frame and as a body.
    /// </summary>
    internal static IEnumerable<Definition> OfInstrument(Spacecraft spacecraft, string instrumentName, int instrumentId, object source)
    {
        string name = spacecraft.Name.ToUpperInvariant() + "_" + instrumentName.ToUpperInvariant();
        string owner = $"the instrument '{instrumentName}' of the spacecraft '{spacecraft.Name}'";
        yield return new Definition(Space.Body, name, instrumentId, owner, source);
        yield return new Definition(Space.Frame, name, instrumentId, owner, source);
    }

    /// <summary>The names the frame kernels of <paramref name="spacecraft"/> and of each of its instruments define.</summary>
    internal static IEnumerable<Definition> Of(Spacecraft spacecraft) =>
        OfSpacecraft(spacecraft).Concat(spacecraft.Instruments.SelectMany(x => OfInstrument(spacecraft, x.Name, x.NaifId, x)));

    /// <summary>
    /// The names the frame kernel of <paramref name="site"/> defines: its body name and the name of its frame, as
    /// <see cref="SiteFrame.Write"/> writes it.
    /// </summary>
    internal static IEnumerable<Definition> Of(Site site)
    {
        yield return new Definition(Space.Body, site.Name.ToUpperInvariant(), site.NaifId, $"the site '{site.Name}'", site);
        yield return new Definition(Space.Frame, site.Frame.KernelFrameName().ToUpperInvariant(), site.Frame.Id!.Value,
            $"the frame of the site '{site.Name}'", site);
    }

    /// <summary>
    /// The first name two sources of <paramref name="definitions"/> define in one name space, in the order given, or null.
    /// </summary>
    internal static (Definition First, Definition Second)? FindConflict(IEnumerable<Definition> definitions)
    {
        var defined = new Dictionary<(Space, string), Definition>();
        foreach (var definition in definitions)
        {
            if (!defined.TryAdd((definition.Space, definition.Name), definition) &&
                !ReferenceEquals(defined[(definition.Space, definition.Name)].Source, definition.Source))
            {
                return (defined[(definition.Space, definition.Name)], definition);
            }
        }

        return null;
    }

    /// <summary>
    /// The sentence of a conflict: the two objects, the name they define and their codes.
    /// </summary>
    internal static string Describe(Definition first, Definition second) =>
        $"{first.Owner} and {second.Owner} both define the {(first.Space == Space.Body ? "body" : "frame")} name {first.Name} " +
        $"(as {first.Code} and {second.Code}), and SPICE reads whichever frame kernel it loads last";
}
