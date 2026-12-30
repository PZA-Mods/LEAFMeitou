// LEAF for Meitou. Author: PZA. Licence: GPLv3 or later.
// P/Invoke view of native/leafcore.h (ABI 3; every ABI is a superset of the one before). Only blittable types cross: every struct mirrors its C twin field by field (all fields 4 or 8
// bytes, x64 natural alignment) and carries `size`. leafcore.dll is resolved from the mod folder by Meitou's ModLoadContext
// (LoadUnmanagedDll) and, in the offline check, from the assembly's folder.
using System.Runtime.InteropServices;

namespace PZA.LEAF.Meitou.Native;

[StructLayout(LayoutKind.Sequential)]
public struct LeafRigRegion
{
    public int Type;
    public float Lo0, Lo1, Lo2, Hi0, Hi1, Hi2;
}

[StructLayout(LayoutKind.Sequential)]
public struct LeafRigRegionArray
{
    public LeafRigRegion R0, R1, R2, R3, R4, R5, R6, R7;
    public void Set(int index, LeafRigRegion v)
    {
        switch (index)
        {
            case 0: R0 = v; break; case 1: R1 = v; break; case 2: R2 = v; break; case 3: R3 = v; break;
            case 4: R4 = v; break; case 5: R5 = v; break; case 6: R6 = v; break; case 7: R7 = v; break;
        }
    }
}

[StructLayout(LayoutKind.Sequential)]
public struct LeafRigParams
{
    public uint Size;
    public float Cell, MinLoose, SpanMaxDeg, GapDeg, MinWeight;
    public int MaxRows, MaxCols, MaxGrids, MaxChains, MaxChainLinks, BoneLimit, MaxWeights, MinGridVerts, MaxTries;
    public float Gap, FromY, LegRadius, LegMargin, SheetBelow;
    public int Dangle, BodyDist, LegwearStrips, PackStraps;
    /// <summary>ABI 9: LooseParams::headTails (headwear: only the tails become chains). leaf_settings_from_ini(kind 2) sets it.</summary>
    public int HeadTails;
    /// <summary>ABI 9: Params::fullClothRow, the plugin's hem rule (JobParams sets it; ABI 1..8 dropped it).</summary>
    public float FullClothRow;
    /// <summary>ABI 16: LooseParams::stripsOnly (armour the class rule keeps still: only its strips). leaf_settings_from_ini(kind 3) sets it.</summary>
    public int StripsOnly;
    /// <summary>ABI 16: LooseParams::bodysuitStill (a head-to-feet bodysuit is fitted: only its strips move; default 1).</summary>
    public int BodysuitStill;
    /// <summary>ABI 18: LooseParams::forceSheet (leaf.json "cloak": true whole-garment draped cloak sheet; default 0).</summary>
    public int ForceSheet;
    /// <summary>ABI 25: LooseParams::pinMode (0 legacy, 1 auto, 2 top, 3 rigid; leaf.json "pin").</summary>
    public int PinMode;
    /// <summary>ABI 25: Params::wrapGrids (1 = seamless 360-deg cylindrical grid; leaf.json "wrap": true).</summary>
    public int WrapGrids;
    /// <summary>ABI 27: explicit leaf.json "regions" (0..8 pendulums / planar sheets).</summary>
    public int RegionCount;
    public LeafRigRegionArray Regions;
    /// <summary>ABI 29: the drape recipe (leaf.json "drape"; 0 none, 1 straw, 2 cape, 3 overlay, 4 skirt): only with the New cape rigs setting on.</summary>
    public int Drape;
}

