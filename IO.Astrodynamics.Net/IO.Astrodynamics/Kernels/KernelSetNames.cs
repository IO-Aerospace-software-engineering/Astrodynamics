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
/// body X_TOPO of a spacecraft and the frame X_TOPO of a site X define no name twice. Each code is defined by one
/// object too (#870, step 8b of #850): a NAIF body code (<c>NAIF_BODY_CODE</c>) or a frame id
/// (<c>FRAME_&lt;id&gt;_NAME</c>) of two objects makes SPICE read the name, and for a frame its class and centre, from
/// whichever kernel it loads last: an instrument given the id of another spacecraft's frame (NaifId × 1000), or the NAIF
/// id of another spacecraft, or of its own; a spacecraft whose frame id is the NAIF id of another; two sites of one id.
/// </summary>
/// <remarks>
/// Checked where the set is known, before anything is written: <see cref="Spacecraft"/>'s <c>Add*Instrument</c> for the
/// names and codes of one spacecraft, <see cref="Spacecraft.WriteKernels"/> against the sets it loaded that SPICE still holds, and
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
        // The frame before the body of its name, so that a code both define is reported as the frame id (#870)
        yield return new Definition(Space.Frame, frame, frameId, frameOwner, spacecraft);
        yield return new Definition(Space.Body, frame, frameId, frameOwner, spacecraft);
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
        yield return new Definition(Space.Frame, name, instrumentId, owner, source);
        yield return new Definition(Space.Body, name, instrumentId, owner, source);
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
    /// The first definition of <paramref name="definitions"/> that conflicts with an earlier one of another source, in the
    /// order given, or null: two sources that define one name in one name space (#825), or one code in one code space
    /// (#870: a NAIF body code, <c>NAIF_BODY_CODE</c>, or a frame id, <c>FRAME_&lt;id&gt;_NAME</c>), whatever the other.
    /// </summary>
    internal static (Definition First, Definition Second)? FindConflict(IEnumerable<Definition> definitions)
    {
        var names = new Dictionary<(Space, string), Definition>();
        var codes = new Dictionary<(Space, int), Definition>();
        foreach (var definition in definitions)
        {
            if (!names.TryAdd((definition.Space, definition.Name), definition) &&
                !ReferenceEquals(names[(definition.Space, definition.Name)].Source, definition.Source))
            {
                return (names[(definition.Space, definition.Name)], definition);
            }

            if (!codes.TryAdd((definition.Space, definition.Code), definition) &&
                !ReferenceEquals(codes[(definition.Space, definition.Code)].Source, definition.Source))
            {
                return (codes[(definition.Space, definition.Code)], definition);
            }
        }

        return null;
    }

    /// <summary>
    /// Whether two definitions of two sets conflict: one name of one name space under two codes (#825), or one code of
    /// one code space under two names (#870). The same name under the same code (the same object written again) is one
    /// definition.
    /// </summary>
    internal static bool Conflict(Definition first, Definition second) =>
        first.Space == second.Space && (first.Name == second.Name) != (first.Code == second.Code);

    /// <summary>
    /// The remedy of a conflict, after "or" or as a sentence: another name for a name defined twice, another id (of an
    /// instrument, or the NAIF id of a spacecraft) for a code.
    /// </summary>
    internal static string Remedy(Definition first, Definition second) =>
        first.Name == second.Name ? "rename one of them" : "give one of them another id (an instrument's id, or a spacecraft's NAIF id)";

    /// <summary>
    /// The sentence of a conflict: the two objects, the name they define and their codes, or the code they define and
    /// their names.
    /// </summary>
    internal static string Describe(Definition first, Definition second) =>
        first.Name == second.Name
            ? $"{first.Owner} and {second.Owner} both define the {(first.Space == Space.Body ? "body" : "frame")} name {first.Name} " +
              $"(as {first.Code} and {second.Code}), and SPICE reads whichever frame kernel it loads last"
            : $"{first.Owner} and {second.Owner} both define the {(first.Space == Space.Body ? "body code" : "frame id")} {first.Code} " +
              $"(as {first.Name} and {second.Name}), and SPICE reads whichever frame kernel it loads last";
}
