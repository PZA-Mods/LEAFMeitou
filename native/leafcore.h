/* leafcore.h - LEAF's engine-free cloth core behind a flat C ABI (LEAF for Meitou, workstream W1). Author: PZA. GPLv3 or later.
 *
 * What it is: the same C++ code the LEAF plugin and the LEAF Sandbox run (LEAF\src: AutoClothBones.h's Job -> Outcome path and
 * acb::Driver, RigDrive.h, AutoRig.h, ClothRecorder.h), compiled in place from LEAF\src into leafcore.dll. Nothing here is a
 * copy of that code; this header only adds handles and plain structs, so a C# mod (P/Invoke) or a C test can call it.
 *
 * Rules of the ABI:
 *  - Only fixed-size C types cross it: int32, uint32, float, char*, byte pointers + lengths, opaque handles. Every struct starts
 *    with `size` (the caller sets sizeof(struct)); a newer leafcore reads only what an older caller filled in.
 *  - Nothing throws and nothing faults across it: every entry point catches C++ exceptions and (Windows) hardware faults. A
 *    driver that faulted is marked dead and refuses further steps (LEAF_E_FAULTED); destroy it and make a new one.
 *  - Errors: functions return LEAF_OK (0) or a negative LEAF_E_* (NULL for creates); leaf_last_error() gives the reason (per
 *    thread). Read it only right after a failing call: a successful call may leave an older message there.
 *  - Threads: handles are not shared between threads at the same time. Different handles may be used from different threads
 *    at once (Meitou's Parallel.For: one driver per character). leaf_settings_from_ini is serialised internally.
 *  - Matrices: 12 floats per bone = rows 0-2 of an Ogre-style 4x4 skin matrix (row-major, translation in column 3), i.e. the
 *    offset form bind -> pose in MODEL space. System.Numerics is row-vector: transpose before and after.
 *  - Units: model units (10 = 1 m), scene frame = p + q * (s * model).
 */
#ifndef LEAFCORE_H
#define LEAFCORE_H

#include <stddef.h>

#ifdef _WIN32
#  ifdef LEAFCORE_BUILD
#    define LEAF_API __declspec(dllexport)
#  else
#    define LEAF_API __declspec(dllimport)
#  endif
#  define LEAF_CALL __cdecl
#else
#  define LEAF_API __attribute__((visibility("default")))
#  define LEAF_CALL
#endif

