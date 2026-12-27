// LEAF for Meitou: worn and body meshes another code mod makes at run time (author PZA, GPLv3 or later).
// Such a mod draws a part or a body under a name of its own that is no file, and answers the game's lookup (AssetLocator.FindMesh) and mesh
// reader (OgreMeshReader.ReadFile) for it. The names are often new per character and per change (a torn sleeve, a wound), so nothing LEAF
// makes may be keyed by them: a cache would grow for as long as the game runs, and hair would be made again at every change.
//   a worn part: LEAF rigs files only -> it stays as that mod draws it (OnDisk is null, ClothDecide logs it as one counted rule)
//   a body: LEAF reads the last real body file seen on the same rig (RealBody); the skeleton, the head and the colliders are that body's
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using Meitou.Data.Characters;

namespace PZA.LEAF.Meitou.Cloth;

public static class RunTimeMesh
{
    static readonly ConditionalWeakTable<SkeletonRig, string> s_real = new();
    public static long BodiesSeen, BodiesKnown;

    /// <summary>The path when it names a file on disk, else null: what a lookup answered may be another mod's run-time mesh.</summary>
    public static string? OnDisk(string? found) => found is not null && File.Exists(found) ? found : null;

    /// <summary>The body file LEAF reads for a body on <paramref name="rig"/>: <paramref name="found"/> itself when it is a file (remembered for
    /// the rig), else the last real body file seen on that rig, else the first run-time body seen on it (read once, through the game's reader):
    /// never a new name per change.</summary>
    public static string RealBody(SkeletonRig rig, string found)
    {
        if (File.Exists(found)) { s_real.AddOrUpdate(rig, found); return found; }
        Interlocked.Increment(ref BodiesSeen);
        string body = s_real.GetValue(rig, _ => found);
        if (!ReferenceEquals(body, found)) Interlocked.Increment(ref BodiesKnown);
        return body;
    }
}