[StructLayout(LayoutKind.Sequential)]
public struct LeafTuning
{
    public uint Size;
    public float Gravity, Drag, Bend, Inertia, Shear, Damp, Hold, MaxTwist;
    public int HoldMode;
    public float RelDrag, AirDrag, Flutter, FlutterHz, FlutterGain, PushSoak, LiftMargin, WindFacing, MaxLiftDeg;
    public int BagColliders;
    public uint SkipCapMask;
    public float SeamSlack, ParticleRadius, MaxStretch, ResetDistance, ChainDrag, ChainRadius, ChainMaxDeg;
    public int Colliders, Ground;
    /// <summary>ABI 9: strips only, pull toward the rest place per second (0 = off; headwear tails 4).</summary>
    public float ChainHold;
    /// <summary>ABI 17: the strip flutter, a gusting push across the apparent wind (LEAF.ini StripFlutter; 0 = off).</summary>
    public float ChainFlutter;
    /// <summary>ABI 28: a coat stays this far outside its own skinned surface, model units (less than 0 = off).</summary>
    public float Backstop;
    /// <summary>ABI 30: 1 = the cloth between the bones meets the body too (the "cape" drape recipe).</summary>
    public int CellCollide;
    /// <summary>ABI 30: the arm colliders are at least this thick, model units (0 = the bare arm).</summary>
    public float ArmFat;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct LeafRigCreateInfo
{
    public uint Size;
    public byte* GarmentFile;
    public byte* Mesh; public nuint MeshLen;
    public byte* GarmentSkelName;
    public byte* GarmentSkel; public nuint GarmentSkelLen;
    public byte* BodySkelName;
    public byte* BodySkel; public nuint BodySkelLen;
    public byte* BodyMesh; public nuint BodyMeshLen;
    public LeafRigParams* Params;
    public byte* CacheDir;
    public ulong CacheCap;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct LeafRigInfo
{
    public uint Size;
    public int State;
    public int BodyBones, ClothBones, Grids, Chains, FromCache, Remapped, DroppedWeights, LogLines;
    public float HangLen;
    public double MsParse, MsGen, MsWrite, MsTotal;
    public fixed byte Stem[96];
    public fixed byte Why[160];
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct LeafStepIn
{
    public uint Size;
    public float Dt;
    public fixed float P[3];
    public fixed float Q[4];   // w x y z
    public float S;
    public fixed float Wind[3];
    public float Clock;
    public uint Flags;
}

[StructLayout(LayoutKind.Sequential)]
public struct LeafCounters
{
    public uint Size;
    public int Frames, Steps, Paused, NonFinite, RestFallback, GridsRefused, ChainsRefused;
    public int ResetsJump, ResetsNaN, CapPushes, HoldSteps, GroundHits, TetherClamps, BadBody, ChainCaps;
    public int DragFrameSteps, FlutterSteps, WindFlutterSteps, LiftClamps, LiftCapHolds, BagInside, SeamPairs, SeamPulls;
    public float SeamStretchMax, SwingMax;
    public double MsSum, MsMax;
    public int Faults;
    public int RecordedFrames;
    // ---- ABI 3
    public int FixedSteps, FixedSlices, FixedHeld;
    /// <summary>Body capsules this driver collides with; <see cref="LeafCore.leaf_driver_body_cap"/> gives each one's two bones.</summary>
    public int NumCaps;
    /// <summary>Capsule pushes per body capsule (MakeBodyCaps order: chest, neck, hips, belly, L/R thigh, L/R calf, L/R upper arm,
    /// L/R forearm when the race has every bone). Cumulative since the driver was made, like the other counters.</summary>
    public PushByCap PushByCap;
    // ---- ABI 12: the extra colliders (leaf_driver_set_extra_caps)
    public int ExtraCaps;
    public PushByExtra PushByExtra;
    public int PushByPack, PushByWeapon;
    public int ExtraInside;
}

[System.Runtime.CompilerServices.InlineArray(LeafCore.MaxExtraCaps)]
public struct PushByExtra { int _e0; }

/// <summary>A capsule carried by one body bone (a worn pack, a back / hip weapon): ends in the MODEL BIND pose, r in model units.</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct LeafBoneCap
{
    public uint Size;
    public int Bone;
    public fixed float A[3];
    public fixed float B[3];
    public float R;
    /// <summary>LeafCore.BoneCapPack / BoneCapWeapon.</summary>
    public int Kind;
}

[System.Runtime.CompilerServices.InlineArray(LeafCore.MaxBodyCaps)]
public struct PushByCap { int _e0; }

/// <summary>leaf::pack::Rig (PackSway.h): the pack sway's pivot, centre and out-of-the-back direction, bind space, model units.</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct LeafPackRig
{
    public uint Size;
    public fixed float P[3];
    public fixed float C[3];
    public fixed float Out[3];
    public int Bone;
    public int Ok;
}

/// <summary>leaf_decide_mesh's answer: AutoClothDecide.h DominanceOf (+ PackRigOf when the body's axis was given).</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct LeafDecideInfo
{
    public uint Size;
    public int Rigid, BonesUsed, TopBone;
    public float TopShare;
    public int Subs, Vertices;
    public int PackTried, PackVerts;
    public fixed float SpineXZ[2];
    public LeafPackRig Pack;
}

[StructLayout(LayoutKind.Sequential)]
/// <summary>ABI 19 (leaf_bodyx_*): one vertex's skin weights (up to 4).</summary>
public unsafe struct LeafBodyxVw { public int N; public fixed int Bone[4]; public fixed float W[4]; }

/// <summary>ABI 19: the body copy's input (GluteRig.h: the glute region and auto-tails).</summary>
public unsafe struct LeafBodyxIn
{
    public uint Size; public int Verts; public float* Pos; public LeafBodyxVw* Vw; public int TriIndices; public uint* Tris;
    public int Bones; public byte** Names; public float* BindPos; public byte* Mesh; public int Glute, Tail; public int FirstExtra;
}

/// <summary>ABI 19: what leaf_bodyx_build found.</summary>
public unsafe struct LeafBodyxOut
{
    public uint Size; public int Glute, GluteL, GluteR; public fixed float GluteBind[6];
    public int Tail, TailFirst, TailBones, TailAnchor, TailVerts, TailStub; public fixed float TailBind[18]; public float TailWidth, TailLength;
    public int Changed; public fixed byte GluteWhy[96]; public fixed byte TailWhy[96];
}

public struct LeafChestParams
{
    public uint Size;
    public float Hz, Damp, Gain, MaxUp, MaxSide, MaxIn, SideGain, InGain;
}

[StructLayout(LayoutKind.Sequential)]
public struct LeafChestCounters
{
    public uint Size;
    public int Steps, Resets, UpCaps, SideCaps, InCaps;
    public float OffMax, OffSum;
    public int OffN;
}

// ---- ABI 4: per-character state rules (AttachState.h) and LOD (LodPolicy.h). Booleans are ints (0 / 1).
/// <summary>attach::Action: what to do with a character's LEAF attachments this frame.</summary>
public enum LeafAction { Simulate = 0, Freeze, Hide, Reset, Destroy }

/// <summary>attach::Rule: which rule decided (also the index of <see cref="LeafCore.leaf_attach_fired"/>'s counts).</summary>
public enum LeafRule
{
    None = 0, Loading, Deactivated, LodNone, LodFrozen, Paused, Storm, Teleport, Outfit, Resume,
    Dead, Down, Ragdoll, Carried, Carrying, Bed, Machine, Indoors, HighSpeed, Lying, Count
}

/// <summary>lod::Tier, best last.</summary>
public enum LeafTier { None = 0, Frozen = 1, Hz15 = 2, Hz30 = 3, Full = 4 }

[StructLayout(LayoutKind.Sequential)]
public struct LeafAttachParams
{
    public uint Size;
    public float CopyWait, ResumeReset;
    public int StormResets;
    public float StormWindow, StormFreeze, MaxSpeed, HighSpeed, LyingOn, LyingOff, BedSettle;
}

[StructLayout(LayoutKind.Sequential)]
public struct LeafAttachIn
{
    public uint Size;
    public int SaveLoading, Deactivated, LodTier, Paused;
    public float GameSpeed;
    public int Dead, Down, Ragdoll, Carried, Carrying, InBed, OnMachine, Indoors, Teleported, OutfitChanged;
    /// <summary>Pelvis -> neck angle from up (degrees); &lt; 0 = unknown.</summary>
    public float TorsoTiltDeg;
}

[StructLayout(LayoutKind.Sequential)]
public struct LeafAttachOut
{
    public uint Size;
    public int Action, Rule, Lying, CopiesAllowed, WorldWind;
    public float BodyShare, Speed;
    public int GroundFeet;
}

[StructLayout(LayoutKind.Sequential)]
public struct LeafLodParams
{
    public uint Size;
    public int MaxSimulated, MaxParticles;
    public float FullDist, Hz30Dist, Hz15Dist, DrawDist, Hyst, MinHold, SquadBonus, IncumbentBonus, BudgetMs;
}

[StructLayout(LayoutKind.Sequential)]
public struct LeafLodChar
{
    public uint Size;
    public uint Id;
    /// <summary>To the camera, world units (10 per metre).</summary>
    public float Dist;
    public int OnScreen, PlayerSquad, HasLeaf, Particles;
}

[StructLayout(LayoutKind.Sequential)]
public struct LeafLodCounters
{
    public uint Size;
    public int NoLeaf, BadDist, Offscreen, Held, CapCount, CapParticles, CapBudget, Overflow, BudgetDown, BudgetUp;
    public int BudgetCap;
    public float Ms;
    public int Tracked;
}

// ---- ABI 5: wind (WindModel.h) and storm boost (StormBoost.h). Plain structs the caller owns and keeps between frames.
[StructLayout(LayoutKind.Sequential)]
public struct LeafWindState { public uint Size; public float DirX, DirZ; public int HaveDir; }

[StructLayout(LayoutKind.Sequential)]
public struct LeafSharedWind { public uint Size; public float DirX, DirZ, Speed, Gust, Stamp; public int Valid; }

[StructLayout(LayoutKind.Sequential)]
public struct LeafMotionLimits { public uint Size; public float Tau, MaxSpeed, TeleportDist, TeleportSpeed; }

[StructLayout(LayoutKind.Sequential)]
public struct LeafMotionTrack
{
    public uint Size;
    public float Px, Py, Pz, Vx, Vy, Vz;
    public int Have, Teleports, Clamps, Rejects;
}

[StructLayout(LayoutKind.Sequential)]
public struct LeafAirParams { public uint Size; public float AirDrag, BodyShare, WindGain, MaxAirSpeed, MaxAccel; }

/// <summary>WindModel.h MotionResult.</summary>
public enum LeafMotion { Ok = 0, First, Teleport, Clamped, Rejected }

// ---- ABI 7: the bead solvers (ChainSim.h, NecklaceShape.h, Inertia.h). Vectors are float[3], frames (o, s, u, f) float[12].
[StructLayout(LayoutKind.Sequential)]
public struct LeafChainParams
{
    public uint Size;
    public int Count;
    public float Spacing, Gravity, Drag, Stiffness, ParticleRadius;
    public int Iterations;
    public float ResetDistance, MaxStep;
}

[StructLayout(LayoutKind.Sequential)]
public struct LeafChainCounters { public uint Size; public int Count, NanResets, BadAnchors, TargetClamps, Snaps, EndPinned; public float Spacing; }

[StructLayout(LayoutKind.Sequential)]
public unsafe struct LeafNecklaceFrame
{
    public uint Size;
    public fixed float Origin[3];
    public fixed float S[3];
    public fixed float U[3];
    public fixed float F[3];
    public float Scale;
    public int Ok;
}

[StructLayout(LayoutKind.Sequential)]
public struct LeafNecklaceSpringCounters { public uint Size; public int Valid, SoftPushes, Resets; }

[StructLayout(LayoutKind.Sequential)]
public struct LeafInertiaCounters
{
    public uint Size;
    public int Started, SkippedBig, SkippedBad, SkippedStorm, Finished, Active, HaveLast;
    public float Biggest;
}

// ---- ABI 8: the bead strand mesh
[StructLayout(LayoutKind.Sequential)]
public unsafe struct LeafBeadsMeshIn
{
    public uint Size;
    /// <summary>LeafCore.BeadsRadiant (9 beads) or BeadsPrayer (22).</summary>
    public int Kind;
    public byte* BeadA; public nuint BeadALen;
    public byte* BeadB; public nuint BeadBLen;
    public byte* Medallion; public nuint MedLen;
    public int FirstHandle;
    public byte* SkeletonName;
    /// <summary>n (+ 1 with a medallion) bind spots, model space, xyz each.</summary>
    public float* BindXYZ;
    /// <summary>The medallion's bind rotation (w x y z); null = identity.</summary>
    public float* MedBindQ;
    public float BoundsPad;
}

[StructLayout(LayoutKind.Sequential)]
public struct LeafBeadsMeshInfo { public uint Size; public int Beads, Copies, Subs, Vertices, Triangles; }

// ---- ABI 10: the bead step (BeadStep.h)
[StructLayout(LayoutKind.Sequential)]
public struct LeafBeadsParams
{
    public uint Size;
    public float Drag, GravityScale, ThighRadius;
    public int LegCollision, GroundCollision, HullFit, BeadLayer;
    public float PrayerHold, PrayerLift, PrayerWind, PrayerGap;
    public int PrayerModel;
    public float PrayerFreq, PrayerDamp, PrayerInertia, PrayerCarry, PrayerHang, PrayerSoftMid, PrayerSwingMax;
    public int Inertia; public float InertiaTime;
}

/// <summary>One frame of one bead wearer (leaf_beads_frame); start from LeafCore.DefaultBeadsFrame() (fit -1, terrain NaN).</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct LeafBeadsFrame
{
    public uint Size;
    public float Wpm, Dt, ChainDt;
    /// <summary>LeafAction Simulate / Freeze / Hide / Reset.</summary>
    public int Action;
    /// <summary>The 16 BB_* bones' scene positions, xyz each (LeafCore.BbPelvis ...).</summary>
    public fixed float Bone[48];
    public uint HaveMask;
    public fixed float Pelvis[3];
    public fixed float Feet[3];
    /// <summary>The character node's world rotation, w x y z.</summary>
    public fixed float NodeQ[4];
    public float Gx, Gz, TerrainY;
    public int InBed;
    public int Skinned;
    public fixed float Home[72];
    public int PerBead;
    public fixed float Surf[24];
    public float BulkBody, BulkLegs, BulkBoots, BulkShirt;
    public int Pack;
    public int FitValid;
    public fixed float FitR[11];
    public fixed float FitRHalf[22];
    public fixed float FitShift[11];
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct LeafBeadsOut
{
    public uint Size;
    public int Placed, N, NBeads;
    /// <summary>As drawn, xyz each: point 0 the hang point, beads on 1..NBeads.</summary>
    public fixed float Points[192];
    public fixed float Hip[3];
    public fixed float Med[3];
    public fixed float MedX[3];
    public fixed float MedY[3];
    public fixed float MedZ[3];
    public int NumCaps, Stepped, Carried, Snapped, Cause, Fading, BlendBegan, UseSpring;
    public float RaceScale, Lift, Spacing;
    /// <summary>ABI 11: this frame hung a never-stepped chain at rest from the hip (paused / LOD-skipped / frozen before its first
    /// step): forget the wearer's motion track, as the plugin does.</summary>
    public int FirstSnap;
}

[StructLayout(LayoutKind.Sequential)]
public struct LeafBeadsCounters
{
    public uint Size;
    public int Steps, Hides;
    public int ChainSnaps, ChainNanResets, ChainBadAnchors, ChainTargetClamps;
    public int SpringResets, SpringSoftPushes;
    public int BlendStarted, BlendSkippedBig, BlendSkippedBad, BlendSkippedStorm, BlendFinished;
    public float BlendBiggest;
    public int NeckInit; public float NeckScale;
    /// <summary>ABI 11: frames the first-snap rule fired.</summary>
    public int FirstSnaps;
}

// ---- ABI 14: the hand-rigged cape (CapeStep.h)
[StructLayout(LayoutKind.Sequential)]
public struct LeafCapeParams
{
    public uint Size;
    public float CapeDrag, LiveDrag, CapeGravity, LiveWeight, CapeInertia, CapeBend, CapeShear, CapeDamp, CapeMaxTwist; public int CapeLimits;
    public float CapeFlutter, CapeFlutterHz, CapeFlutterGain;
    public float CapeFrontHold, CapeFrontLeash, CapeBackLeash, CapeHoldWind;
    public float CapeBack, CapePackBack; public int CapePack;
    public float CapeOverArmour, CapeOverMargin, CapeOverMax, CapeOverTop;
    public float CapeYoke, CapeYokeMin, CapeYokeMax;
    public float StrandGravity, StrandDamp, StrandAirDrag, StrandMass, StrandMaxBend, StrandRootBend, StrandStretch, StrandHang, StrandHold, StrandHoldBody;
}

/// <summary>ABI 19 (2026-11-28): leaf.json on one hand-rig grid (leafcore.h leaf_cape_grid_cfg): the feel (Has = LeafCore.Feel*) and the spread.</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct LeafCapeGridCfg
{
    public uint Size, Has;
    public float Stiffness, Looseness, WindDrag, MaxSwing, Gravity;
    public int Spread;
    public fixed float Dir[3];
    public float HoldSpread, FromMps, FullMps, EaseS;
}

/// <summary>ABI 21 (2026-11-29): one grid's flight poses + the cape's flight spec (leafcore.h leaf_cape_flight_cfg).</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct LeafCapeFlightCfg
{
    public uint Size;
    public int HasCruise, HasDive;
    public fixed float Cruise[3];
    public fixed float Dive[3];
    public float EaseS, HoverHz, HoverDeg, CruiseHz, CruiseDeg, FadeFromMps, FadeToMps;
}

/// <summary>ABI 23 (2026-11-30): one wearer's flight-air state, owned by the caller (leafcore.h leaf_flight_air_track).</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct LeafFlightAirTrack
{
    public uint Size;
    public int Have;
    public fixed float Last[3];
    public fixed float Vel[3];
    public fixed float Push[3];
    public float Weight;
    public int Teleports, Steps;
}

/// <summary>ABI 24 (2026-11-30): one sail's sway state, owned by the caller (leafcore.h leaf_sail_track).</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct LeafSailTrack
{
    public uint Size;
    public fixed float Phase[7];
    public float Pitch, Roll, EdgeAmp, Edge;
    public int Steps;
}

/// <summary>ABI 24: leafcore.h leaf_sail_in.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct LeafSailIn
{
    public uint Size;
    public float Air, Wind, Dt;
}

/// <summary>ABI 23: leafcore.h leaf_flight_air_in.</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct LeafFlightAirIn
{
    public uint Size;
    public fixed float P[3];
    public fixed float Fwd[3];
    public int Flying;
    public float Mps, Upm, Dt;
    public float K, CapG, EaseS;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct LeafCapeInfo
{
    public uint Size;
    public int Bones, Grids, Chains, Cells, Links;
    /// <summary>1 = BODY (cells ride body bones), 0 = LOCAL.</summary>
    public int Body;
    public fixed byte Why[160];
}

/// <summary>A capsule in SCENE space: body capsules carry their CK_* kind and bare radius; extras ignore both.</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct LeafCapeCap
{
    public fixed float A[3];
    public fixed float B[3];
    public float R;
    public int Kind;
    public float Base;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct LeafCapeIn
{
    public uint Size;
    public float Dt, Wpm;
    public fixed float Mp[3];
    /// <summary>w x y z</summary>
    public fixed float Mq[4];
    public int HaveL, HaveR, HaveTorso;
    public fixed float LUpper[3];
    public fixed float RUpper[3];
    public fixed float Pelvis[3];
    public fixed float Neck[3];
    public int PackWorn, ArmourOn;
    /// <summary>Measured coat thickness (model units), -1 = none.</summary>
    public float Coat;
    public int YokeListed;
    /// <summary>&lt; 0 = auto (0.05 BODY / 0 LOCAL).</summary>
    public float CapeHold;
    /// <summary>WORLD wind as an acceleration, no body-motion share.</summary>
    public fixed float Wind[3];
    public float CapeWind;
    public int Ground; public float GroundY;
    public int UseCaps;
    public LeafCapeCap* Caps; public int NCaps;
    /// <summary>Pack / weapon capsules (scene) added to the grids last.</summary>
    public LeafCapeCap* Extra; public int NExtra;
    /// <summary>8 floats per cape bone: mesh p3, q4 (w x y z), y scale; body bones posed now, the rest at bind.</summary>
    public float* Now; public int NNow;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct LeafCapeOut
{
    public uint Size;
    public int Lying, LyingSwitched; public float Tilt;
    public fixed float Top[3];
    /// <summary>Gear fit; Inflate &gt; 1 = scale the yoke's anchor bone (the host's part).</summary>
    public float Over, Pack, Inflate, TorsoShrink, YokeOver;
    public int Grids, Chains;
    public fixed float Hold[8];
    public fixed int SlotN[8];
}

[StructLayout(LayoutKind.Sequential)]
public struct LeafCapeCounters
{
    public uint Size;
    public int Steps;
    public int GridSubsteps, GridSnaps, GridResetsJump, GridResetsNaN, GridCapPushes, GridFrontToBack, GridTetherClamps, GridGroundHits,
               GridLiftClamps, GridFrontClamps, GridHoldSteps, GridLeashClamps, GridLegHard, GridFlutterSteps, GridWindFlutterSteps, GridBad;
    public int StrandSubsteps, StrandSnaps, StrandNanResets, StrandBadInputs, StrandStretchClamps, StrandBendClamps, StrandRootClamps,
               StrandCapPushes, StrandGroundHits, StrandHoldSteps;
    // ABI 15 (an ABI 14 leafcore refuses this size: pass LeafCore.CapeCountersSizeV14 there)
    public int PushBody, PushPack, PushWeapon, LyingSwitches, InertiaFades, Resets, RefusedNonFinite;
}

// ---- ABI 15: the cape's palette form (the auto-rig driver's shape)
[StructLayout(LayoutKind.Sequential)]
public unsafe struct LeafCapePaletteIn
{
    public uint Size;
    /// <summary>Game seconds (x the cloth speed cap); 0 = paused.</summary>
    public float Dt;
    /// <summary>The character's scene frame: scene = P + Q * (S * model). Q = w x y z.</summary>
    public fixed float P[3];
    public fixed float Q[4];
    public float S;
    /// <summary>WORLD wind push (scene units / s^2), no body-motion share.</summary>
    public fixed float Wind[3];
    public float CapeWind;
    /// <summary>&lt; 0 = auto.</summary>
    public float CapeHold;
    public int PackWorn, ArmourOn;
    /// <summary>Measured coat thickness (model units), -1 = none (the host's hull fit).</summary>
    public float Coat;
    public int YokeListed;
    public int Ground;
    /// <summary>Terrain height; NaN = the feet (P.y). The cape uses min(terrain, feet).</summary>
    public float GroundY;
    public int InBed;
    /// <summary>LegCollision.</summary>
    public int UseCaps;
    public float BulkBody, BulkLegs, BulkBoots, BulkShirt;
    public int BulkPack;
    public float ThighRadius;
    public int BeadLayer;
    public float Clock;
}

[StructLayout(LayoutKind.Sequential)]
public struct LeafCapeIni
{
    public uint Size;
    public float CapeWind, CapeHold;
    public int Inertia;
    public float InertiaTime;
    public int GroundCollision, LegCollision;
    public float ThighRadius;
    public int BeadLayer;
}

// ---- ABI 6: pack sway (PackSway.h)
[StructLayout(LayoutKind.Sequential)]
public struct LeafPackSwayParams { public uint Size; public float Hz, Damp, Gain, MaxDeg, IntoDeg, MaxBob; }

[StructLayout(LayoutKind.Sequential)]
public unsafe struct LeafPackSwayState
{
    public uint Size;
    public fixed float X[3];
    public fixed float V[3];
    /// <summary>The last tilt (degrees), from leaf_packsway_matrix.</summary>
    public float Angle;
    public int Steps, Resets, TiltCaps, IntoCaps, BobCaps;
    public float AngleMax, AngleSum;
    public int AngleN;
    public int Teleports, Have;
    public float Clock;
    public fixed float Aw[3];
}

/// <summary>The C functions. Every call is wrapped by the callers in try/catch (a missing DLL or entry point is an exception, never a crash).</summary>
public static unsafe class LeafCore
{
    const string Dll = "leafcore";

    public const uint AbiVersion = 32;   // 2: + leaf_chest_*; 3: + leaf_decide_mesh, per-body-part pushes, leaf_driver_body_cap; 4: + leaf_attach_*, leaf_lod_*; 5: + leaf_wind_*, leaf_motion_*, leaf_storm_*; 6: + leaf_packsway_*; 7: + leaf_chain_*, leaf_necklace_*, leaf_inertia_*; 8: + leaf_beads_mesh, leaf_free; 9: headwear tails (kind 2, chainHold, fullClothRow); 10: + leaf_beads_* (BeadStep.h); 11: the bead first-snap rule; 12: + leaf_driver_set_extra_caps, leaf_rig_bag_cap; 13: + leaf_pack_bag_caps, leaf_capsule_from_box (the plugin's cloth-over-packs / weapons rules, LEAF d6c2bac); 14: + leaf_cape_* (the hand-rigged cape, CapeStep.h, LEAF cb65806); 15: + the cape's palette form, the Inertia fade on the cape, cape counters by collider kind (2026-11-17); 16: stripsOnly + bodysuitStill; 17: chainFlutter; 18: forceSheet (cloak sheet mode); 19: + leaf_bodyx_build (body extras: glutes, auto-tails); 20: leaf_cape_grid_name / set_grid / spread_state (leaf.json feel + spread on hand-rig grids, 2026-11-28); 21: leaf_cape_set_grid_flight / set_flight / flight_state (flight poses, 2026-11-29); 22: LEAF_FLY_GLIDE (WASD's glider); 23: leaf_flight_air (the air of flight for any cape / cloth, 2026-11-30); 24: leaf_sail_sway (a rigid sail's light sway, 2026-11-30); 25: leaf_rig_params pinMode / wrapGrids (auto-rig v2, leaf.json "pin" / "wrap", 2026-12-01); 27: leaf_rig_params regionCount / regions (leaf.json "regions", 2026-12-19)
    public const int CapeRoleOther = 0, CapeRoleBody = 1, CapeRoleCell = 2, CapeRoleLink = 3, CapeMaxGrids = 8, CapeMaxCaps = 24, CapeCountersSizeV14 = 112;
    public const int MaxExtraCaps = 8, BoneCapPack = 0, BoneCapWeapon = 1, BoneCapClothes = 2, MaxCapeExtraCaps = 14;
    /// <summary>BeadStep.h BodyBone order (LeafBeadsFrame.Bone / HaveMask bits).</summary>
    public const int BbPelvis = 0, BbSpine1 = 1, BbSpine2 = 2, BbNeck = 3, BbLThigh = 4, BbLCalf = 5, BbLFoot = 6, BbRThigh = 7, BbRCalf = 8, BbRFoot = 9,
                     BbLUpper = 10, BbLFore = 11, BbLHand = 12, BbRUpper = 13, BbRFore = 14, BbRHand = 15, BbCount = 16;
    /// <summary>leaf_settings_from_ini's second argument (ABI 9): the garment kind; 1 = pack as before.</summary>
    public const int KindGarment = 0, KindPack = 1, KindHead = 2, KindStrips = 3;   // 3: ABI 16
    public const int BeadsRadiant = 1, BeadsPrayer = 2, BeadsRadiantN = 9, BeadsPrayerN = 22;
    public const int ChainMaxParticles = 32, ChainMaxCapsules = 24, NecklaceN = 24, InertiaMaxPoints = 64;
    public const int LodMaxChars = 64;  // LEAF_LOD_MAX_CHARS
    public const int MaxBodyCaps = 16;  // LEAF_MAX_BODY_CAPS
    public const float RigidShare = 0.85f;   // LEAF_DECIDE_RIGID_SHARE
    public const int Ok = 0, EArg = -1, EFailed = -2, ERefused = -3, EFaulted = -4, ENoMem = -5, EUnsupported = -6;
    public const int FileMesh = 0, FileSkeleton = 1, FileDrive = 2;

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern uint leaf_abi_version();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern byte* leaf_version();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern byte* leaf_last_error();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void leaf_rig_params_default(LeafRigParams* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void leaf_tuning_default(LeafTuning* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_tuning_to_array(LeafTuning* t, float* a, int cap);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int leaf_settings_from_ini(byte* iniCopyPath, int kind, int armourClass, int armourMaterial, LeafRigParams* p, LeafTuning* t, float* thigh);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern nint leaf_rig_create(LeafRigCreateInfo* info);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_rig_get_info(nint rig, LeafRigInfo* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern byte* leaf_rig_log_line(nint rig, int i);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_rig_file(nint rig, int which, byte** data, nuint* len);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_bodyx_build(LeafBodyxIn* input, LeafBodyxOut* output, LeafBodyxVw* outVw);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern byte* leaf_rig_bone_name(nint rig, int i);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void leaf_rig_destroy(nint rig);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern nint leaf_driver_create(nint rig, float thighRadius);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int leaf_driver_step(DriverHandle d, float* body, int nb, LeafStepIn* stepIn, LeafTuning* t, float* o, int nOut);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_driver_cloth_positions(DriverHandle d, float* xyz, int nc);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_driver_counters(DriverHandle d, LeafCounters* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void leaf_driver_destroy(nint d);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int leaf_driver_record_begin(nint d, int maxFrames, byte* garment, byte* who, byte* bodySkel);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_driver_record_dump(DriverHandle d, byte* path, byte* reason);

    // ---- chest spring (ABI 2, LEAF\src\ChestJiggle.h)
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void leaf_chest_params_default(LeafChestParams* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern nint leaf_chest_create();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int leaf_chest_step(ChestHandle c, LeafChestParams* p, float* pW, float* rinv, float* upL, float* inL, float dt, float* off);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void leaf_chest_reset(ChestHandle c);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_chest_get_counters(ChestHandle c, LeafChestCounters* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void leaf_chest_destroy(nint c);

    // ---- ABI 3: the mesh-only cloth decision (LEAF\src\AutoClothDecide.h) and the driver's body capsules
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int leaf_decide_mesh(byte* mesh, nuint meshLen, byte* bodySkel, nuint bodySkelLen, float* spineXZ, LeafDecideInfo* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int leaf_driver_body_cap(nint d, int i, int* boneA, int* boneB, float* radius);

    /// <summary>The plugin's rigid-accessory test and pack sway rig for a worn mesh. bodySkel (the body .skeleton's bytes) gives
    /// the pack rig its axis (Bip01 Spine2); null = dominance only. Throws nothing: on an error code, returns false with the reason.</summary>
    public static bool Decide(byte[] mesh, byte[]? bodySkel, out LeafDecideInfo info, out string error)
    {
        info = new LeafDecideInfo { Size = (uint)sizeof(LeafDecideInfo) };
        error = "";
        if (mesh is null || mesh.Length == 0) { error = "no mesh bytes"; return false; }
        int rc;
        fixed (byte* m = mesh)
        fixed (byte* sk = bodySkel)
        fixed (LeafDecideInfo* o = &info)
            rc = leaf_decide_mesh(m, (nuint)mesh.Length, bodySkel is { Length: > 0 } ? sk : null, (nuint)(bodySkel?.Length ?? 0), null, o);
        if (rc != Ok) { error = LastError(); return false; }
        return true;
    }

    // ---- ABI 4: state rules (LEAF\src\AttachState.h), one handle per character
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void leaf_attach_params_default(LeafAttachParams* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void leaf_attach_in_default(LeafAttachIn* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern nint leaf_attach_create();
    /// <summary>p null = defaults; now = seconds, monotonic. Feed every frame, also frames the character is not simulated.</summary>
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int leaf_attach_step(AttachHandle a, LeafAttachParams* p, LeafAttachIn* i, float now, LeafAttachOut* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_attach_fired(nint a, int* fired, int n);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern byte* leaf_attach_rule_name(int rule);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern byte* leaf_attach_action_name(int action);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void leaf_attach_destroy(nint a);

    // ---- ABI 4: LOD (LEAF\src\LodPolicy.h), one handle for the scene
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void leaf_lod_params_default(LeafLodParams* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern nint leaf_lod_create();
    /// <summary>tiers[i] = the LeafTier for chars[i]; more than 64 characters: the rest get None (counted in Overflow).</summary>
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int leaf_lod_decide(LodHandle l, LeafLodParams* p, LeafLodChar* chars, int n, float now, int* tiers);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int leaf_lod_budget_feed(LodHandle l, LeafLodParams* p, float leafMs, float now, float dt);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_lod_get_counters(LodHandle l, LeafLodCounters* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void leaf_lod_destroy(nint l);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_lod_should_step(int tier, uint frame, uint id);
    /// <summary>The dt to hand a reduced-rate solver (lod::RateAcc); acc is the caller's accumulator (start at 0).</summary>
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern float leaf_lod_rate_take(float* acc, int step, float dt);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern byte* leaf_lod_tier_name(int tier);

    // ---- ABI 5: wind (LEAF\src\WindModel.h) and storm boost (LEAF\src\StormBoost.h)
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void leaf_wind_state_default(LeafWindState* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void leaf_shared_wind_default(LeafSharedWind* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void leaf_motion_limits_default(LeafMotionLimits* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void leaf_motion_track_default(LeafMotionTrack* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void leaf_air_params_default(LeafAirParams* o);
    /// <summary>1 = turned, 0 = target refused (state untouched), &lt; 0 = error.</summary>
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_wind_turn_toward(LeafWindState* s, float tx, float tz, float dt, float seconds);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern float leaf_wind_gust(float t, float amount);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern float leaf_wind_wobble(float t, float maxRad);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_wind_push_dir(LeafWindState* s, float wobbleRad, float* x, float* z);
    /// <summary>1 = built, 0 = already built for this clock.</summary>
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_wind_shared_set(LeafSharedWind* w, float clock, float dirX, float dirZ, float speed, float gust);
    /// <summary>A <see cref="LeafMotion"/> (&gt;= 0) or an error code. L null = defaults.</summary>
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_motion_update(LeafMotionTrack* m, LeafMotionLimits* L, float x, float y, float z, float dt);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_motion_forget(LeafMotionTrack* m);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_wind_apparent_air(LeafSharedWind* w, LeafMotionTrack* m, LeafAirParams* p, float* ax, float* az);
    /// <summary>The push (world units / s²): m null = no wearer motion, p null = defaults.</summary>
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_wind_apparent_accel(LeafSharedWind* w, LeafMotionTrack* m, LeafAirParams* p, float* gx, float* gz);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern float leaf_wind_gain_for_legacy(float windScale, float unitsPerMetre, float worldPerModel, float airDrag);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_storm_is_storm(byte* weatherName, int* ambient);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern float leaf_storm_target(int on, byte* weatherName, float strength, float maxFactor);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern float leaf_storm_approach(float cur, float target, float dt, float tau);

    public static LeafWindState DefaultWindState() { var s = new LeafWindState { Size = (uint)sizeof(LeafWindState) }; leaf_wind_state_default(&s); return s; }
    public static LeafSharedWind DefaultSharedWind() { var w = new LeafSharedWind { Size = (uint)sizeof(LeafSharedWind) }; leaf_shared_wind_default(&w); return w; }
    public static LeafMotionLimits DefaultMotionLimits() { var l = new LeafMotionLimits { Size = (uint)sizeof(LeafMotionLimits) }; leaf_motion_limits_default(&l); return l; }
    public static LeafMotionTrack DefaultMotionTrack() { var m = new LeafMotionTrack { Size = (uint)sizeof(LeafMotionTrack) }; leaf_motion_track_default(&m); return m; }
    public static LeafAirParams DefaultAirParams() { var p = new LeafAirParams { Size = (uint)sizeof(LeafAirParams) }; leaf_air_params_default(&p); return p; }

    /// <summary>StormBoost.h IsStorm over a weather name (Meitou's weather name / id string).</summary>
    public static bool IsStorm(string? weatherName, out bool ambient)
    {
        byte[] z = Z(weatherName); int amb = 0, r;
        fixed (byte* p = z) r = leaf_storm_is_storm(p, &amb);
        ambient = amb != 0; return r == 1;
    }

    /// <summary>StormBoost.h Target: the factor to aim at (1 = no boost).</summary>
    public static float StormTarget(bool on, string? weatherName, float strength, float maxFactor)
    {
        byte[] z = Z(weatherName);
        fixed (byte* p = z) return leaf_storm_target(on ? 1 : 0, p, strength, maxFactor);
    }

    // ---- ABI 7: the bead solvers, one call per header method (ChainSim.h Chain, NecklaceShape.h, Inertia.h)
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void leaf_chain_params_default(LeafChainParams* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern nint leaf_chain_create(LeafChainParams* p);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_chain_set_anchor(nint c, float* anchor, float* restDir);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_chain_set_end_anchor(nint c, int on, float* end);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_chain_set_targets(nint c, int on, float* targets, float* normals, int count, float hold);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_chain_carry_frames(nint c, float* frame0, float* frame1, float share);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_chain_set_external_accel(nint c, float* a);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_chain_set_ground(nint c, int on, float groundY);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_chain_clear_colliders(nint c);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_chain_add_collider(nint c, float* a, float* b, float r);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_chain_set_tuning(nint c, float drag, float gravity);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_chain_set_spacing(nint c, float spacing);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_chain_snap_to_rest(nint c);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_chain_step(nint c, float dt);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_chain_limit(nint c, float* centres, float* maxDist, int count);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_chain_home(nint c, float* targets, int count, float frac);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_chain_positions(nint c, float* xyz, int count);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_chain_get_counters(nint c, LeafChainCounters* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void leaf_chain_destroy(nint c);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_necklace_tables(float* spacing, float* spineLen, float* home, float* bind, float* w);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern byte* leaf_necklace_skin_bone(int k);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_necklace_make_frame(float* spine2, float* neck, float* lUpperArm, float* rUpperArm, LeafNecklaceFrame* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_necklace_home_bare(LeafNecklaceFrame* f, int i, float* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_necklace_out(LeafNecklaceFrame* f, int i, float* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_necklace_home(LeafNecklaceFrame* f, int i, float lift, float* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern float leaf_necklace_spacing_for(float* targets);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern nint leaf_necklace_spring_create();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_necklace_spring_reset(nint s, float* targets);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_necklace_spring_carry(nint s, float* frame0, float* frame1, float share);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_necklace_spring_step(nint s, float* targets, float* normals, float dt, float freqHz, float zeta, float* ext, float maxOff, float resetDist, float* hangAccel, float softMid, float maxOffMid);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_necklace_spring_positions(nint s, float* xyz);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_necklace_spring_get_counters(nint s, LeafNecklaceSpringCounters* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void leaf_necklace_spring_destroy(nint s);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern float leaf_inertia_fall(float tau);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern nint leaf_inertia_create();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_inertia_apply(nint h, float* rel, int count, int snapped, float dt, float dur, float maxOff);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_inertia_forget(nint h);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_inertia_get_counters(nint h, LeafInertiaCounters* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void leaf_inertia_destroy(nint h);
    public static LeafChainParams DefaultChainParams() { var p = new LeafChainParams { Size = (uint)sizeof(LeafChainParams) }; leaf_chain_params_default(&p); return p; }

    // ---- ABI 8: the bead strand mesh (MeshFile.h in, MeshWriter.h out); free *outMesh with leaf_free
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int leaf_beads_mesh(LeafBeadsMeshIn* i, byte** outMesh, nuint* outLen, LeafBeadsMeshInfo* info);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void leaf_free(void* p);

    /// <summary>The strand .mesh for a bead item: bead (and every 5th: beadB) copies at the bind spots, the medallion below, each
    /// copy weighted 1.0 to firstHandle + i. Returns null with the reason on failure; never throws for bad input.</summary>
    public static byte[]? BeadsMesh(int kind, byte[] beadA, byte[]? beadB, byte[]? medallion, int firstHandle, string skeletonName,
                                    float[] bindXYZ, float[]? medBindQ, float boundsPad, out LeafBeadsMeshInfo info, out string error)
    {
        info = new LeafBeadsMeshInfo { Size = (uint)sizeof(LeafBeadsMeshInfo) };
        error = "";
        int n = kind == BeadsRadiant ? BeadsRadiantN : kind == BeadsPrayer ? BeadsPrayerN : 0;
        if (n == 0 || beadA is not { Length: > 0 } || bindXYZ is null || bindXYZ.Length < 3 * (n + (medallion is { Length: > 0 } ? 1 : 0)))
        { error = "kind, bead mesh and enough bind spots needed"; return null; }
        byte[] skel = Z(skeletonName);
        fixed (byte* a = beadA) fixed (byte* b = beadB) fixed (byte* m = medallion) fixed (byte* sk = skel)
        fixed (float* spots = bindXYZ) fixed (float* q = medBindQ)
        fixed (LeafBeadsMeshInfo* pi = &info)
        {
            var i = new LeafBeadsMeshIn
            {
                Size = (uint)sizeof(LeafBeadsMeshIn), Kind = kind, BeadA = a, BeadALen = (nuint)beadA.Length,
                BeadB = beadB is { Length: > 0 } ? b : null, BeadBLen = (nuint)(beadB?.Length ?? 0),
                Medallion = medallion is { Length: > 0 } ? m : null, MedLen = (nuint)(medallion?.Length ?? 0),
                FirstHandle = firstHandle, SkeletonName = sk, BindXYZ = spots, MedBindQ = medBindQ is { Length: >= 4 } ? q : null, BoundsPad = boundsPad,
            };
            byte* o = null; nuint len = 0;
            int rc = leaf_beads_mesh(&i, &o, &len, pi);
            if (rc != Ok || o == null) { error = LastError(); return null; }
            try { return new System.ReadOnlySpan<byte>(o, checked((int)len)).ToArray(); }
            finally { leaf_free(o); }
        }
    }

    // ---- ABI 12: extra colliders on a garment driver (packs, weapons) and a pack rig's own bag capsules
    /// <summary>Replaces the set (n 0 = none). All or nothing: any refused capsule -> EArg and the set is left empty. Not during a step.</summary>
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_driver_set_extra_caps(DriverHandle d, LeafBoneCap* caps, int n);
    /// <summary>Returns the rig's bag-capsule count; i = -1 with out null = the count only.</summary>
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_rig_bag_cap(nint rig, int i, LeafBoneCap* o);

    // ---- ABI 13: the plugin's collider rules for cloth over packs (PackBagCaps) and weapons (CapsuleFromBox)
    /// <summary>A pack mesh's bag as 0..2 LeafBoneCap (kind Pack, main bone, model bind pose); bodySkel gives Spine2's z (null = -0.8). Returns the count.</summary>
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int leaf_pack_bag_caps(byte* mesh, nuint meshLen, byte* bodySkel, nuint bodySkelLen, LeafBoneCap* o, int cap);
    /// <summary>A weapon box's capsule in the box's own frame; EFailed = the box is not believable (no collider, F85).</summary>
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int leaf_capsule_from_box(float* boxMin, float* boxMax, float* a, float* b, float* r);

    // ---- ABI 14: the hand-rigged cape (LEAF\src\CapeStep.h): one handle per worn rigged cape, one step per frame in UpdateCape's order.
    // leaf_cape_step's bones: 14 floats per cape bone, written for cells and links only: mesh p3 + q4 (w x y z), local p3 + q4.
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void leaf_cape_params_default(LeafCapeParams* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern nint leaf_cape_create(byte* skel, nuint skelLen, byte* only);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_cape_get_info(nint c, LeafCapeInfo* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern byte* leaf_cape_bone_name(nint c, int i);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_cape_bone_role(nint c, int i);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_cape_bind(nint c, int i, float* xf8);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_cape_step(nint c, LeafCapeParams* p, LeafCapeIn* i, LeafCapeOut* o, float* bones, int nBones);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_cape_grid_points(CapeHandle c, int g, float* xyz, int n);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_cape_chain_points(nint c, int h, float* xyz, int n);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_cape_get_counters(CapeHandle c, LeafCapeCounters* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void leaf_cape_destroy(nint c);
    public static LeafCapeParams DefaultCapeParams() { var p = new LeafCapeParams { Size = (uint)sizeof(LeafCapeParams) }; leaf_cape_params_default(&p); return p; }

    // ---- ABI 15: the cape's palette form. body = nb skin matrices (12 floats, Ogre rows); out = nb + nc (the body's copied, then the
    // rig's non-body bones in handle order). Inside: body bones, shoulder line, body capsules, yoke, bone extras, ground. The host: coat
    // (hull fit), terrain, wind. Inertia fade on by default (0.2 s), also for ABI 14 capes.
    // ABI 19: leaf.json feel + spread per hand-rig grid
    public const uint FeelStiff = 1, FeelLoose = 2, FeelDrag = 4, FeelSwing = 8, FeelGravity = 16;
    /// <summary>ABI 21: leafcore.h LEAF_FLY_* (the wearer's flight mode).</summary>
    public const int FlyGround = 0, FlyHover = 1, FlyCruise = 2, FlyDive = 3, FlyGlide = 4;
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern nint leaf_cape_grid_name(nint c, int g);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_cape_set_grid(nint c, int g, LeafCapeGridCfg* cfg);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_cape_spread_state(nint c, int g, float* out3);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_cape_set_grid_flight(nint c, int g, LeafCapeFlightCfg* cfg);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_cape_set_flight(CapeHandle c, int mode, float mps);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_cape_flight_state(nint c, float* out6);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_flight_air(LeafFlightAirTrack* t, LeafFlightAirIn* input, float* out3);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_sail_sway(LeafSailTrack* t, LeafSailIn* input, float* out3);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern nint leaf_cape_create_palette(byte* rigSkel, nuint rigLen, byte* bodySkel, nuint bodyLen);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_cape_palette_size(nint c, int* nb, int* nc);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_cape_palette_bone(nint c, int k);
    /// <summary>Settings.cpp on a COPY of LEAF.ini; liveliness 0..5 written into the copy first, -1 = the copy's own. Windows only.</summary>
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_cape_params_from_ini(byte* iniCopyPath, int liveliness, LeafCapeParams* p, LeafCapeIni* ini);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_cape_set_inertia(nint c, int on, float seconds);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_cape_set_extra_caps(CapeHandle c, LeafBoneCap* caps, int n);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_cape_step_palette(CapeHandle c, LeafCapeParams* p, float* body, int nb, LeafCapePaletteIn* i, float* o, int nOut, LeafCapeOut* info);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_cape_reset(nint c);

    // ---- ABI 26: Meitou-only XPBD cloth solver for hand-rigged capes (XpbdCloth.h)
    public const int SolverLegacy = 0, SolverXpbd = 1;
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void leaf_xpbd_params_default(LeafXpbdParams* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_cape_set_solver(CapeHandle c, int solver, LeafXpbdParams* xp);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_cape_get_solver(nint c);
    /// <summary>ABI 31: hero folds, 0 (off) .. 1.</summary>
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_cape_set_folds(CapeHandle c, float strength);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_cape_get_folds(CapeHandle c, int* waves, float* hem);
    public static LeafXpbdParams DefaultXpbdParams() { var p = new LeafXpbdParams { Size = (uint)sizeof(LeafXpbdParams) }; leaf_xpbd_params_default(&p); return p; }

    // ---- ABI 10: the bead step (LEAF\src\BeadStep.h), one handle per wearer per bead item, one call per frame (the plugin's UpdateRig order)
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void leaf_beads_params_default(LeafBeadsParams* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void leaf_beads_frame_default(LeafBeadsFrame* o);
    /// <summary>kind: BeadsRadiant (1) or BeadsPrayer (2).</summary>
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern nint leaf_beads_create(int kind);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_beads_step(BeadsHandle b, LeafBeadsParams* p, LeafBeadsFrame* f, LeafBeadsOut* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int leaf_beads_cap(BeadsHandle b, int i, float* a, float* bEnd, float* r, int* kind, float* baseR, float* fallback);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_beads_get_counters(BeadsHandle b, LeafBeadsCounters* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void leaf_beads_destroy(nint b);

    public static LeafBeadsParams DefaultBeadsParams() { var p = new LeafBeadsParams { Size = (uint)sizeof(LeafBeadsParams) }; leaf_beads_params_default(&p); return p; }
    public static LeafBeadsFrame DefaultBeadsFrame() { var f = new LeafBeadsFrame { Size = (uint)sizeof(LeafBeadsFrame) }; leaf_beads_frame_default(&f); return f; }

    // ---- ABI 6: pack sway (LEAF\src\PackSway.h), one handle per worn pack; the rig is LeafDecideInfo.Pack
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void leaf_packsway_params_default(LeafPackSwayParams* o);
    /// <summary>1 = a usable rig, 0 = none, &lt; 0 = error.</summary>
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_packsway_build_rig(float* pos, int count, int bone, float* spineXZ, LeafPackRig* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern nint leaf_packsway_create(LeafPackRig* rig);
    /// <summary>a = the pivot's acceleration in bind space (model units / s²).</summary>
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_packsway_step(nint s, LeafPackSwayParams* p, float* a, float dt);
    /// <summary>M = the main bone's 12-float skin matrix (bind -> model); the node's world position, rotation (w x y z), scale; game clock.</summary>
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int leaf_packsway_step_world(nint s, LeafPackSwayParams* p, float* M, float* nodeP, float* nodeQ, float nodeScale, float clock);
    /// <summary>S (12 floats, row-major 3 x 4): draw the main bone as M * S.</summary>
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_packsway_matrix(nint s, LeafPackSwayParams* p, float* S);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_packsway_reset(nint s, int forgetTrack);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int leaf_packsway_get_state(nint s, LeafPackSwayState* o);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void leaf_packsway_destroy(nint s);

    public static LeafPackSwayParams DefaultPackSwayParams() { var p = new LeafPackSwayParams { Size = (uint)sizeof(LeafPackSwayParams) }; leaf_packsway_params_default(&p); return p; }

    public static LeafAttachParams DefaultAttachParams() { var p = new LeafAttachParams { Size = (uint)sizeof(LeafAttachParams) }; leaf_attach_params_default(&p); return p; }
    /// <summary>An input with AttachState's defaults (LOD tier 4, game speed 1, torso tilt unknown); set the flags that apply.</summary>
    public static LeafAttachIn DefaultAttachIn() { var i = new LeafAttachIn { Size = (uint)sizeof(LeafAttachIn) }; leaf_attach_in_default(&i); return i; }
    public static LeafLodParams DefaultLodParams() { var p = new LeafLodParams { Size = (uint)sizeof(LeafLodParams) }; leaf_lod_params_default(&p); return p; }
    public static string RuleName(int rule) => Str(leaf_attach_rule_name(rule));
    public static string ActionName(int action) => Str(leaf_attach_action_name(action));
    public static string TierName(int tier) => Str(leaf_lod_tier_name(tier));

    public static string Str(byte* p) => p == null ? "" : Marshal.PtrToStringUTF8((nint)p) ?? "";

    public static string LastError() => Str(leaf_last_error());

    /// <summary>A NUL-terminated UTF-8 copy for a C string argument (pinned by the caller with fixed).</summary>
    public static byte[] Z(string? s) => System.Text.Encoding.UTF8.GetBytes((s ?? "") + "\0");

    public static LeafTuning DefaultTuning()
    {
        var t = new LeafTuning { Size = (uint)sizeof(LeafTuning) };
        leaf_tuning_default(&t);
        return t;
    }

    public static LeafRigParams DefaultParams()
    {
        var p = new LeafRigParams { Size = (uint)sizeof(LeafRigParams) };
        leaf_rig_params_default(&p);
        return p;
    }

    /// <summary>A driver's counters (zeros when the handle is closed or invalid). 2026-12-04: takes the SafeHandle, so the marshaller holds it
    /// alive for the call (the use-after-free TheIvoryDisaster found came from raw handles freed by the GC finalizer underneath).</summary>
    public static LeafCounters Counters(DriverHandle d)
    {
        var c = new LeafCounters { Size = (uint)sizeof(LeafCounters) };
        try { if (d.IsInvalid || d.IsClosed || leaf_driver_counters(d, &c) != Ok) c = new LeafCounters { Size = (uint)sizeof(LeafCounters) }; }
        catch (ObjectDisposedException) { c = new LeafCounters { Size = (uint)sizeof(LeafCounters) }; }
        return c;
    }
}

/// <summary>A chest spring handle (one per character).</summary>
public sealed class ChestHandle : SafeHandle
{
    public ChestHandle(nint h) : base(0, true) => SetHandle(h);
    public override bool IsInvalid => handle == 0;
    protected override bool ReleaseHandle()
    {
        try { LeafCore.leaf_chest_destroy(handle); } catch { /* never throw from the finalizer */ }
        return true;
    }
}

/// <summary>A driver handle; destroyed when its character's cloth state is collected (the renderer evicts the state).</summary>
public sealed class DriverHandle : SafeHandle
{
    public DriverHandle(nint h) : base(0, true) => SetHandle(h);
    public override bool IsInvalid => handle == 0;
    protected override bool ReleaseHandle()
    {
        try { LeafCore.leaf_driver_destroy(handle); } catch { /* never throw from the finalizer */ }
        return true;
    }
}

/// <summary>A state-rule handle (one per character, ABI 4).</summary>
public sealed class AttachHandle : SafeHandle
{
    public AttachHandle(nint h) : base(0, true) => SetHandle(h);
    public override bool IsInvalid => handle == 0;
    protected override bool ReleaseHandle()
    {
        try { LeafCore.leaf_attach_destroy(handle); } catch { /* never throw from the finalizer */ }
        return true;
    }
}

/// <summary>The scene's LOD handle (ABI 4).</summary>
public sealed class LodHandle : SafeHandle
{
    public LodHandle(nint h) : base(0, true) => SetHandle(h);
    public override bool IsInvalid => handle == 0;
    protected override bool ReleaseHandle()
    {
        try { LeafCore.leaf_lod_destroy(handle); } catch { /* never throw from the finalizer */ }
        return true;
    }
}

/// <summary>A pack sway handle (one per worn pack, ABI 6).</summary>
public sealed class PackSwayHandle : SafeHandle
{
    public PackSwayHandle(nint h) : base(0, true) => SetHandle(h);
    public override bool IsInvalid => handle == 0;
    protected override bool ReleaseHandle()
    {
        try { LeafCore.leaf_packsway_destroy(handle); } catch { /* never throw from the finalizer */ }
        return true;
    }
}

/// <summary>An ABI 7 bead solver handle.</summary>
public sealed class ChainHandle : SafeHandle
{
    public ChainHandle(nint h) : base(0, true) => SetHandle(h);
    public override bool IsInvalid => handle == 0;
    protected override bool ReleaseHandle()
    {
        try { LeafCore.leaf_chain_destroy(handle); } catch { /* never throw from the finalizer */ }
        return true;
    }
}

/// <summary>An ABI 7 bead solver handle.</summary>
public sealed class NecklaceSpringHandle : SafeHandle
{
    public NecklaceSpringHandle(nint h) : base(0, true) => SetHandle(h);
    public override bool IsInvalid => handle == 0;
    protected override bool ReleaseHandle()
    {
        try { LeafCore.leaf_necklace_spring_destroy(handle); } catch { /* never throw from the finalizer */ }
        return true;
    }
}

/// <summary>An ABI 7 bead solver handle.</summary>
public sealed class InertiaHandle : SafeHandle
{
    public InertiaHandle(nint h) : base(0, true) => SetHandle(h);
    public override bool IsInvalid => handle == 0;
    protected override bool ReleaseHandle()
    {
        try { LeafCore.leaf_inertia_destroy(handle); } catch { /* never throw from the finalizer */ }
        return true;
    }
}

/// <summary>A bead step handle (one per wearer per bead item, ABI 10).</summary>
public sealed class BeadsHandle : SafeHandle
{
    public BeadsHandle(nint h) : base(0, true) => SetHandle(h);
    public override bool IsInvalid => handle == 0;
    protected override bool ReleaseHandle()
    {
        try { LeafCore.leaf_beads_destroy(handle); } catch { /* never throw from the finalizer */ }
        return true;
    }
}

/// <summary>A hand-rigged cape handle (ABI 14).</summary>
public sealed class CapeHandle : SafeHandle
{
    public CapeHandle(nint h) : base(0, true) => SetHandle(h);
    public override bool IsInvalid => handle == 0;
    protected override bool ReleaseHandle()
    {
        try { LeafCore.leaf_cape_destroy(handle); } catch { /* never throw from the finalizer */ }
        return true;
    }
}

/// <summary>ABI 26: leaf_xpbd_params (native/leafcore.h).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct LeafXpbdParams
{
    public uint Size;
    public float StretchComp, ShearComp, BendComp, HemLoose;
    public float StrainDamp, GlobalDamp;
    public float FabricDensity, AirDensity, DragCoeff, LiftCoeff;
    public float GustAmp, GustHz, MaxAirSpeed;
    public float LinInertia, AngInertia, Centrifugal;
    public float ParticleRadius, MaxStretch, CapFriction;
    public int VirtualParticles;
    public int Substeps, Iterations, MaxSubsteps;
    public float MaxStep, ResetDistance;
}