#ifdef __cplusplus
extern "C" {
#endif

typedef int leaf_i32;
typedef unsigned int leaf_u32;

enum
{
    LEAFCORE_ABI_VERSION = 32,     /* bumped on any change of a struct or a signature below (2: + leaf_chest_*; 3: + leaf_decide_mesh,
                                     leaf_counters' per-body-part pushes, leaf_driver_body_cap; 4: + leaf_attach_*, leaf_lod_*;
                                     5: + leaf_wind_*, leaf_motion_*, leaf_storm_*; 6: + leaf_packsway_*; 7: + leaf_chain_*,
                                     leaf_necklace_*, leaf_inertia_* (the bead solvers); 8: + leaf_beads_mesh, leaf_free;
                                     9: headwear tails - leaf_rig_params.headTails + fullClothRow, leaf_tuning.chainHold, kind 2 in
                                     leaf_settings_from_ini; 10: + leaf_beads_* (BeadStep.h, LEAF e3cc193);
                                     11: the first-snap rule (BeadStep.h NeedsFirstSnap, LEAF f46fe71);
                                     16: strips-only armour - kind 3 in leaf_settings_from_ini, leaf_rig_params.stripsOnly + bodysuitStill (LEAF 2026-11-21);
                                     17: the strip flutter - leaf_tuning.chainFlutter (LEAF 2026-11-22);
                                     19: + leaf_bodyx_build (body extras: the glute region + blend, auto-tails; LEAF GluteRig.h be41856);
                                     12: + leaf_driver_set_extra_caps, leaf_rig_bag_cap, extra-collider counters (LEAF 4a9f10d);
                                     13: + leaf_pack_bag_caps, leaf_capsule_from_box (the plugin's cloth-over-packs / weapons rules, LEAF d6c2bac);
                                     14: + leaf_cape_* (the hand-rigged cape, CapeStep.h, LEAF cb65806);
                                     15: + the cape's palette form (leaf_cape_create_palette, leaf_cape_step_palette, ...), the
                                     plugin's Inertia fade on the cape's grids (on by default: leaf_cape_set_inertia), cape counters
                                     by collider kind (ABI 14 counter size kept);
                                     2026-11-16/17).
                                     20: + leaf_cape_grid_name, leaf_cape_set_grid, leaf_cape_spread_state: leaf.json feel per grid and the
                                     spread on a hand-rig cape (CapeStep.h ApplyFeel / SpreadUpdate, CapeRig.h MakeSpread; 2026-11-28);
                                     21: + leaf_cape_set_grid_flight, leaf_cape_set_flight, leaf_cape_flight_state: a spreading grid's
                                     flight poses (hover with a beat, cruise, dive) driven by the wearer's flight mode (CapeRig.h
                                     FlightSpread, CapeStep.h FlightUpdate; 2026-11-29);
                                     22: + LEAF_FLY_GLIDE for leaf_cape_set_flight (WASD's glider: the cruise pose, no beat);
                                     23: + leaf_flight_air: the air of flight as a wind push for any cape / cloth (CapeStep.h
                                     FlightAirPush; 2026-11-30);
                                     24: + leaf_sail_sway: a light sway for a rigid sail / canopy (CapeStep.h SailSwayStep; 2026-11-30);
                                     25: leaf_rig_params + pinMode, wrapGrids (auto-rig v2: leaf.json "pin" / "wrap"; 2026-12-01);
                                     26: Meitou-only XPBD cloth solver for hand-rigged capes: LEAF_SOLVER_LEGACY / LEAF_SOLVER_XPBD,
                                     leaf_xpbd_params, leaf_xpbd_params_default, leaf_cape_set_solver, leaf_cape_get_solver (2026-12-01);
                                     27: leaf_rig_params + regionCount, regions[LEAF_MAX_REGIONS] (leaf.json "regions": explicit pendulums / sheets; 2026-12-19);
                                     28: leaf_tuning.backstop (the coat's floor, LEAF 2026-12-21);
                                     29: leaf_rig_params.drape (leaf.json "drape": a drape recipe, AutoRig.h ApplyDrapeRecipe; 0 = none, 2026-12-24);
                                     30: leaf_tuning.cellCollide, armFat (the "cape" recipe meets the arms, 2026-12-24); leaf_rig_params.drape 4 = skirt;
                                     31: leaf_cape_set_folds, leaf_cape_get_folds (hero folds on a cape's back, 2026-12-26);
                                     Every ABI is a superset of the one before: a caller built for ABI k works with any leafcore whose
                                     leaf_abi_version() >= k. */
    LEAF_MAX_BODY_CAPS = 16,      /* = acb::MAX_BODY_CAPS (checked at compile time in leafcore.cpp) */
    LEAF_MAX_REGIONS = 8,         /* = autorig::MAX_REGIONS */
    LEAF_REGION_PENDULUM = 1,     /* = autorig::REGION_PENDULUM */
    LEAF_REGION_SHEET = 2,        /* = autorig::REGION_SHEET */

    LEAF_OK = 0,
    LEAF_E_ARG = -1,              /* a NULL / bad size / bad count */
    LEAF_E_FAILED = -2,           /* the operation ran and said no (rig job failed, file unreadable, ...): see leaf_last_error */
    LEAF_E_REFUSED = -3,          /* driver step refused its input (bone count, non-finite body matrix): nothing written */
    LEAF_E_FAULTED = -4,          /* a C++ exception or a hardware fault inside the core; the handle is dead */
    LEAF_E_NOMEM = -5,
    LEAF_E_UNSUPPORTED = -6,      /* not on this platform / build */

    LEAF_RIG_FILE_MESH = 0,       /* the rigged .mesh (body bones + cloth bones), as the plugin draws it */
    LEAF_RIG_FILE_SKELETON = 1,   /* the extended .skeleton: the body's bones, then one per cloth bone */
    LEAF_RIG_FILE_DRIVE = 2       /* the drive data text (RigDrive.h), what leaf_rig_create_from_drive reads */
};

typedef struct leaf_rig leaf_rig;         /* a rig: validated drive data + the body skeleton's bind pose (immutable after create) */
typedef struct leaf_driver leaf_driver;   /* one garment copy's cloth state (one per wearer) + its optional recorder */

typedef struct leaf_rig_region
{
    leaf_i32 type;                /* LEAF_REGION_PENDULUM (1) or LEAF_REGION_SHEET (2) */
    float lo[3], hi[3];           /* bind-space AABB */
} leaf_rig_region;

/* ---- the rig generator's settings (autorig::Params + LooseParams; defaults = autorig's own) */
typedef struct leaf_rig_params
{
    leaf_u32 size;
    float cell, minLoose, spanMaxDeg, gapDeg, minWeight;
    leaf_i32 maxRows, maxCols, maxGrids, maxChains, maxChainLinks, boneLimit, maxWeights, minGridVerts, maxTries;
    /* loose */
    float gap, fromY, legRadius, legMargin, sheetBelow;
    leaf_i32 dangle, bodyDist, legwearStrips, packStraps;
    /* ---- ABI 9 (a caller that sets size = LEAF_RIG_PARAMS_SIZE_V8 gets / gives only the fields above; headTails is then 0) */
    leaf_i32 headTails;           /* LooseParams::headTails: headwear mode, only the item's tails become chains (HeadTails.h) */
    float fullClothRow;           /* Params::fullClothRow: grid rows from this one down are cloth only (the hems; 0 = off). JobParams
                                     sets it (AUTORIG_FULL_CLOTH_ROW, LEAF 2026-11-15); ABI 1..8 never carried it, so their rigs differ
                                     from the plugin's (and so does the rig stem) */
    /* ---- ABI 16 (size = LEAF_RIG_PARAMS_SIZE_V15: the fields above only; stripsOnly is then 0, bodysuitStill 1) */
    leaf_i32 stripsOnly;          /* LooseParams::stripsOnly: armour the class rule keeps still, only its dangler strips become chains */
    leaf_i32 bodysuitStill;       /* LooseParams::bodysuitStill: a head-to-feet bodysuit is fitted, only its strips move (default 1) */
    /* ---- ABI 18 (size = LEAF_RIG_PARAMS_SIZE_V17: the fields above only; forceSheet is then 0) */
    leaf_i32 forceSheet;          /* LooseParams::forceSheet: leaf.json "cloak": true whole-garment draped cloak sheet (default 0) */
    /* ---- ABI 25 (size = LEAF_RIG_PARAMS_SIZE_V24: the fields above only; pinMode and wrapGrids are then 0) */
    leaf_i32 pinMode;             /* LooseParams::pinMode: 0 legacy, 1 auto, 2 top, 3 rigid (leaf.json "pin") */
    leaf_i32 wrapGrids;           /* Params::wrapGrids: 1 = seamless 360-deg wrapped grid (leaf.json "wrap": true) */
    /* ---- ABI 27 (size = LEAF_RIG_PARAMS_SIZE_V26: the fields above only; regionCount is then 0) */
    leaf_i32 regionCount;         /* 0..LEAF_MAX_REGIONS */
    leaf_rig_region regions[LEAF_MAX_REGIONS];
    /* ---- ABI 29 (size = LEAF_RIG_PARAMS_SIZE_V28: the fields above only; drape is then 0) */
    leaf_i32 drape;               /* autorig::DrapeRecipe: 0 none (the rig and its cache key as before), 1 straw, 2 cape, 3 overlay, 4 skirt (ABI 30) */
} leaf_rig_params;
#define LEAF_RIG_PARAMS_SIZE_V8 ((leaf_u32)offsetof(leaf_rig_params, headTails))   /* sizeof(leaf_rig_params) in ABI 1..8 */
#define LEAF_RIG_PARAMS_SIZE_V15 ((leaf_u32)offsetof(leaf_rig_params, stripsOnly))  /* sizeof(leaf_rig_params) in ABI 9..15 */
#define LEAF_RIG_PARAMS_SIZE_V17 ((leaf_u32)offsetof(leaf_rig_params, forceSheet))  /* sizeof(leaf_rig_params) in ABI 16..17 */
#define LEAF_RIG_PARAMS_SIZE_V24 ((leaf_u32)offsetof(leaf_rig_params, pinMode))     /* sizeof(leaf_rig_params) in ABI 18..24 */
#define LEAF_RIG_PARAMS_SIZE_V26 ((leaf_u32)offsetof(leaf_rig_params, regionCount)) /* sizeof(leaf_rig_params) in ABI 25..26 */
#define LEAF_RIG_PARAMS_SIZE_V28 ((leaf_u32)offsetof(leaf_rig_params, drape))       /* sizeof(leaf_rig_params) in ABI 27..28 */

/* ---- the driver's feel (acb::Tuning), model units */
typedef struct leaf_tuning
{
    leaf_u32 size;
    float gravity, drag, bend, inertia, shear, damp, hold, maxTwist;
    leaf_i32 holdMode;
    float relDrag, airDrag, flutter, flutterHz, flutterGain, pushSoak, liftMargin, windFacing, maxLiftDeg;
    leaf_i32 bagColliders;
    leaf_u32 skipCapMask;
    float seamSlack, particleRadius, maxStretch, resetDistance, chainDrag, chainRadius, chainMaxDeg;
    leaf_i32 colliders, ground;
    /* ---- ABI 9 (size = LEAF_TUNING_SIZE_V8: the fields above only; chainHold is then 0) */
    float chainHold;              /* strips only: pull toward the rest place, per second (0 = off; headwear tails 4) */
    /* ---- ABI 17 (size = LEAF_TUNING_SIZE_V16: the fields above only; chainFlutter is then 0) */
    float chainFlutter;           /* strips only: a gusting push across the apparent wind, x airspeed squared (LEAF.ini StripFlutter; 0 = off) */
    /* ---- ABI 28 (size = LEAF_TUNING_SIZE_V27: the fields above only; backstop is then off) */
    float backstop;               /* grids only: a coat stays this far outside its own skinned surface, model units (< 0 = off; garments 0.3) */
    /* ---- ABI 30 (size = LEAF_TUNING_SIZE_V29: the fields above only; both are then off) */
    leaf_i32 cellCollide;         /* 1 = the cloth between the bones meets the body capsules too */
    float armFat;                 /* the arm capsules are at least this thick, model units (0 = the bare arm) */
} leaf_tuning;
#define LEAF_TUNING_SIZE_V8 ((leaf_u32)offsetof(leaf_tuning, chainHold))   /* sizeof(leaf_tuning) in ABI 1..8 */
#define LEAF_TUNING_SIZE_V16 ((leaf_u32)offsetof(leaf_tuning, chainFlutter))   /* sizeof(leaf_tuning) in ABI 9..16 */
#define LEAF_TUNING_SIZE_V27 ((leaf_u32)offsetof(leaf_tuning, backstop))       /* sizeof(leaf_tuning) in ABI 17..27 */
#define LEAF_TUNING_SIZE_V29 ((leaf_u32)offsetof(leaf_tuning, cellCollide))    /* sizeof(leaf_tuning) in ABI 28..29 */

/* ---- what a rig job needs: the files as bytes (nothing is read from disk unless cacheDir is set) */
typedef struct leaf_rig_create_info
{
    leaf_u32 size;
    const char* garmentFile;      /* the worn mesh's resource name, e.g. "Drifter_Coat.mesh" (part of the cache key) */
    const unsigned char* mesh; size_t meshLen;                 /* the worn .mesh bytes (required) */
    const char* garmentSkelName;                               /* the skeleton the worn mesh links (NULL = the one in the mesh) */
    const unsigned char* garmentSkel; size_t garmentSkelLen;   /* optional: that skeleton's bytes, when it is not the body's */
    const char* bodySkelName;     /* e.g. "male_skeleton.skeleton" (required) */
    const unsigned char* bodySkel; size_t bodySkelLen;         /* required */
    const unsigned char* bodyMesh; size_t bodyMeshLen;         /* optional; the game passes none (looseness from the capsules) */
    const leaf_rig_params* params;                             /* NULL = defaults */
    const char* cacheDir;         /* NULL or "" = in memory only; else the plugin's on-disk cache folder (UTF-8 / ANSI path) */
    unsigned long long cacheCap;  /* bytes; 0 = 64 MB */
} leaf_rig_create_info;

typedef struct leaf_rig_info
{
    leaf_u32 size;
    leaf_i32 state;               /* 1 ready, 0 nothing to rig (the garment keeps its weights), -1 failed */
    leaf_i32 bodyBones, clothBones, grids, chains, fromCache, remapped, droppedWeights, logLines;
    float hangLen;                /* the rig's longest grid column at rest (the .lrec header's guard yardstick) */
    double msParse, msGen, msWrite, msTotal;
    char stem[96];                /* rig cache stem, e.g. "DrifterCoat-787b_ecc0653c44fd52f2" (the .lrec header's rigStem) */
    char why[160];                /* for state 0 / -1 */
} leaf_rig_info;

/* ---- one step's inputs besides the matrices */
typedef struct leaf_step_in
{
    leaf_u32 size;
    float dt;                     /* seconds; 0 (or less) = paused: the cloth holds its shape relative to the body */
    float p[3], q[4], s;          /* the copy's scene frame: position, rotation (w x y z), uniform scale */
    float wind[3];                /* wind push (scene units / s^2) */
    float clock;                  /* game clock (s), for the recorder only */
    leaf_u32 flags;               /* bit 0: pack sway already applied to the body matrices (recorder only) */
} leaf_step_in;

/* ---- the driver's counters (cumulative since leaf_driver_create; acb::Counters) */
typedef struct leaf_counters
{
    leaf_u32 size;
    leaf_i32 frames, steps, paused, nonFinite, restFallback, gridsRefused, chainsRefused;
    leaf_i32 resetsJump, resetsNaN, capPushes, holdSteps, groundHits, tetherClamps, badBody, chainCaps;
    leaf_i32 dragFrameSteps, flutterSteps, windFlutterSteps, liftClamps, liftCapHolds, bagInside, seamPairs, seamPulls;
    float seamStretchMax, swingMax;
    double msSum, msMax;
    leaf_i32 faults;              /* faults caught at the boundary (the driver is dead when > 0) */
    leaf_i32 recordedFrames;      /* frames in the recorder's ring now */
    /* ---- ABI 3 (a caller that sets size = LEAF_COUNTERS_SIZE_V2 gets only the fields above) */
    leaf_i32 fixedSteps, fixedSlices, fixedHeld;   /* fixed 1/120 s stepping: frames that stepped / slices run / frames between slices */
    leaf_i32 numCaps;             /* body capsules this driver collides with (MakeBodyCaps; leaf_driver_body_cap names them) */
    leaf_i32 pushByCap[LEAF_MAX_BODY_CAPS];   /* capsule pushes per body capsule, MakeBodyCaps order (the plugin's "pushes by body part"
                                                 line: chest, neck, hips, belly, L/R thigh, L/R calf, L/R upper arm, L/R forearm when the
                                                 race has every bone; a missing capsule shifts the rest). Cumulative, like the others. */
    /* ---- ABI 12 (size = LEAF_COUNTERS_SIZE_V11: the fields above only) - the extra colliders (leaf_driver_set_extra_caps) */
    leaf_i32 extraCaps;           /* extra capsules set now */
    leaf_i32 pushByExtra[8];      /* grid capsule pushes per extra capsule, in the order they were set (acb::Counters::pushByExtra) */
    leaf_i32 pushByPack, pushByWeapon;   /* the same summed by the caller's kind (LEAF_BONE_CAP_PACK / _WEAPON) */
    leaf_i32 extraInside;         /* chain link-frames still inside an extra capsule after a step (should stay ~0) */
} leaf_counters;
#define LEAF_COUNTERS_SIZE_V2 ((leaf_u32)offsetof(leaf_counters, fixedSteps))   /* sizeof(leaf_counters) in ABI 1 / 2 */
#define LEAF_COUNTERS_SIZE_V11 ((leaf_u32)offsetof(leaf_counters, extraCaps))   /* sizeof(leaf_counters) in ABI 3 .. 11 */

/* ---- version, errors */
LEAF_API leaf_u32    LEAF_CALL leaf_abi_version(void);
/* "leafcore 0.1.0 abi 1; LEAF src <rev> (headers <hash>); autorig v<n>; <compiler> <flags>; built <date>": the parity stamp */
LEAF_API const char* LEAF_CALL leaf_version(void);
LEAF_API const char* LEAF_CALL leaf_last_error(void);

/* ---- defaults, settings */
LEAF_API void     LEAF_CALL leaf_rig_params_default(leaf_rig_params* out);
LEAF_API void     LEAF_CALL leaf_tuning_default(leaf_tuning* out);
/* the .lrec header's tuning floats (ClothRecorder TuningToArray order) -> tuning; n < 24 fails */
LEAF_API leaf_i32 LEAF_CALL leaf_tuning_from_array(const float* a, leaf_i32 n, leaf_tuning* out);
LEAF_API leaf_i32 LEAF_CALL leaf_tuning_to_array(const leaf_tuning* t, float* a, leaf_i32 cap);   /* returns the count */
/* The plugin's own reading of LEAF.ini (Settings.cpp + AutoClothGame.h JobParams / GameTuning). Windows only. LoadSettings may
 * write migrated keys into the file: pass a COPY, never an installed LEAF.ini. armourClass / armourMaterial -1 = unknown.
 * pack is the garment KIND (acb::KIND_*, ABI 9): 0 garment, 1 pack (strap tassels), 2 head (headwear tails: JobParams sets
 * headTails, GameTuning gives the head-tail cap and chainHold), 3 strips (ABI 16: armour the class rule keeps still, JobParams sets
 * stripsOnly, GameTuning gives the medium feel); any other non-zero value = pack, as in ABI 1..8.
 * Any out pointer may be NULL. */
LEAF_API leaf_i32 LEAF_CALL leaf_settings_from_ini(const char* iniCopyPath, leaf_i32 pack, leaf_i32 armourClass, leaf_i32 armourMaterial,
                                                   leaf_rig_params* params, leaf_tuning* tuning, float* thighRadius);

/* ---- rigs */
/* Runs the plugin's first-wear job (acb::RunJob: parse -> generate -> write -> cache -> drive data read back). Returns a handle
 * for state 1 and state 0 (check leaf_rig_get_info); NULL on failure (state -1: leaf_last_error has the reason). */
LEAF_API leaf_rig* LEAF_CALL leaf_rig_create(const leaf_rig_create_info* info);
/* A rig from drive data the plugin already wrote (<cache>\<stem>.drive.leafrig.txt) + the body skeleton's bytes: no generation. */
LEAF_API leaf_rig* LEAF_CALL leaf_rig_create_from_drive(const unsigned char* drive, size_t driveLen, const unsigned char* bodySkel, size_t bodySkelLen, const char* stem);
LEAF_API leaf_i32  LEAF_CALL leaf_rig_get_info(const leaf_rig* rig, leaf_rig_info* out);
/* the job's log lines (every rule that fired), 0 .. logLines-1; NULL past the end. Valid while the rig lives. */
LEAF_API const char* LEAF_CALL leaf_rig_log_line(const leaf_rig* rig, leaf_i32 i);
/* the rig's files (LEAF_RIG_FILE_*): *data valid while the rig lives. Rigs from leaf_rig_create_from_drive have only DRIVE. */
LEAF_API leaf_i32  LEAF_CALL leaf_rig_file(const leaf_rig* rig, leaf_i32 which, const unsigned char** data, size_t* len);
/* bone names of the extended skeleton, body bones first (0 .. bodyBones + clothBones - 1); NULL out of range */
LEAF_API const char* LEAF_CALL leaf_rig_bone_name(const leaf_rig* rig, leaf_i32 i);
LEAF_API void      LEAF_CALL leaf_rig_destroy(leaf_rig* rig);

/* ---- drivers */
/* thighRadius: LEAF.ini LegThickness (the plugin's S.thighRadius); <= 0 = 0.62. The driver keeps its own copy of the rig. */
LEAF_API leaf_driver* LEAF_CALL leaf_driver_create(const leaf_rig* rig, float thighRadius);
/* body: nb x 12 floats (skin matrices); out: nOut = nb + nc matrices x 12 floats (the body's copied, then the cloth bones).
 * Returns LEAF_OK, LEAF_E_REFUSED (bad input: out untouched, counted in badBody) or LEAF_E_FAULTED. */
LEAF_API leaf_i32 LEAF_CALL leaf_driver_step(leaf_driver* d, const float* body, leaf_i32 nb, const leaf_step_in* in, const leaf_tuning* t, float* out, leaf_i32 nOut);
/* the cloth bones' positions after the last step, model space (nc x 3 floats): what the .lrec records */
LEAF_API leaf_i32 LEAF_CALL leaf_driver_cloth_positions(const leaf_driver* d, float* xyz, leaf_i32 nc);
/* out->size = sizeof(leaf_counters) (ABI 3) or LEAF_COUNTERS_SIZE_V2 (ABI 1 / 2 callers): only that many bytes are written. */
LEAF_API leaf_i32 LEAF_CALL leaf_driver_counters(const leaf_driver* d, leaf_counters* out);
/* ABI 3: body capsule i (0 .. numCaps-1) of this driver: its two body bones (indices into leaf_rig_bone_name) and radius (model
 * units). Any out pointer may be NULL. LEAF_E_ARG when i is out of range. */
LEAF_API leaf_i32 LEAF_CALL leaf_driver_body_cap(const leaf_driver* d, leaf_i32 i, leaf_i32* boneA, leaf_i32* boneB, float* radius);

/* ---- extra colliders (ABI 12; LEAF\src\AutoClothBones.h acb::ExtraCap / Driver::SetExtraCaps, LEAF 4a9f10d): capsules carried by one
 * body bone each - a worn pack, a back or hip weapon - that the garment's cloth rides over. They pose by their bone every step, after the
 * body capsules, on grids AND chains, and follow the tuning's colliders switch. None set = the driver exactly as before. */
enum { LEAF_MAX_EXTRA_CAPS = 8, LEAF_BONE_CAP_PACK = 0, LEAF_BONE_CAP_WEAPON = 1,
       LEAF_BONE_CAP_CLOTHES = 2 /* capes only (ABI 32): what is worn under a back cape, XPBD solver */, LEAF_CAPE_MAX_EXTRA_CAPS = 14 };
typedef struct leaf_bone_cap
{
    leaf_u32 size;
    leaf_i32 bone;                /* body bone handle, 0 .. bodyBones-1 (the rig's body skeleton) */
    float a[3], b[3];             /* ends in the MODEL BIND pose, posed each step by that bone's skin matrix (as autorig::BagCap) */
    float r;                      /* model units, (0, 100) */
    leaf_i32 kind;                /* LEAF_BONE_CAP_PACK / _WEAPON: which counter its pushes add to */
} leaf_bone_cap;
/* Replaces the driver's set (n 0 / caps NULL = none). All or nothing: more than 8, a wrong size field, a bone out of range, a
 * non-finite end or r outside (0, 100) -> LEAF_E_ARG and the set is left EMPTY (so the counters' slots always match the caller's
 * order and kinds). Not thread-safe against a step on the same driver. They apply from the next step. */
LEAF_API leaf_i32 LEAF_CALL leaf_driver_set_extra_caps(leaf_driver* d, const leaf_bone_cap* caps, leaf_i32 n);
/* A pack-mode rig's own bag capsules (autorig::BagCap in the drive data), as leaf_bone_cap (kind PACK). Returns the count (>= 0);
 * i = -1 with out NULL asks for the count only; i out of range -> LEAF_E_ARG. */
LEAF_API leaf_i32 LEAF_CALL leaf_rig_bag_cap(const leaf_rig* rig, leaf_i32 i, leaf_bone_cap* out);

/* ---- the plugin's collider rules for cloth over packs and weapons (ABI 13; LEAF d6c2bac, ClothOverPacks / ClothOverWeapons) */
/* A worn pack's bag as 1-2 capsules for the OTHER cloth (AutoClothDecide.h PackBagCaps over DominanceOf's main bone): the mesh is
 * parsed here; bodySkel (the body .skeleton) gives Bip01 Spine2's bind z (NULL or no Spine2 = -0.8, the plugin's fallback). The
 * capsules are on the main bone, in the model bind pose, kind PACK. Whether the item IS a pack (rigid, backpack slot / name) is the
 * caller's decision (leaf_decide_mesh), as in the plugin. Returns the count 0..2 (fills up to cap); LEAF_E_ARG / LEAF_E_FAILED
 * (mesh or skeleton unreadable). */
LEAF_API leaf_i32 LEAF_CALL leaf_pack_bag_caps(const unsigned char* mesh, size_t meshLen, const unsigned char* bodySkel, size_t bodySkelLen,
                                               leaf_bone_cap* out, leaf_i32 cap);
/* A weapon's capsule from its mesh bounds (CapeMath.h BoxSane + CapsuleFromBox): along the box's longest side through its centre,
 * half that side each way, radius half the middle side clamped to [0.4, 2.0] model units, IN THE BOX'S OWN FRAME (transform a / b
 * yourself). LEAF_OK, or LEAF_E_FAILED when the box is not believable (F85: then no collider, as the plugin does). */
LEAF_API leaf_i32 LEAF_CALL leaf_capsule_from_box(const float* boxMin, const float* boxMax, float* a, float* b, float* r);
LEAF_API void     LEAF_CALL leaf_driver_destroy(leaf_driver* d);

/* ---- the flight recorder (.lrec, LEAF\src\ClothRecorder.h, version 1) */
/* Start recording every step into a ring of maxFrames frames (oldest overwritten). garment / who / bodySkel go into the
 * header (NULL = ""). Calling it again restarts the ring. fromAttach in the dump = 1 only if the ring began before the
 * driver's first step and never wrapped. */
LEAF_API leaf_i32 LEAF_CALL leaf_driver_record_begin(leaf_driver* d, leaf_i32 maxFrames, const char* garment, const char* who, const char* bodySkel);
LEAF_API leaf_i32 LEAF_CALL leaf_driver_record_end(leaf_driver* d);
/* Write the ring (oldest first) as a .lrec. Synchronous file I/O: call it off the render thread. The tuning in the header is
 * the last step's. */
LEAF_API leaf_i32 LEAF_CALL leaf_driver_record_dump(leaf_driver* d, const char* path, const char* reason);

/* ---- the chest spring (LEAF\src\ChestJiggle.h, ABI 2): a damped spring on the female skeleton's "L Boob" / "R Boob" bones.
 * One leaf_chest per character (both sides, its counters). Inputs per frame: each bone's rest point B in world (or any fixed
 * scene) space, Spine2's world -> local rotation (row-major 3x3), Spine2-local up and into-the-ribcage axes, the game dt
 * (0 = paused: offsets 0). Output: each side's capped offset in Spine2's local space (model units), to add to the bone's place.
 * Fixed 1/120 s slices inside (the header's own); handles are not shared between threads at the same time. */
typedef struct leaf_chest leaf_chest;

typedef struct leaf_chest_params
{
    leaf_u32 size;
    float hz, damp, gain, maxUp, maxSide, maxIn, sideGain, inGain;   /* leaf::chest::Params */
} leaf_chest_params;

typedef struct leaf_chest_counters
{
    leaf_u32 size;
    leaf_i32 steps, resets, upCaps, sideCaps, inCaps;
    float offMax, offSum; leaf_i32 offN;
} leaf_chest_counters;

LEAF_API void        LEAF_CALL leaf_chest_params_default(leaf_chest_params* out);
LEAF_API leaf_chest* LEAF_CALL leaf_chest_create(void);
/* pW: 6 floats (left B, right B); Rinv: 9; upL, inL: 3 each; off: 6 floats out (left, right). LEAF_OK or LEAF_E_ARG / LEAF_E_FAULTED. */
LEAF_API leaf_i32    LEAF_CALL leaf_chest_step(leaf_chest* c, const leaf_chest_params* p, const float* pW, const float* Rinv,
                                               const float* upL, const float* inL, float dt, float* off);
LEAF_API void        LEAF_CALL leaf_chest_reset(leaf_chest* c);
LEAF_API leaf_i32    LEAF_CALL leaf_chest_get_counters(const leaf_chest* c, leaf_chest_counters* out);
LEAF_API void        LEAF_CALL leaf_chest_destroy(leaf_chest* c);

/* ---- the mesh-only cloth decision (LEAF\src\AutoClothDecide.h, ABI 3): DominanceOf + PackRigOf, the code ChainRig's
 * AnalyseCloth and the LEAF Sandbox's game mode run. Rigid accessory = bonesUsed <= 2 or topShare >= LEAF_DECIDE_RIGID_SHARE. */
#define LEAF_DECIDE_RIGID_SHARE 0.85f   /* = leaf::decide::RIGID_SHARE (checked in leafcore.cpp) */

typedef struct leaf_pack_rig       /* leaf::pack::Rig (PackSway.h), bind space, model units; the input of the pack sway (slice 4) */
{
    leaf_u32 size;
    float P[3];                   /* pivot: the top of the pack (mean of its highest 15% of vertices) */
    float C[3];                   /* centre of the main bone's vertices */
    float out[3];                 /* horizontal unit direction from the body's axis to the pack */
    leaf_i32 bone;                /* the main bone (the mesh's bone index = the skeleton handle) */
    leaf_i32 ok;                  /* 1 = a usable rig */
} leaf_pack_rig;

typedef struct leaf_decide_info
{
    leaf_u32 size;
    leaf_i32 rigid;               /* 1 = a rigid accessory (not cloth): bonesUsed <= 2 or topShare >= 0.85 */
    leaf_i32 bonesUsed;           /* bones with a weight > 0.05 on any vertex */
    leaf_i32 topBone;             /* the bone most vertices follow most (-1 none) */
    float topShare;               /* its share of the weighted vertices (1 when none are weighted) */
    leaf_i32 subs, vertices;      /* the mesh's vertex blocks and their vertices (what was read) */
    /* pack sway rig: PackRigOf(mesh, topBone, spineXZ), filled only when the caller gave the body's axis (spineXZ or the body
     * skeleton) and topBone >= 0; whatever rigid says (the plugin asks only for rigid packs: the caller decides) */
    leaf_i32 packTried;           /* 1 = PackRigOf ran */
    leaf_i32 packVerts;           /* vertices that follow topBone (PackRigOf's count) */
    float spineXZ[2];             /* the axis used: Bip01 Spine2's bind position (x, z) */
    leaf_pack_rig pack;
} leaf_decide_info;

/* mesh: the worn .mesh bytes (required). spineXZ: the body's vertical axis (Bip01 Spine2 bind x, z) or NULL; when NULL and
 * bodySkel is given, Spine2's bind position is read from that .skeleton (the plugin's source); both NULL = no pack rig.
 * LEAF_OK, LEAF_E_ARG, LEAF_E_FAILED (mesh or skeleton unreadable, or no Bip01 Spine2) - out is then zeroed but for size. */
LEAF_API leaf_i32 LEAF_CALL leaf_decide_mesh(const unsigned char* mesh, size_t meshLen, const unsigned char* bodySkel, size_t bodySkelLen,
                                             const float* spineXZ, leaf_decide_info* out);

/* ---- per-character state rules (LEAF\src\AttachState.h, ABI 4): simulate, freeze, hide, reset or destroy this frame.
 * One leaf_attach per character; feed it every frame (also frames it is not simulated: the rules keep time). Booleans are 0 / 1. */
typedef struct leaf_attach leaf_attach;
enum
{
    LEAF_ACT_SIMULATE = 0, LEAF_ACT_FREEZE, LEAF_ACT_HIDE, LEAF_ACT_RESET, LEAF_ACT_DESTROY,
    /* rules (attach::Rule): which rule decided; the fired counters are indexed by them */
    LEAF_RULE_NONE = 0, LEAF_RULE_LOADING, LEAF_RULE_DEACTIVATED, LEAF_RULE_LOD_NONE, LEAF_RULE_LOD_FROZEN, LEAF_RULE_PAUSED, LEAF_RULE_STORM,
    LEAF_RULE_TELEPORT, LEAF_RULE_OUTFIT, LEAF_RULE_RESUME, LEAF_RULE_DEAD, LEAF_RULE_DOWN, LEAF_RULE_RAGDOLL, LEAF_RULE_CARRIED, LEAF_RULE_CARRYING,
    LEAF_RULE_BED, LEAF_RULE_MACHINE, LEAF_RULE_INDOORS, LEAF_RULE_HIGHSPEED, LEAF_RULE_LYING, LEAF_RULE_COUNT
};

typedef struct leaf_attach_params   /* attach::Params; defaults: leaf_attach_params_default */
{
    leaf_u32 size;
    float copyWait, resumeReset; leaf_i32 stormResets; float stormWindow, stormFreeze, maxSpeed, highSpeed, lyingOn, lyingOff, bedSettle;
} leaf_attach_params;

typedef struct leaf_attach_in       /* attach::AttachIn; leaf_attach_in_default gives its defaults (lodTier 4, gameSpeed 1, tilt -1) */
{
    leaf_u32 size;
    leaf_i32 saveLoading, deactivated, lodTier, paused;
    float gameSpeed;
    leaf_i32 dead, down, ragdoll, carried, carrying, inBed, onMachine, indoors, teleported, outfitChanged;
    float torsoTiltDeg;            /* pelvis -> neck angle from up; < 0 = unknown */
} leaf_attach_in;

typedef struct leaf_attach_out      /* attach::AttachOut */
{
    leaf_u32 size;
    leaf_i32 action, rule, lying, copiesAllowed, worldWind;
    float bodyShare, speed;
    leaf_i32 groundFeet;
} leaf_attach_out;

LEAF_API void         LEAF_CALL leaf_attach_params_default(leaf_attach_params* out);
LEAF_API void         LEAF_CALL leaf_attach_in_default(leaf_attach_in* out);
LEAF_API leaf_attach* LEAF_CALL leaf_attach_create(void);
/* p NULL = defaults. now: seconds, monotonic (game or real). LEAF_OK or LEAF_E_ARG / LEAF_E_FAULTED (then the handle is dead). */
LEAF_API leaf_i32     LEAF_CALL leaf_attach_step(leaf_attach* a, const leaf_attach_params* p, const leaf_attach_in* in, float now, leaf_attach_out* out);
/* the per-rule fire counts (State::fired), cumulative: up to n of them into fired[]; returns LEAF_RULE_COUNT (or < 0) */
LEAF_API leaf_i32     LEAF_CALL leaf_attach_fired(const leaf_attach* a, leaf_i32* fired, leaf_i32 n);
LEAF_API const char*  LEAF_CALL leaf_attach_rule_name(leaf_i32 rule);      /* "normal", "down (KO)", ...; "?" out of range */
LEAF_API const char*  LEAF_CALL leaf_attach_action_name(leaf_i32 action);  /* "simulate", ...; "?" out of range */
LEAF_API void         LEAF_CALL leaf_attach_destroy(leaf_attach* a);

/* ---- who gets physics this frame and how often (LEAF\src\LodPolicy.h, ABI 4): one leaf_lod for the whole scene. */
typedef struct leaf_lod leaf_lod;
enum { LEAF_TIER_NONE = 0, LEAF_TIER_FROZEN = 1, LEAF_TIER_HZ15 = 2, LEAF_TIER_HZ30 = 3, LEAF_TIER_FULL = 4, LEAF_LOD_MAX_CHARS = 64 };

typedef struct leaf_lod_params      /* lod::Params; defaults: leaf_lod_params_default (6 simulated, 600 particles, 25 / 50 / 90 / 150 m) */
{
    leaf_u32 size;
    leaf_i32 maxSimulated, maxParticles;
    float fullDist, hz30Dist, hz15Dist, drawDist, hyst, minHold, squadBonus, incumbentBonus, budgetMs;
} leaf_lod_params;

typedef struct leaf_lod_char        /* lod::CharIn: one per character this frame (an array of them; each carries size) */
{
    leaf_u32 size;
    leaf_u32 id;                   /* stable per character */
    float dist;                    /* to the camera, world units (10 per metre) */
    leaf_i32 onScreen, playerSquad, hasLeaf, particles;
} leaf_lod_char;

typedef struct leaf_lod_counters    /* lod::Counters (cumulative) + the governor's state */
{
    leaf_u32 size;
    leaf_i32 noLeaf, badDist, offscreen, held, capCount, capParticles, capBudget, overflow, budgetDown, budgetUp;
    leaf_i32 budgetCap;            /* the frame-budget governor's cap on simulated characters (-1 before the first call) */
    float ms;                      /* LEAF's smoothed ms per frame (BudgetFeed) */
    leaf_i32 tracked;              /* characters remembered from the last Decide */
} leaf_lod_counters;

LEAF_API void      LEAF_CALL leaf_lod_params_default(leaf_lod_params* out);
LEAF_API leaf_lod* LEAF_CALL leaf_lod_create(void);
/* tiers[i] = the tier for in[i] (lod::Decide). n > 64: the rest get LEAF_TIER_NONE (counted in overflow). p NULL = defaults. */
LEAF_API leaf_i32  LEAF_CALL leaf_lod_decide(leaf_lod* l, const leaf_lod_params* p, const leaf_lod_char* in, leaf_i32 n, float now, leaf_i32* tiers);
/* the frame-budget governor: LEAF's own measured ms this frame (lod::BudgetFeed) */
LEAF_API leaf_i32  LEAF_CALL leaf_lod_budget_feed(leaf_lod* l, const leaf_lod_params* p, float leafMs, float now, float dt);
LEAF_API leaf_i32  LEAF_CALL leaf_lod_get_counters(const leaf_lod* l, leaf_lod_counters* out);
LEAF_API void      LEAF_CALL leaf_lod_destroy(leaf_lod* l);
/* pure helpers: whether tier t steps on this frame (staggered by id), and the dt to hand a reduced-rate solver (lod::RateAcc:
 * *acc is the caller's accumulator, start it at 0; returns the dt to step with, 0 on frames that do not step) */
LEAF_API leaf_i32    LEAF_CALL leaf_lod_should_step(leaf_i32 tier, leaf_u32 frame, leaf_u32 id);
LEAF_API float       LEAF_CALL leaf_lod_rate_take(float* acc, leaf_i32 step, float dt);
LEAF_API const char* LEAF_CALL leaf_lod_tier_name(leaf_i32 tier);

/* ---- wind (LEAF\src\WindModel.h, ABI 5): Kenshi's direction eased, our own gentle gusts and wobble, and the apparent wind
 * (world wind - the wearer's velocity) as a push. Pure maths over small structs the CALLER owns (no handles): set size, fill
 * them with the *_default functions, keep them between frames. World units (10 per metre), seconds. */
typedef struct leaf_wind_state      /* WindState: the smoothed ground direction */
{
    leaf_u32 size;
    float dirX, dirZ;
    leaf_i32 haveDir;
} leaf_wind_state;

typedef struct leaf_shared_wind     /* SharedWind: one value per step, shared by every wearer */
{
    leaf_u32 size;
    float dirX, dirZ, speed, gust, stamp;
    leaf_i32 valid;
} leaf_shared_wind;

typedef struct leaf_motion_limits   /* MotionLimits (defaults: tau 0.25 s, 200 u/s, teleport 100 u or 800 u/s) */
{
    leaf_u32 size;
    float tau, maxSpeed, teleportDist, teleportSpeed;
} leaf_motion_limits;

typedef struct leaf_motion_track    /* MotionTrack: the wearer's smoothed velocity from absolute positions, with its counters */
{
    leaf_u32 size;
    float px, py, pz, vx, vy, vz;
    leaf_i32 have, teleports, clamps, rejects;
} leaf_motion_track;

typedef struct leaf_air_params      /* AirParams, per attachment */
{
    leaf_u32 size;
    float airDrag, bodyShare, windGain, maxAirSpeed, maxAccel;
} leaf_air_params;

enum { LEAF_MOTION_OK = 0, LEAF_MOTION_FIRST, LEAF_MOTION_TELEPORT, LEAF_MOTION_CLAMPED, LEAF_MOTION_REJECTED };

LEAF_API void     LEAF_CALL leaf_wind_state_default(leaf_wind_state* out);
LEAF_API void     LEAF_CALL leaf_shared_wind_default(leaf_shared_wind* out);
LEAF_API void     LEAF_CALL leaf_motion_limits_default(leaf_motion_limits* out);
LEAF_API void     LEAF_CALL leaf_motion_track_default(leaf_motion_track* out);
LEAF_API void     LEAF_CALL leaf_air_params_default(leaf_air_params* out);
/* WindTurnToward: ease toward Kenshi's direction (tx, tz) over ~seconds (the first call snaps). 1 = turned, 0 = target refused
 * (state untouched), LEAF_E_ARG. */
LEAF_API leaf_i32 LEAF_CALL leaf_wind_turn_toward(leaf_wind_state* s, float tx, float tz, float dt, float seconds);
LEAF_API float    LEAF_CALL leaf_wind_gust(float t, float amount);       /* factor around 1 (amount 0.15 = +-15 %) */
LEAF_API float    LEAF_CALL leaf_wind_wobble(float t, float maxRad);     /* direction wobble, radians */
LEAF_API leaf_i32 LEAF_CALL leaf_wind_push_dir(const leaf_wind_state* s, float wobbleRad, float* x, float* z);
/* SharedWindSet: 1 = built, 0 = already built for this clock (left alone), LEAF_E_ARG */
LEAF_API leaf_i32 LEAF_CALL leaf_wind_shared_set(leaf_shared_wind* w, float clock, float dirX, float dirZ, float speed, float gust);
/* MotionUpdate: LEAF_MOTION_* (>= 0) or LEAF_E_ARG. L NULL = defaults. */
LEAF_API leaf_i32 LEAF_CALL leaf_motion_update(leaf_motion_track* m, const leaf_motion_limits* L, float x, float y, float z, float dt);
LEAF_API leaf_i32 LEAF_CALL leaf_motion_forget(leaf_motion_track* m);
/* ApparentAir (u/s) and ApparentAccel (the push, u/s^2), horizontal: m may be NULL (no wearer motion), p NULL = defaults */
LEAF_API leaf_i32 LEAF_CALL leaf_wind_apparent_air(const leaf_shared_wind* w, const leaf_motion_track* m, const leaf_air_params* p, float* ax, float* az);
LEAF_API leaf_i32 LEAF_CALL leaf_wind_apparent_accel(const leaf_shared_wind* w, const leaf_motion_track* m, const leaf_air_params* p, float* gx, float* gz);
LEAF_API float    LEAF_CALL leaf_wind_gain_for_legacy(float windScale, float unitsPerMetre, float worldPerModel, float airDrag);

/* ---- storm boost (LEAF\src\StormBoost.h, ABI 5): more wind in Kenshi's sand / dust storms, faded in and out */
LEAF_API leaf_i32 LEAF_CALL leaf_storm_is_storm(const char* weatherName, leaf_i32* ambient);   /* 1 / 0; ambient may be NULL */
LEAF_API float    LEAF_CALL leaf_storm_target(leaf_i32 on, const char* weatherName, float strength, float maxFactor);   /* 1 = none */
LEAF_API float    LEAF_CALL leaf_storm_approach(float cur, float target, float dt, float tau);

/* ---- pack sway (LEAF\src\PackSway.h, ABI 6): a backpack swings and bobs as ONE piece on a damped spring. One leaf_packsway
 * per worn pack: its rig (leaf_decide_mesh's pack, or leaf_packsway_build_rig), the spring and the pivot's world track. Each
 * frame: leaf_packsway_step_world (the pivot's world motion -> the spring; or leaf_packsway_step with a bind-space
 * acceleration), then leaf_packsway_matrix gives S (3 x 4, row-major, translation in column 3): draw the pack's main bone as
 * M * S. The caps count when they fire. */
typedef struct leaf_packsway leaf_packsway;

typedef struct leaf_packsway_params  /* pack::Params (defaults 2.2 Hz, damping 0.35, gain 1, 12 deg, 2 deg into the back, bob 0.25) */
{
    leaf_u32 size;
    float hz, damp, gain, maxDeg, intoDeg, maxBob;
} leaf_packsway_params;

typedef struct leaf_packsway_state   /* the spring, its counters and the world track, for logs and tests */
{
    leaf_u32 size;
    float x[3], v[3];             /* the spring's offset / velocity, bind space */
    float angle;                  /* the last tilt (degrees), from leaf_packsway_matrix */
    leaf_i32 steps, resets, tiltCaps, intoCaps, bobCaps;
    float angleMax, angleSum; leaf_i32 angleN;
    leaf_i32 teleports, have;     /* world track: jumps > 30 units (x scale) reset the spring; samples held (0..2) */
    float clock;                  /* the world track's last clock */
    float aw[3];                  /* its smoothed world acceleration */
} leaf_packsway_state;

LEAF_API void           LEAF_CALL leaf_packsway_params_default(leaf_packsway_params* out);
/* pack::BuildRig from the main bone's bind-space vertices (pos: count xyz triples). 1 = a usable rig, 0 = none (out->ok 0),
 * LEAF_E_ARG. */
LEAF_API leaf_i32       LEAF_CALL leaf_packsway_build_rig(const float* pos, leaf_i32 count, leaf_i32 bone, const float* spineXZ, leaf_pack_rig* out);
/* the rig is copied; one with ok = 0 is refused (NULL) */
LEAF_API leaf_packsway* LEAF_CALL leaf_packsway_create(const leaf_pack_rig* rig);
/* pack::Step: a = the pivot's acceleration in bind space (model units / s^2), dt seconds (<= 0 paused). p NULL = defaults. */
LEAF_API leaf_i32       LEAF_CALL leaf_packsway_step(leaf_packsway* s, const leaf_packsway_params* p, const float* a, float dt);
/* pack::StepWorld: M = the main bone's skin matrix (12 floats, bind -> model), the copy's node model -> world: position,
 * rotation (w x y z), uniform scale; clock = game seconds (a frame with the same or an older clock does not step). */
LEAF_API leaf_i32       LEAF_CALL leaf_packsway_step_world(leaf_packsway* s, const leaf_packsway_params* p, const float* M, const float* nodeP, const float* nodeQ,
                                                           float nodeScale, float clock);
/* pack::Matrix: S (12 floats) for this frame, the caps applied (and counted) */
LEAF_API leaf_i32       LEAF_CALL leaf_packsway_matrix(leaf_packsway* s, const leaf_packsway_params* p, float* S);
/* spring back to rest; forgetTrack = 1 also forgets the world history (its teleport count is kept) */
LEAF_API leaf_i32       LEAF_CALL leaf_packsway_reset(leaf_packsway* s, leaf_i32 forgetTrack);
LEAF_API leaf_i32       LEAF_CALL leaf_packsway_get_state(const leaf_packsway* s, leaf_packsway_state* out);
LEAF_API void           LEAF_CALL leaf_packsway_destroy(leaf_packsway* s);

/* ---- the bead solvers (ABI 7): thin wrappers of the PURE headers the plugin's bead code runs on. LEAF\src\ChainSim.h (Chain),
 * NecklaceShape.h (the Prayer necklace's home V and spring) and Inertia.h (snap fading), one call per header method, so a caller
 * can drive them exactly as ChainRig.cpp's UpdateRig does. The ChainRig glue around them (hang point, body capsules, lift,
 * medallion frame) is NOT here: it waits for the LEAF session's pure BeadStep.h (docs/beads-route.md section 0), then it
 * becomes leaf_beads_step. Vectors are float[3]; a frame (o, s, u, f) is float[12]; positions arrays are count x 3 floats.
 * Units are whatever the caller uses consistently (the plugin: scene units). */
typedef struct leaf_chain leaf_chain;
enum { LEAF_KIND_GARMENT = 0, LEAF_KIND_PACK = 1, LEAF_KIND_HEAD = 2, LEAF_KIND_STRIPS = 3 };   /* 3: ABI 16 */
enum { LEAF_CHAIN_MAX_PARTICLES = 32, LEAF_CHAIN_MAX_CAPSULES = 24, LEAF_NECKLACE_N = 24, LEAF_INERTIA_MAXP = 64 };

typedef struct leaf_chain_params     /* ChainParams (defaults: 8 particles, spacing 0.14, gravity 98.1, drag 0.08, 4 iterations, ...) */
{
    leaf_u32 size;
    leaf_i32 count;               /* particles including the pinned anchor (2..32) */
    float spacing, gravity, drag, stiffness, particleRadius;
    leaf_i32 iterations;
    float resetDistance, maxStep;
} leaf_chain_params;

typedef struct leaf_chain_counters
{
    leaf_u32 size;
    leaf_i32 count, nanResets, badAnchors, targetClamps, snaps, endPinned;
    float spacing;
} leaf_chain_counters;

LEAF_API void        LEAF_CALL leaf_chain_params_default(leaf_chain_params* out);
LEAF_API leaf_chain* LEAF_CALL leaf_chain_create(const leaf_chain_params* p);                                  /* Init(p) */
LEAF_API leaf_i32    LEAF_CALL leaf_chain_set_anchor(leaf_chain* c, const float* anchor, const float* restDir);
LEAF_API leaf_i32    LEAF_CALL leaf_chain_set_end_anchor(leaf_chain* c, leaf_i32 on, const float* end);        /* end may be NULL when off */
LEAF_API leaf_i32    LEAF_CALL leaf_chain_set_targets(leaf_chain* c, leaf_i32 on, const float* targets, const float* normals, leaf_i32 count, float hold);
/* CarryFrames(frame0 -> frame1, share): 1 = carried, 0 = not (invalid chain, junk, teleport) */
LEAF_API leaf_i32    LEAF_CALL leaf_chain_carry_frames(leaf_chain* c, const float* frame0, const float* frame1, float share);
LEAF_API leaf_i32    LEAF_CALL leaf_chain_set_external_accel(leaf_chain* c, const float* a);
LEAF_API leaf_i32    LEAF_CALL leaf_chain_set_ground(leaf_chain* c, leaf_i32 on, float groundY);
LEAF_API leaf_i32    LEAF_CALL leaf_chain_clear_colliders(leaf_chain* c);
LEAF_API leaf_i32    LEAF_CALL leaf_chain_add_collider(leaf_chain* c, const float* a, const float* b, float r);   /* refused silently as AddCollider does */
LEAF_API leaf_i32    LEAF_CALL leaf_chain_set_tuning(leaf_chain* c, float drag, float gravity);
LEAF_API leaf_i32    LEAF_CALL leaf_chain_set_spacing(leaf_chain* c, float spacing);
LEAF_API leaf_i32    LEAF_CALL leaf_chain_snap_to_rest(leaf_chain* c);
LEAF_API leaf_i32    LEAF_CALL leaf_chain_step(leaf_chain* c, float dt);
/* Limit / Home: returns how many particles moved (>= 0) or an error */
LEAF_API leaf_i32    LEAF_CALL leaf_chain_limit(leaf_chain* c, const float* centres, const float* maxDist, leaf_i32 count);
LEAF_API leaf_i32    LEAF_CALL leaf_chain_home(leaf_chain* c, const float* targets, leaf_i32 count, float frac);
/* count must be the chain's particle count */
LEAF_API leaf_i32    LEAF_CALL leaf_chain_positions(const leaf_chain* c, float* xyz, leaf_i32 count);
LEAF_API leaf_i32    LEAF_CALL leaf_chain_get_counters(const leaf_chain* c, leaf_chain_counters* out);
LEAF_API void        LEAF_CALL leaf_chain_destroy(leaf_chain* c);

/* the Prayer necklace (necklace::): its tables, the chest frame and the home V */
typedef struct leaf_necklace_frame
{
    leaf_u32 size;
    float origin[3], S[3], U[3], F[3];
    float scale;                  /* this spine / SPINE_LEN */
    leaf_i32 ok;
} leaf_necklace_frame;

/* SPACING, SPINE_LEN and the HOME / BIND (24 x 3) and W (24 x 4) tables; any pointer may be NULL */
LEAF_API leaf_i32    LEAF_CALL leaf_necklace_tables(float* spacing, float* spineLen, float* home, float* bind, float* w);
LEAF_API const char* LEAF_CALL leaf_necklace_skin_bone(leaf_i32 k);   /* SKIN_BONES[0..3]: "Bip01 Spine2", ...; NULL out of range */
LEAF_API leaf_i32    LEAF_CALL leaf_necklace_make_frame(const float* spine2, const float* neck, const float* lUpperArm, const float* rUpperArm, leaf_necklace_frame* out);
LEAF_API leaf_i32    LEAF_CALL leaf_necklace_home_bare(const leaf_necklace_frame* f, leaf_i32 i, float* out);
LEAF_API leaf_i32    LEAF_CALL leaf_necklace_out(const leaf_necklace_frame* f, leaf_i32 i, float* out);
LEAF_API leaf_i32    LEAF_CALL leaf_necklace_home(const leaf_necklace_frame* f, leaf_i32 i, float lift, float* out);
LEAF_API float       LEAF_CALL leaf_necklace_spacing_for(const float* targets);   /* 24 x 3; NAN on NULL */

typedef struct leaf_necklace_spring leaf_necklace_spring;
typedef struct leaf_necklace_spring_counters { leaf_u32 size; leaf_i32 valid, softPushes, resets; } leaf_necklace_spring_counters;
LEAF_API leaf_necklace_spring* LEAF_CALL leaf_necklace_spring_create(void);
LEAF_API leaf_i32    LEAF_CALL leaf_necklace_spring_reset(leaf_necklace_spring* s, const float* targets);   /* 24 x 3 */
LEAF_API leaf_i32    LEAF_CALL leaf_necklace_spring_carry(leaf_necklace_spring* s, const float* frame0, const float* frame1, float share);   /* 1 / 0 */
/* Spring::Step with its Hang (hangAccel NULL = none, softMid, maxOffMid). 1 = stepped (or paused), 0 = reset or targets refused. */
LEAF_API leaf_i32    LEAF_CALL leaf_necklace_spring_step(leaf_necklace_spring* s, const float* targets, const float* normals, float dt, float freqHz, float zeta,
                                                       const float* ext, float maxOff, float resetDist, const float* hangAccel, float softMid, float maxOffMid);
LEAF_API leaf_i32    LEAF_CALL leaf_necklace_spring_positions(const leaf_necklace_spring* s, float* xyz);    /* 24 x 3 */
LEAF_API leaf_i32    LEAF_CALL leaf_necklace_spring_get_counters(const leaf_necklace_spring* s, leaf_necklace_spring_counters* out);
LEAF_API void        LEAF_CALL leaf_necklace_spring_destroy(leaf_necklace_spring* s);

/* snap fading (blend::Inertia): points in the WEARER's frame */
typedef struct leaf_inertia leaf_inertia;
typedef struct leaf_inertia_counters
{
    leaf_u32 size;
    leaf_i32 started, skippedBig, skippedBad, skippedStorm, finished, active, haveLast;
    float biggest;
} leaf_inertia_counters;
LEAF_API float         LEAF_CALL leaf_inertia_fall(float tau);
LEAF_API leaf_inertia* LEAF_CALL leaf_inertia_create(void);
/* rel: count x 3 floats, changed in place. 1 = a blend started this call, 0 = not, < 0 = error. */
LEAF_API leaf_i32      LEAF_CALL leaf_inertia_apply(leaf_inertia* h, float* rel, leaf_i32 count, leaf_i32 snapped, float dt, float dur, float maxOff);
LEAF_API leaf_i32      LEAF_CALL leaf_inertia_forget(leaf_inertia* h);
LEAF_API leaf_i32      LEAF_CALL leaf_inertia_get_counters(const leaf_inertia* h, leaf_inertia_counters* out);
LEAF_API void          LEAF_CALL leaf_inertia_destroy(leaf_inertia* h);

/* ---- the bead strand mesh (ABI 8; docs/beads-route.md 2.2): one skinned .mesh with a copy of the bead mesh at every bead's bind
 * spot and the medallion below, each copy weighted 1.0 to its own bone, for Meitou's rig (MeshFile.h reads the sources,
 * MeshWriter.h writes; tangents + binormals from ComputeTangentFrame, F77). Copies keep their mesh's orientation and scale (beads
 * are not rotated, as the plugin draws them); the medallion is turned by medBindQ. Copies sharing a material share a submesh. */
enum { LEAF_BEADS_RADIANT = 1, LEAF_BEADS_PRAYER = 2, LEAF_BEADS_RADIANT_N = 9, LEAF_BEADS_PRAYER_N = 22 };

typedef struct leaf_beads_mesh_in
{
    leaf_u32 size;
    leaf_i32 kind;                                 /* LEAF_BEADS_RADIANT (9 beads) or LEAF_BEADS_PRAYER (22) */
    const unsigned char* beadA; size_t beadALen;   /* the bead mesh (required), e.g. okb_bead_bone.mesh */
    const unsigned char* beadB; size_t beadBLen;   /* optional: every 5th bead (i % 5 == 4, the plugin's ochre rule) */
    const unsigned char* medallion; size_t medLen; /* optional: okr_chain_medallion.mesh */
    leaf_i32 firstHandle;                          /* bone handle of bead 0; bead i -> firstHandle + i, the medallion -> firstHandle + n */
    const char* skeletonName;                      /* the skeleton link ("" = none) */
    const float* bindXYZ;                          /* n (+ 1 with a medallion) bind spots, model space, xyz each */
    const float* medBindQ;                         /* the medallion's bind rotation (w x y z); NULL = identity */
    float boundsPad;                               /* bounds padding x extent (a swinging strand must not be culled); e.g. 1 */
} leaf_beads_mesh_in;

typedef struct leaf_beads_mesh_info { leaf_u32 size; leaf_i32 beads, copies, subs, vertices, triangles; } leaf_beads_mesh_info;

/* *outMesh: the .mesh bytes (free with leaf_free); info may be NULL. LEAF_OK, LEAF_E_ARG, LEAF_E_FAILED (a source unreadable,
 * without normals / uvs, or the writer refused: leaf_last_error says which). */
LEAF_API leaf_i32 LEAF_CALL leaf_beads_mesh(const leaf_beads_mesh_in* in, unsigned char** outMesh, size_t* outLen, leaf_beads_mesh_info* info);
LEAF_API void     LEAF_CALL leaf_free(void* p);   /* frees a buffer leafcore allocated (leaf_beads_mesh); NULL is fine */

/* ---- the bead step (LEAF\src\BeadStep.h, ABI 10): one call per wearer per frame does what the plugin's UpdateRig does for the
 * Radiant beads (hip) and the Prayer necklace, in its order: chain set-up and tuning, the necklace sized to the wearer, the hang
 * point, the fallback body capsules (BodyCaps, with the caller's bulk and hull fit), the hang point pushed out of the body, the
 * anchors, the necklace's lift / normals / targets, the hide / reset / freeze rules, the physics (wind share, ground, colliders,
 * chest carry, chain, spring with the chest's smoothed inertia), what is drawn (spring or chain, the frozen-frame offset, the
 * Inertia fade) and the medallion's frame. The caller keeps: reading the bones, the skinned home spots and the coat surface,
 * the state rules (leaf_attach_*) and the LOD rate (leaf_lod_rate_take -> chainDt), the wind (leaf_wind_apparent_accel), the
 * terrain, the logs and the drawing. Scene space throughout; quaternions w x y z (Ogre's layout). */
typedef struct leaf_beads leaf_beads;
enum { LEAF_BEADS_BB_COUNT = 16, LEAF_BEADS_CK_COUNT = 11, LEAF_BEADS_MAX_CAPS = 24, LEAF_BEADS_MAX_POINTS = 64,
       /* BB_* bone order (BeadStep.h BodyBone) */
       LEAF_BB_PELVIS = 0, LEAF_BB_SPINE1, LEAF_BB_SPINE2, LEAF_BB_NECK, LEAF_BB_LTHIGH, LEAF_BB_LCALF, LEAF_BB_LFOOT, LEAF_BB_RTHIGH,
       LEAF_BB_RCALF, LEAF_BB_RFOOT, LEAF_BB_LUPPER, LEAF_BB_LFORE, LEAF_BB_LHAND, LEAF_BB_RUPPER, LEAF_BB_RFORE, LEAF_BB_RHAND,
       /* why a fade started (BeadStep.h CAUSE_*) */
       LEAF_BEADS_CAUSE_NONE = 0, LEAF_BEADS_CAUSE_RESET, LEAF_BEADS_CAUSE_MODEL_SWITCH, LEAF_BEADS_CAUSE_CHAIN_JUMP, LEAF_BEADS_CAUSE_SPRING_JUMP };

typedef struct leaf_beads_params    /* beads::Params + the Inertia settings; defaults = the plugin's Settings() */
{
    leaf_u32 size;
    float drag, gravityScale, thighRadius;
    leaf_i32 legCollision, groundCollision, hullFit, beadLayer;
    float prayerHold, prayerLift, prayerWind, prayerGap;
    leaf_i32 prayerModel;
    float prayerFreq, prayerDamp, prayerInertia, prayerCarry, prayerHang, prayerSoftMid, prayerSwingMax;
    leaf_i32 inertia; float inertiaTime;          /* Inertia (1) / InertiaTime (0.2 s): fade a solver's snap */
} leaf_beads_params;

typedef struct leaf_beads_frame
{
    leaf_u32 size;
    float wpm;                     /* world per model (the character node's y scale) */
    float dt;                      /* game seconds since the last call (the fade's clock) */
    float chainDt;                 /* the chain's time step: dt, or the LOD rate's (leaf_lod_rate_take); 0 = skipped */
    leaf_i32 action;               /* LEAF_ACT_SIMULATE / FREEZE / HIDE / RESET (leaf_attach_step); RESET: also forget the
                                      wearer's leaf_motion track and LOD rate, as the plugin does */
    float bone[LEAF_BEADS_BB_COUNT][3];   /* the BB_* bones' scene positions */
    leaf_u32 haveMask;             /* bit i = bone[i] is valid */
    float pelvis[3];               /* the pelvis bone (the hang point's base) */
    float feet[3];                 /* the character node's position (the feet; .y is the ground fallback) */
    float nodeQ[4];                /* the character node's world rotation (w x y z) */
    float gx, gz;                  /* the bead wind push (leaf_wind_apparent_accel with this wearer's track), scene units / s^2 */
    float terrainY;                /* terrain height under the hang point; NaN = unknown (then the feet) */
    leaf_i32 inBed;                /* the floor 3 model units lower while in bed */
    /* the Prayer necklace (ignored for the Radiant) */
    leaf_i32 skinned;              /* home[] are the bare spots skinned like Kenshi's necklace (else the chest frame's) */
    float home[24][3];
    leaf_i32 perBead;              /* surf[] holds the coat's surface in front of each spot (model units, the hull fit) */
    float surf[24];
    /* armour bulk (BulkFromWeight) and the hull fit (FitHull), as the plugin's Rig holds them */
    float bulkBody, bulkLegs, bulkBoots, bulkShirt;
    leaf_i32 pack;
    leaf_i32 fitValid;
    float fitR[LEAF_BEADS_CK_COUNT], fitRHalf[LEAF_BEADS_CK_COUNT][2], fitShift[LEAF_BEADS_CK_COUNT];   /* scene units, -1 = none */
} leaf_beads_frame;

typedef struct leaf_beads_out
{
    leaf_u32 size;
    leaf_i32 placed;               /* 0 on a HIDE frame: draw nothing (the plugin hides every bead and forgets the fade) */
    leaf_i32 n;                    /* points: the chain's particles (Radiant 10, Prayer 24) */
    leaf_i32 nBeads;               /* drawn beads: 9 / 22, on points 1..nBeads */
    float points[LEAF_BEADS_MAX_POINTS][3];   /* as drawn: the fade and the frozen-frame offset included */
    float hip[3];                  /* the hang point (the necklace: its first pin) */
    float med[3], medX[3], medY[3], medZ[3];  /* the medallion: position and the columns of its world rotation (Ogre FromAxes) */
    leaf_i32 numCaps;              /* body capsules this frame (leaf_beads_cap) */
    leaf_i32 stepped, carried;     /* the chain stepped; the necklace rode with the chest */
    leaf_i32 snapped, cause, fading, blendBegan, useSpring;   /* the Inertia fade: why, running, started now; the spring is drawn */
    float raceScale, lift, spacing;   /* the race size, the necklace's lift (scene units), the chain's link */
    /* ---- ABI 11 (size = LEAF_BEADS_OUT_SIZE_V10: the fields above only) */
    leaf_i32 firstSnap;            /* this frame hung a never-stepped chain at rest from the hip (NeedsFirstSnap: paused, LOD-skipped
                                      or frozen before its first step); forget the wearer's leaf_motion track, as the plugin does */
} leaf_beads_out;
#define LEAF_BEADS_OUT_SIZE_V10 ((leaf_u32)offsetof(leaf_beads_out, firstSnap))

typedef struct leaf_beads_counters
{
    leaf_u32 size;
    leaf_i32 steps, hides;
    leaf_i32 chainSnaps, chainNanResets, chainBadAnchors, chainTargetClamps;
    leaf_i32 springResets, springSoftPushes;
    leaf_i32 blendStarted, blendSkippedBig, blendSkippedBad, blendSkippedStorm, blendFinished;
    float blendBiggest;
    leaf_i32 neckInit; float neckScale;   /* the necklace sized (once) to this wearer's spine */
    /* ---- ABI 11 (size = LEAF_BEADS_COUNTERS_SIZE_V10: the fields above only) */
    leaf_i32 firstSnaps;           /* frames the first-snap rule fired (FREEZE before the first step included) */
} leaf_beads_counters;
#define LEAF_BEADS_COUNTERS_SIZE_V10 ((leaf_u32)offsetof(leaf_beads_counters, firstSnaps))

LEAF_API void        LEAF_CALL leaf_beads_params_default(leaf_beads_params* out);
LEAF_API void        LEAF_CALL leaf_beads_frame_default(leaf_beads_frame* out);   /* zeros, fit -1, nodeQ identity, terrainY NaN */
LEAF_API leaf_beads* LEAF_CALL leaf_beads_create(leaf_i32 kind);                    /* LEAF_BEADS_RADIANT / LEAF_BEADS_PRAYER */
/* p NULL = defaults. LEAF_OK, LEAF_E_ARG, LEAF_E_FAULTED (the handle is then dead). */
LEAF_API leaf_i32    LEAF_CALL leaf_beads_step(leaf_beads* b, const leaf_beads_params* p, const leaf_beads_frame* in, leaf_beads_out* out);
/* capsule i of the last step (0 .. numCaps-1): ends, radius, its CK_* kind, the bare radius and the bulk-only radius; any out may be NULL */
LEAF_API leaf_i32    LEAF_CALL leaf_beads_cap(const leaf_beads* b, leaf_i32 i, float* a, float* bEnd, float* r, leaf_i32* kind, float* base, float* fallback);
LEAF_API leaf_i32    LEAF_CALL leaf_beads_get_counters(const leaf_beads* b, leaf_beads_counters* out);
LEAF_API void        LEAF_CALL leaf_beads_destroy(leaf_beads* b);

/* ---- the hand-rigged cape (ABI 14; LEAF\src\CapeStep.h, LEAF cb65806): a leaf.json rig_mesh with Rig Convention grids and chains
 * (the Drifter's Poncho, the C1 test cape), stepped exactly as the plugin's UpdateCape does (the order of LEAF's
 * tests\test_capestep.cpp NewStep). One leaf_cape per worn rigged cape. The host reads bones and places, builds the colliders, and
 * writes the bone transforms; leafcore does the frame, the gear fit, the grids (GridCloth), the strands (Streamer) and the bone
 * locals. Mesh space = the cape mesh's model space; scene = mp + mq * (mesh * wpm). Not recorded in .lrec (that format is the
 * auto-rig driver's). */
typedef struct leaf_cape leaf_cape;
enum { LEAF_CAPE_ROLE_OTHER = 0, LEAF_CAPE_ROLE_BODY = 1, LEAF_CAPE_ROLE_CELL = 2, LEAF_CAPE_ROLE_LINK = 3,
       LEAF_CAPE_MAX_GRIDS = 8, LEAF_CAPE_MAX_CHAINS = 32, LEAF_CAPE_MAX_CAPS = 24 };

typedef struct leaf_cape_params    /* capestep::Params = the plugin's cape / strand settings (Liveliness folded into liveDrag / liveWeight) */
{
    leaf_u32 size;
    float capeDrag, liveDrag, capeGravity, liveWeight, capeInertia, capeBend, capeShear, capeDamp, capeMaxTwist; leaf_i32 capeLimits;
    float capeFlutter, capeFlutterHz, capeFlutterGain;
    float capeFrontHold, capeFrontLeash, capeBackLeash, capeHoldWind;
    float capeBack, capePackBack; leaf_i32 capePack;
    float capeOverArmour, capeOverMargin, capeOverMax, capeOverTop;
    float capeYoke, capeYokeMin, capeYokeMax;
    float strandGravity, strandDamp, strandAirDrag, strandMass, strandMaxBend, strandRootBend, strandStretch, strandHang, strandHold, strandHoldBody;
} leaf_cape_params;

typedef struct leaf_cape_info
{
    leaf_u32 size;
    leaf_i32 bones, grids, chains, cells, links;
    leaf_i32 body;                 /* 1 = BODY mode (cells ride body bones), 0 = LOCAL (hangs behind the shoulder line) */
    char why[160];                 /* BuildAllFromFile's notes (skipped rigs) */
} leaf_cape_info;

typedef struct leaf_cape_cap       /* a capsule in SCENE space */
{
    float a[3], b[3], r;
    leaf_i32 kind;                 /* body capsules: the CK_* kind (torso 0, pelvis 1, L/R thigh 2/3, L/R calf 4/5, L/R upper arm 6/7,
                                      L/R forearm 8/9, pack 10); extra capsules: ignored */
    float base;                    /* body capsules: the bare-body radius (the torso is never shrunk below it) */
} leaf_cape_cap;

typedef struct leaf_cape_in
{
    leaf_u32 size;
    float dt, wpm;
    float mp[3], mq[4];            /* the character's model -> scene: position, rotation (w x y z) */
    leaf_i32 haveL, haveR, haveTorso;
    float lUpper[3], rUpper[3], pelvis[3], neck[3];   /* scene positions (the shoulder line; the lying test) */
    leaf_i32 packWorn, armourOn;   /* gear: a backpack on (CapePack), body armour on */
    float coat;                    /* the measured coat thickness (hull-fit torso - bare torso, model units), -1 = none */
    leaf_i32 yokeListed;           /* the armour is in CapeYokeArmour (or that list is empty) */
    float capeHold;                /* CapeHold; < 0 = auto (0.05 BODY / 0 LOCAL) */
    float wind[3];                 /* the WORLD wind as an acceleration (scene units / s^2), no body-motion share */
    float capeWind;                /* CapeWind (the cape catches more wind than beads) */
    leaf_i32 ground; float groundY;
    leaf_i32 useCaps;              /* body capsules on (the grids and the strands collide with them) */
    const leaf_cape_cap* caps; leaf_i32 nCaps;       /* the body's capsules, scene space (at most 24) */
    const leaf_cape_cap* extra; leaf_i32 nExtra;     /* host extras on the GRIDS: pack / weapon capsules, scene space, added last */
    const float* now;              /* per cape bone, 8 floats: mesh-space position (3), rotation w x y z (4), y scale (1): the body
                                      bones posed now (BODY mode reads them), every other bone at bind (leaf_cape_bind) */
    leaf_i32 nNow;                 /* = info.bones */
} leaf_cape_in;

typedef struct leaf_cape_out
{
    leaf_u32 size;
    leaf_i32 lying, lyingSwitched; float tilt;        /* the cape frame (lying: KO, ragdoll, carried) */
    float top[3];                  /* LOCAL capes: the mesh origin in scene space */
    float over, pack, inflate, torsoShrink, yokeOver; /* the gear fit (BODY); inflate > 1: scale the yoke's anchor bone (the host's part) */
    leaf_i32 grids, chains;
    float hold[LEAF_CAPE_MAX_GRIDS];                  /* the shape hold each grid used this frame (after CapeHoldWind) */
    leaf_i32 slotN[LEAF_CAPE_MAX_GRIDS];              /* body-capsule slots per grid (the push counters' order); extras follow */
} leaf_cape_out;

typedef struct leaf_cape_counters  /* summed over the grids (GridClothCounters) and the strands (StreamerCounters), cumulative */
{
    leaf_u32 size;
    leaf_i32 steps;
    leaf_i32 gridSubsteps, gridSnaps, gridResetsJump, gridResetsNaN, gridCapPushes, gridFrontToBack, gridTetherClamps, gridGroundHits,
             gridLiftClamps, gridFrontClamps, gridHoldSteps, gridLeashClamps, gridLegHard, gridFlutterSteps, gridWindFlutterSteps, gridBad;
    leaf_i32 strandSubsteps, strandSnaps, strandNanResets, strandBadInputs, strandStretchClamps, strandBendClamps, strandRootClamps,
             strandCapPushes, strandGroundHits, strandHoldSteps;
    /* ABI 15 (an ABI 14 caller's size = LEAF_CAPE_COUNTERS_SIZE_V14 still works and gets the fields above) */
    leaf_i32 pushBody, pushPack, pushWeapon;   /* grid particle pushes by collider: body capsules / pack extras / weapon extras */
    leaf_i32 lyingSwitches;                    /* the cape frame went lying <-> upright */
    leaf_i32 inertiaFades;                     /* grid snaps faded out by the Inertia blend */
    leaf_i32 resets;                           /* leaf_cape_reset calls */
    leaf_i32 refusedNonFinite;                 /* palette steps refused for a non-finite body matrix */
} leaf_cape_counters;
enum { LEAF_CAPE_COUNTERS_SIZE_V14 = 112 };

LEAF_API void       LEAF_CALL leaf_cape_params_default(leaf_cape_params* out);
/* the cape mesh's own .skeleton bytes; only = one grid / chain name or NULL for all. NULL when no usable grid or chain. */
LEAF_API leaf_cape* LEAF_CALL leaf_cape_create(const unsigned char* skel, size_t skelLen, const char* only);
LEAF_API leaf_i32   LEAF_CALL leaf_cape_get_info(const leaf_cape* c, leaf_cape_info* out);
LEAF_API const char* LEAF_CALL leaf_cape_bone_name(const leaf_cape* c, leaf_i32 i);   /* NULL out of range */
LEAF_API leaf_i32   LEAF_CALL leaf_cape_bone_role(const leaf_cape* c, leaf_i32 i);    /* LEAF_CAPE_ROLE_*, or < 0 out of range */
/* bone i's bind transform, mesh space (8 floats as in leaf_cape_in.now) */
LEAF_API leaf_i32   LEAF_CALL leaf_cape_bind(const leaf_cape* c, leaf_i32 i, float* xf8);
/* One frame. bones (may be NULL): nBones x 14 floats - for every CELL and LINK bone: mesh position (3), mesh rotation (4), local position
 * (3), local rotation (4) (caperig::CellLocals / ChainLocals); other bones' rows are left as they are. p NULL = defaults.
 * LEAF_OK, LEAF_E_ARG, LEAF_E_FAULTED (the handle is then dead). */
LEAF_API leaf_i32   LEAF_CALL leaf_cape_step(leaf_cape* c, const leaf_cape_params* p, const leaf_cape_in* in, leaf_cape_out* out, float* bones, leaf_i32 nBones);
/* scene positions of grid g's particles (n = rows x cols x 3 floats) or chain h's links, after the last step: for leaf-dump */
LEAF_API leaf_i32   LEAF_CALL leaf_cape_grid_points(const leaf_cape* c, leaf_i32 g, float* xyz, leaf_i32 n);
LEAF_API leaf_i32   LEAF_CALL leaf_cape_chain_points(const leaf_cape* c, leaf_i32 h, float* xyz, leaf_i32 n);
LEAF_API leaf_i32   LEAF_CALL leaf_cape_get_counters(const leaf_cape* c, leaf_cape_counters* out);
LEAF_API void       LEAF_CALL leaf_cape_destroy(leaf_cape* c);

/* ---- ABI 15: the hand-rigged cape in the auto-rig driver's PALETTE form (W4's shape), and the plugin's Inertia fade on the cape.
 * leaf_cape_create_palette takes the cape's rig skeleton AND the body skeleton (every body-named rig bone must be in it, by name).
 * nb = the body skeleton's bone count, nc = the rig's non-body bones; cloth bone k = the k-th non-body rig bone in HANDLE order.
 * leaf_cape_step_palette: body = nb skin matrices (12 floats, Ogre rows, bind -> pose, as leaf_driver_step), out = nb + nc skin
 * matrices (the body's copied; then the non-body rig bones: cells / links solved, static bones following their parents). Inside:
 * the rig's body bones from the skin matrices, the shoulder line / pelvis / neck, the body capsules (beads::BodyCaps = the plugin's
 * BuildBodyCapsules, race scale kept per cape, no hull fit), the yoke on the pivot bone and below (BODY rigs whose grids share one
 * anchor; the factor is out.inflate), the extra bone capsules posed by their bones, then leaf_cape_step. The host keeps the coat
 * measure (hull fit), terrain and the wind source. The yoke's body-bone rows are NOT in out (they are the body's own handles on
 * Meitou): out.inflate > 1 tells the host. */
typedef struct leaf_cape_palette_in
{
    leaf_u32 size;
    float dt;                      /* game seconds (x the cloth speed cap); 0 = paused */
    float p[3], q[4], s;           /* the character's scene frame (as leaf_step_in): scene = p + q * (s * model) */
    float wind[3];                 /* WORLD wind push (scene units / s^2), no body-motion share */
    float capeWind;                /* CapeWind */
    float capeHold;                /* CapeHold, < 0 = auto */
    leaf_i32 packWorn, armourOn; float coat; leaf_i32 yokeListed;
    leaf_i32 ground; float groundY;            /* GroundCollision; groundY NaN = the feet (p.y) */
    leaf_i32 inBed;                            /* the floor 3 model units lower, as the beads */
    leaf_i32 useCaps;                          /* LegCollision */
    float bulkBody, bulkLegs, bulkBoots, bulkShirt; leaf_i32 bulkPack;   /* armour bulk for the body capsules (BulkFromWeight) */
    float thighRadius; leaf_i32 beadLayer;     /* LegThickness, BeadLayer (the capsules' rules) */
    float clock;
} leaf_cape_palette_in;

typedef struct leaf_cape_ini              /* the rest of the plugin's cape settings, from leaf_cape_params_from_ini */
{
    leaf_u32 size;
    float capeWind, capeHold; leaf_i32 inertia; float inertiaTime;
    leaf_i32 groundCollision, legCollision; float thighRadius; leaf_i32 beadLayer;
} leaf_cape_ini;

LEAF_API leaf_cape* LEAF_CALL leaf_cape_create_palette(const unsigned char* rigSkel, size_t rigLen, const unsigned char* bodySkel, size_t bodyLen);
/* nb / nc of a palette cape (both 0 for an ABI 14 cape); returns LEAF_OK */
LEAF_API leaf_i32 LEAF_CALL leaf_cape_palette_size(const leaf_cape* c, leaf_i32* nb, leaf_i32* nc);
/* the rig bone of cloth row k (0 .. nc-1), so the host can name it; < 0 out of range */
LEAF_API leaf_i32 LEAF_CALL leaf_cape_palette_bone(const leaf_cape* c, leaf_i32 k);
/* Settings.cpp on a COPY of LEAF.ini (it may write migrated keys): capestep::Params as the plugin's CapeParams() builds them, plus
 * the rest (ini may be NULL). liveliness 0..5 is written into the copy's Liveliness key first; -1 = the copy's own. Windows only. */
LEAF_API leaf_i32 LEAF_CALL leaf_cape_params_from_ini(const char* iniCopyPath, leaf_i32 liveliness, leaf_cape_params* params, leaf_cape_ini* ini);
/* the plugin's Inertia fade on the cape's grids (default on, 0.2 s, as Settings.h); also for ABI 14 capes */
LEAF_API leaf_i32 LEAF_CALL leaf_cape_set_inertia(leaf_cape* c, leaf_i32 on, float seconds);
/* pack / weapon capsules carried by body bones (leaf_bone_cap: bone = body skeleton index, ends in the model bind pose), added to the
 * grids last each palette step. All or nothing as leaf_driver_set_extra_caps (max 8; a refused one leaves the set empty). */
LEAF_API leaf_i32 LEAF_CALL leaf_cape_set_extra_caps(leaf_cape* c, const leaf_bone_cap* caps, leaf_i32 n);
/* one frame; info (may be NULL): as leaf_cape_step's out. LEAF_OK, LEAF_E_ARG, LEAF_E_REFUSED (non-finite body matrix: out
 * untouched), LEAF_E_FAULTED. */
LEAF_API leaf_i32 LEAF_CALL leaf_cape_step_palette(leaf_cape* c, const leaf_cape_params* p, const float* body, leaf_i32 nb, const leaf_cape_palette_in* in,
                                                   float* out, leaf_i32 nOut, leaf_cape_out* info);
/* everything back to rest at the next step (a teleport, a load) */
LEAF_API leaf_i32 LEAF_CALL leaf_cape_reset(leaf_cape* c);

/* ---- body extras (ABI 19; LEAF\src\GluteRig.h, LEAF be41856): where LEAF adds bones to a COPY of a body mesh and the copy's weights.
 * The glute region + blend and auto-tails (a rigid race tail found by its shape).
 * Extra bones are numbered from in->firstExtra: the two glute bones first (L, R) when glute is on, then the tail's bones (root .. tip). */
typedef struct leaf_bodyx_vw { leaf_i32 n; leaf_i32 bone[4]; float w[4]; } leaf_bodyx_vw;
typedef struct leaf_bodyx_in
{
    leaf_u32 size;                /* sizeof(leaf_bodyx_in) */
    leaf_i32 verts;               /* vertex count (all submeshes, in order) */
    const float* pos;             /* 3 per vertex, bind pose, model space */
    const leaf_bodyx_vw* vw;      /* per vertex, up to 4 weights */
    leaf_i32 triIndices;          /* index count (3 per triangle; may be 0) */
    const leaf_u32* tris;         /* into the vertices above */
    leaf_i32 bones;               /* body bone count */
    const char* const* names;     /* per bone */
    const float* bindPos;         /* 3 per bone, model space */
    const char* mesh;             /* the body mesh's file name (rigid shells: no tail) */
    leaf_i32 glute, tail;         /* 1 = wanted; glute 2 = wanted with the plateau blend ("Extra Boing", 2026-12-04; an older leafcore reads it as 1) */
    leaf_i32 firstExtra;          /* the handle of the first extra bone */
} leaf_bodyx_in;
#define LEAF_BODYX_TAIL_MAX 6
typedef struct leaf_bodyx_out
{
    leaf_u32 size;                /* sizeof(leaf_bodyx_out) */
    leaf_i32 glute;               /* 1: glute bones at firstExtra (L) and firstExtra + 1 (R) */
    leaf_i32 gluteL, gluteR;      /* scored vertices per side */
    float gluteBind[6];           /* L xyz, R xyz (model space) */
    leaf_i32 tail;                /* 1: tail bones at tailFirst .. tailFirst + tailBones - 1 (root first, the last is the tip) */
    leaf_i32 tailFirst, tailBones, tailAnchor, tailVerts, tailStub;
    float tailBind[3 * LEAF_BODYX_TAIL_MAX];
    float tailWidth, tailLength;
    leaf_i32 changed;             /* vertices whose weights changed */
    char gluteWhy[96], tailWhy[96];
} leaf_bodyx_out;
/* outVw: verts entries, the copy's weights (unchanged vertices copied). LEAF_OK (glute / tail may each be 0 with a why), or LEAF_E_ARG. */
LEAF_API leaf_i32 LEAF_CALL leaf_bodyx_build(const leaf_bodyx_in* in, leaf_bodyx_out* out, leaf_bodyx_vw* outVw);

/* ---- ABI 20 (2026-11-28, PZA's Valkyrie Harness): leaf.json on a hand-rig cape's grids.
 * The feel (stiffness / looseness / max_swing / gravity / wind_drag, LEAF_FEEL_* in has) goes on top of the step's params for
 * that grid only (CapeStep.h ApplyFeel). The spread turns a BODY grid's targets about its pin line toward dir (model space) by an
 * amount the wearer's ground speed drives: 0 below fromMps, 1 from fullMps, eased over easeS (one speed measure per cape: the
 * last grid set with spread gives fromMps / fullMps / easeS); while open the grid's hold moves toward holdSpread.
 * leaf_cape_set_grid(c, g, NULL) clears grid g; g = -1 sets / clears every grid. A spread that MakeSpread refuses (a LOCAL grid,
 * a zero dir) returns LEAF_E_FAILED with the reason (leaf_last_error) and leaves the grid's feel set. */
enum { LEAF_FEEL_STIFF = 1, LEAF_FEEL_LOOSE = 2, LEAF_FEEL_DRAG = 4, LEAF_FEEL_SWING = 8, LEAF_FEEL_GRAVITY = 16 };
typedef struct leaf_cape_grid_cfg
{
    leaf_u32 size;
    leaf_u32 has;                       /* LEAF_FEEL_* */
    float stiffness, looseness, windDrag, maxSwing, gravity;
    leaf_i32 spread;                    /* 1: this grid spreads toward dir */
    float dir[3];
    float holdSpread;                   /* the hold while fully open (0..1, default 0.5) */
    float fromMps, fullMps, easeS;      /* the cape's spread speeds (m/s) and ease (s) */
} leaf_cape_grid_cfg;
LEAF_API const char* LEAF_CALL leaf_cape_grid_name(const leaf_cape* c, leaf_i32 g);   /* NULL out of range */
LEAF_API leaf_i32 LEAF_CALL leaf_cape_set_grid(leaf_cape* c, leaf_i32 g, const leaf_cape_grid_cfg* cfg);
/* out3: the spread amount (0..1), the measured ground speed (m/s), grid g's full turn in degrees (0 when g does not spread) */
LEAF_API leaf_i32 LEAF_CALL leaf_cape_spread_state(const leaf_cape* c, leaf_i32 g, float* out3);

/* ---- ABI 21 (2026-11-29, PZA's Valkyrie Harness + WASD and Controller Support's flight): flight poses on a spreading grid.
 * leaf_cape_set_grid_flight(c, g, cfg): grid g (-1: every grid) gets its cruise / dive directions (model space; has* = 0: the pose
 * falls back, dive -> cruise -> the open pose) and the cape's flight spec (the last call wins); cfg NULL clears. The grid must
 * spread first (leaf_cape_set_grid with spread = 1; set_grid clears a grid's flight): else LEAF_E_FAILED with the reason.
 * leaf_cape_set_flight(c, mode, mps): the wearer's flight mode for the following steps (LEAF_FLY_*; anything else = ground) and
 * flight speed (m/s, fades the cruise beat). Not flying (LEAF_FLY_GROUND and the ease finished) the cape steps exactly as ABI 20.
 * leaf_cape_flight_state(c, out6): the weights ground / hover / cruise / dive, the beat (deg) and its rate (Hz). */
enum { LEAF_FLY_GROUND = 0, LEAF_FLY_HOVER = 1, LEAF_FLY_CRUISE = 2, LEAF_FLY_DIVE = 3, LEAF_FLY_GLIDE = 4 };   /* GLIDE: ABI 22 (the cruise pose, no beat) */
typedef struct leaf_cape_flight_cfg
{
    leaf_u32 size;
    leaf_i32 hasCruise, hasDive;
    float cruise[3], dive[3];           /* the long axis' direction in each pose (model space) */
    float easeS;                        /* pose changes, both ways (s, default 0.3) */
    float hoverHz, hoverDeg;            /* the hover beat (default 4 Hz x 25 deg; capped 6 Hz, 45 deg) */
    float cruiseHz, cruiseDeg;          /* the cruise beat (default 2 Hz x 8 deg) */
    float fadeFromMps, fadeToMps;       /* the cruise beat fades out between these flight speeds (default 10 .. 20 m/s) */
} leaf_cape_flight_cfg;
LEAF_API leaf_i32 LEAF_CALL leaf_cape_set_grid_flight(leaf_cape* c, leaf_i32 g, const leaf_cape_flight_cfg* cfg);
LEAF_API leaf_i32 LEAF_CALL leaf_cape_set_flight(leaf_cape* c, leaf_i32 mode, float mps);
LEAF_API leaf_i32 LEAF_CALL leaf_cape_flight_state(const leaf_cape* c, float* out6);

/* ---- ABI 23 (2026-11-30): the air of flight for ANY cape or cloth (the user: in flight a LEAF cape "droops down due to gravity").
 * While the wearer flies or glides, leaf_flight_air returns a WORLD wind push (scene units / s^2) against the wearer's motion for the
 * host to add to the step's wind input (leaf_cape_palette_in.wind / leaf_step_in.wind): 0.2 x speed^2 m/s^2 (k), capped at 4 g
 * (capG), 3D (a dive lifts the cloth), eased in and out over 0.4 s (easeS). The velocity is measured from p (the wearer's scene
 * position) per call; mps = the host's flight speed (< 0: the measured one); upm = scene units per metre (10 x the node scale);
 * fwd = the wearer's forward in the scene (the air comes from there when p does not move with the flight); dt = game seconds since
 * the last call (0 = paused: the last push again). k / capG / easeS <= 0 = the defaults. The caller owns one track per wearer
 * (zeroed, size set). Not flying and eased out: (0, 0, 0). */
typedef struct leaf_flight_air_track
{
    leaf_u32 size;
    leaf_i32 have;
    float last[3], vel[3], push[3];     /* the last position, the smoothed velocity (m/s), the last push */
    float weight;                       /* 0..1: how far into flight */
    leaf_i32 teleports, steps;
} leaf_flight_air_track;
typedef struct leaf_flight_air_in
{
    leaf_u32 size;
    float p[3], fwd[3];
    leaf_i32 flying;
    float mps, upm, dt;
    float k, capG, easeS;
} leaf_flight_air_in;
LEAF_API leaf_i32 LEAF_CALL leaf_flight_air(leaf_flight_air_track* t, const leaf_flight_air_in* in, float* out3);

/* ---- ABI 24 (2026-11-30): a light sway for a rigid sail (WASD's glider canopy, a Meitou bone mesh): out3 = pitch, roll and a
 * trailing-edge flutter in degrees (at most 4 / 3 / 12), from the air speed and the world's wind (m/s); dt = game seconds since the
 * last call (0 = the last angles again). Still air: still. The caller owns one track per sail (zeroed, size set). */
typedef struct leaf_sail_track
{
    leaf_u32 size;
    float phase[7];
    float pitch, roll, edgeAmp, edge;
    leaf_i32 steps;
} leaf_sail_track;
typedef struct leaf_sail_in { leaf_u32 size; float air, wind, dt; } leaf_sail_in;
LEAF_API leaf_i32 LEAF_CALL leaf_sail_sway(leaf_sail_track* t, const leaf_sail_in* in, float* out3);

/* ---- ABI 26 (2026-12-01): Meitou-only XPBD + aerodynamic cloth solver for hand-rigged capes (XpbdCloth.h).
 * Default is LEAF_SOLVER_LEGACY (0: GridCloth, bit-exact plugin / .lrec parity). Calling leaf_cape_set_solver(c, LEAF_SOLVER_XPBD, xp)
 * switches the cape's grids to XpbdCloth (xp NULL = defaults); switching resets the grids cleanly so Inertia fades the transition.
 * Chains / strands on the cape keep Streamer.h. */
enum { LEAF_SOLVER_LEGACY = 0, LEAF_SOLVER_XPBD = 1 };
typedef struct leaf_xpbd_params
{
    leaf_u32 size;
    float stretchComp, shearComp, bendComp, hemLoose;
    float strainDamp, globalDamp;
    float fabricDensity, airDensity, dragCoeff, liftCoeff;
    float gustAmp, gustHz, maxAirSpeed;
    float linInertia, angInertia, centrifugal;
    float particleRadius, maxStretch, capFriction;
    leaf_i32 virtualParticles;
    leaf_i32 substeps, iterations, maxSubsteps;
    float maxStep, resetDistance;
} leaf_xpbd_params;
LEAF_API void     LEAF_CALL leaf_xpbd_params_default(leaf_xpbd_params* out);
LEAF_API leaf_i32 LEAF_CALL leaf_cape_set_solver(leaf_cape* c, leaf_i32 solver, const leaf_xpbd_params* xp);
LEAF_API leaf_i32 LEAF_CALL leaf_cape_get_solver(const leaf_cape* c);
/* ABI 31: hero folds, 0 = off (default, the cloth is bit-identical to ABI 30) .. 1. Long folds down the cape's back sheets, deepest at
 * the hem; LEAF_SOLVER_XPBD only, never on front panels, wraps, spreading wings or sheets under five columns.
 * leaf_cape_get_folds: *waves = the folds of the sheet that has the most (0 = none can), *hem = its hem's fold depth now (rms / width). */
LEAF_API leaf_i32 LEAF_CALL leaf_cape_set_folds(leaf_cape* c, float strength);
LEAF_API leaf_i32 LEAF_CALL leaf_cape_get_folds(const leaf_cape* c, leaf_i32* waves, float* hem);


#ifdef __cplusplus
}
#endif
#endif
