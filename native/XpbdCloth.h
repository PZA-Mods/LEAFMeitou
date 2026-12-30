// XpbdCloth.h - Meitou-only XPBD + NvCloth-style aerodynamic cloth solver. Author: PZA. Licence: GPLv3 or later.
//
// Clean-room C++17 (VS2022 x64), zero external dependencies (reuses leaf::V3 / leaf::Capsule from LEAF/src/ChainSim.h).
// Designed for LEAFMeitou/native/leafcore.dll; thread-safe per instance (no globals), zero per-step heap allocations.
//
// Core features:
//   1. Extended Position Based Dynamics (XPBD) with physical compliance (alpha / h^2) and small substeps:
//      stretch stays rock-solid while bend/shear remain frame-rate and substep-count independent.
//   2. Per-triangle aerodynamic drag + lift (winding-invariant BAC-CAB formulation) driven by relative air velocity
//      (world wind - particle velocity + subtle spatial gust turbulence): real billowing and ripples without fake sine waves.
//   3. Local-space reference frame with scaled linear, angular and centrifugal inertia (NvCloth-style):
//      smooth sprint lag, sweeping turn flare without pretzel-twisting, and stable flight/dive behaviour.
//   4. Tapered capsules + tangential Coulomb friction + optional virtual collision particles (triangle centroids)
//      so coarse 6x7 cape grids drape cleanly over packs and limbs without mid-triangle poking.
//   5. Skinned shape hold (SetTargets), pin tethers, ground plane, and full NaN/teleport guards.
#pragma once

#include <math.h>
#include <string.h>
#include "ChainSim.h"   // leaf::V3, leaf::Dot, leaf::Len, leaf::Norm, leaf::Capsule

namespace leaf
{
    inline V3 Cross(const V3& a, const V3& b)
    {
        return V3(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
    }

    struct TaperedCapsule
    {
        V3    a, b;
        float ra, rb;
        bool  hard;       // true: full push-out (e.g. legs/arms), false: soft/drapeable
        bool  backPush;   // true: for back capes, keep particles on the back side of the axis
        bool  over;       // true: the cape lies OVER it (a sword, a pack, clothes): pushes only along the back direction, never in towards the body
        TaperedCapsule() : a(0, 0, 0), b(0, 0, 0), ra(0), rb(0), hard(false), backPush(false), over(false) {}
        static TaperedCapsule FromUniform(const Capsule& c, bool isHard = false, bool isBackPush = false)
        {
            TaperedCapsule t; t.a = c.a; t.b = c.b; t.ra = c.r; t.rb = c.r; t.hard = isHard; t.backPush = isBackPush;
            return t;
        }
    };

    struct XpbdClothParams
    {
        int   cols, rows;          // particles across / down (row 0 = pins); 2..MAX_COLS, 2..MAX_ROWS
        bool  wrapCols;            // true = cylindrical wrap (column cols-1 links to column 0)
        float unitsPerMetre;       // 10.0f for Kenshi/Meitou model & scene units
        float gravity;             // world units / s^2 (positive = down; 98.1 = 9.81 m/s^2)

        // XPBD compliance (m / N scaled; 0 = rigid, larger = softer; frame-rate & substep independent)
        float stretchComp;         // structural links (near 0 = inextensible)
        float shearComp;           // diagonal links
        float bendComp;            // 2-hop bending links
        float hemLoose;            // 0..1: increases bend compliance toward the hem
        float strainDamp;          // 0..1: internal edge relative-velocity damping per 1/60 s
        float globalDamp;          // 0..1: light velocity damping per 1/60 s

        // Per-triangle aerodynamics (NvCloth / Helldivers-style billowing)
        float fabricDensity;       // kg / m^2 (typical heavy cape ~ 0.25..0.40)
        float airDensity;          // kg / m^3 (standard air = 1.225)
        float dragCoeff;           // normal-projected drag C_d
        float liftCoeff;           // perpendicular lift C_l (drives natural ripples & billow)
        float gustAmp;             // 0..1: subtle spatial turbulence fraction of airspeed
        float gustHz;              // Hz of spatial gust wave
        float maxAirSpeed;         // world units / s cap for flight/dive stability

        // Local-space inertia scaling (NvCloth-style)
        float linInertia;          // 0..1: 1 = full world-space lag, 0 = rides rigidly with pins
        float angInertia;          // 0..1: 1 = full world-space spin lag, 0 = rotates with shoulders (no pretzel)
        float centrifugal;         // 0..1: outward flare during spins

        // Collision, tethers, stepping
        float particleRadius;      // collision radius (world units)
        float maxStretch;          // pin tether limit >= 1.0 (e.g. 1.08)
        float capFriction;         // 0..1: tangential friction on capsule contact
        bool  virtualParticles;    // true: collide triangle centroids against capsules too
        int   substeps;            // target substeps per frame (default 4, small-steps XPBD)
        int   iterations;          // constraint iterations per substep (default 2)
        float maxStep;             // max seconds per substep (default 1/240)
        int   maxSubsteps;         // hard cap per Step()
        float resetDistance;       // pin jump > this snaps cloth to rest
        float folds;               // 0 = off. Hero folds (2026-12-26): lengthwise folds, deepest at the hem, 0..1 (see ApplyFolds)

        float flutter;             // 0 = off. The Legacy solver's travelling flutter (its flutter x gain), brought here 2026-12-26
        float flutterHz;           // its frequency at a run
        float maxTwist;            // degrees, 0 = off: how far the hem may turn against the shoulders (leaf.json "max_swing"; the rows above it by their share)

        XpbdClothParams()
            : cols(6), rows(7), wrapCols(false), unitsPerMetre(10.0f), gravity(98.1f),
              stretchComp(1e-5f), shearComp(1.8e-3f), bendComp(1.4e-2f), hemLoose(0.85f),
              strainDamp(0.06f), globalDamp(0.012f),
              fabricDensity(0.22f), airDensity(1.225f), dragCoeff(0.85f), liftCoeff(0.90f),
              gustAmp(0.28f), gustHz(2.6f), maxAirSpeed(250.0f),
              linInertia(0.78f), angInertia(0.45f), centrifugal(0.50f),
              particleRadius(0.30f), maxStretch(1.08f), capFriction(0.35f), virtualParticles(true),
              substeps(4), iterations(2), maxStep(1.0f / 240.0f), maxSubsteps(24), resetDistance(50.0f), folds(0.0f), flutter(0.0f), flutterHz(2.5f), maxTwist(0.0f) {}   // 24: dt 0.1 at 1/240 (5x game speed keeps its small steps)
    };

    enum { XPBD_MAX_CAPS = 40 };   // the body's (at most 24) and the host's extras (at most 14: pack, weapons, clothes)

    struct XpbdClothCounters
    {
        long steps, substeps, snaps, resetsJump, resetsNaN;
        long capPushes, virtualPushes, frontToBack, tetherClamps, groundHits, holdSteps;
        long badPins, badColliders, badInit, badTargets;
        long flutterSteps, twistFixes;                           // substeps the travelling flutter pushed
        long unloops;                                // looped round the neck: glided back
        long foldSteps;                              // substeps the hero folds shaped the cloth
        long capsDropped;                            // shapes that found no room (XPBD_MAX_CAPS)
        long pushBySlot[XPBD_MAX_CAPS];
        XpbdClothCounters() { Reset(); }
        void Reset() { memset(this, 0, sizeof(*this)); }
    };

    class XpbdCloth
    {
    public:
        enum { MAX_COLS = 12, MAX_ROWS = 14, MAX_N = MAX_COLS * MAX_ROWS, MAX_CAPS = XPBD_MAX_CAPS,
               MAX_LINKS = MAX_N * 8, MAX_TRIS = MAX_COLS * (MAX_ROWS - 1) * 2 };

        XpbdCloth()
            : m_n(0), m_numLinks(0), m_numTris(0), m_numCaps(0), m_valid(false), m_pinsSet(false),
              m_tgtSet(false), m_hasGround(false), m_groundY(0.0f), m_backCape(true), m_leash(-1.0f),
              m_windVel(0, 0, 0), m_time(0.0f), m_frameValid(false),
              m_framePos(0, 0, 0), m_frameRight(1, 0, 0), m_frameUp(0, 1, 0), m_frameBack(0, 0, -1),
              m_back(0, 0, -1), m_foldPhase(0.0f), m_foldAir(0.0f), m_foldRest(0.0f), m_flutPhase(0.0f), m_flutWind(0.0f), m_flutSpeed(0.0f), m_flutVel(0, 0, 0), m_overMost(0.0f), m_overLag(0, 0, 0), m_overOff(false), m_loopT(0.0f), m_glideT(0.0f) { for (int i = 0; i < MAX_N; ++i) m_overRub[i] = 0.0f; }

        void Init(const XpbdClothParams& p, const V3* rest)
        {
            m_p = p;
            m_n = 0; m_numLinks = 0; m_numTris = 0; m_valid = false; m_pinsSet = false;
            m_tgtSet = false; m_frameValid = false; m_time = 0.0f; m_foldPhase = 0.0f; m_foldAir = 0.0f; m_foldRest = 0.0f; m_flutPhase = 0.0f; m_flutVel = V3(0, 0, 0);

            if (!rest || m_p.cols < 2 || m_p.cols > MAX_COLS || m_p.rows < 2 || m_p.rows > MAX_ROWS) { ++n.badInit; return; }
            for (int i = 0; i < m_p.cols * m_p.rows; ++i)
                if (!Finite(rest[i])) { ++n.badInit; return; }

            SanitizeParams();

            m_n = m_p.cols * m_p.rows;
            for (int i = 0; i < m_n; ++i)
            {
                m_rest[i] = rest[i];
                m_pos[i]  = rest[i];
                m_prev[i] = rest[i];
                m_vel[i]  = V3(0, 0, 0);
                m_invMass[i] = 0.0f;
            }

            // Build triangles (2 per quad) and accumulate physical area-weighted particle masses
            float mass[MAX_N];
            for (int i = 0; i < m_n; ++i) mass[i] = 0.0f;
            const float upm = m_p.unitsPerMetre;
            const float invUpm2 = 1.0f / (upm * upm);

            const int colQuads = (m_p.wrapCols && m_p.cols >= 3) ? m_p.cols : (m_p.cols - 1);
            for (int r = 0; r < m_p.rows - 1; ++r)
            {
                for (int c = 0; c < colQuads; ++c)
                {
                    const int c1 = (c + 1) % m_p.cols;
                    const int i00 = Idx(r, c),     i01 = Idx(r, c1);
                    const int i10 = Idx(r + 1, c), i11 = Idx(r + 1, c1);
                    AddTri(i00, i10, i11, mass, invUpm2);
                    AddTri(i00, i11, i01, mass, invUpm2);
                }
            }

            // Row 0 is pinned (invMass = 0); free particles get 1 / mass (clamped for degenerate tris)
            const float minMass = 0.002f;
            for (int i = m_p.cols; i < m_n; ++i)
            {
                const float m = mass[i] > minMass ? mass[i] : minMass;
                m_invMass[i] = 1.0f / m;
            }

            // Build XPBD links: kind 0 = structural, 1 = bend (2-hop), 2 = shear (diagonal)
            for (int r = 0; r < m_p.rows; ++r)
            {
                for (int c = 0; c < m_p.cols; ++c)
                {
                    const int i = Idx(r, c);
                    if (c + 1 < m_p.cols) AddLink(i, Idx(r, c + 1), 0);
                    else if (m_p.wrapCols && m_p.cols >= 3) AddLink(i, Idx(r, 0), 0);
                    if (r + 1 < m_p.rows) AddLink(i, Idx(r + 1, c), 0);

                    if (c + 1 < m_p.cols && r + 1 < m_p.rows)
                    {
                        AddLink(i, Idx(r + 1, c + 1), 2);
                        AddLink(Idx(r, c + 1), Idx(r + 1, c), 2);
                    }
                    else if (m_p.wrapCols && m_p.cols >= 3 && r + 1 < m_p.rows)
                    {
                        AddLink(i, Idx(r + 1, 0), 2);
                        AddLink(Idx(r, 0), Idx(r + 1, c), 2);
                    }

                    if (c + 2 < m_p.cols) AddLink(i, Idx(r, c + 2), 1);
                    else if (m_p.wrapCols && m_p.cols >= 4) AddLink(i, Idx(r, (c + 2) % m_p.cols), 1);
                    if (r + 2 < m_p.rows) AddLink(i, Idx(r + 2, c), 1);
                }
            }

            // Pin tethers (rest distance from each particle to its column's pin)
            for (int r = 0; r < m_p.rows; ++r)
                for (int c = 0; c < m_p.cols; ++c)
                    m_tether[Idx(r, c)] = Len(m_rest[Idx(r, c)] - m_rest[Idx(0, c)]);
            FoldRest();
        }

        void SetParams(const XpbdClothParams& p)
        {
            const int oldC = m_p.cols, oldR = m_p.rows;
            const bool oldW = m_p.wrapCols;
            m_p = p;
            m_p.cols = oldC; m_p.rows = oldR; m_p.wrapCols = oldW;
            SanitizeParams();
            FoldRest();
        }

        // Row-0 pin targets in scene space (length = cols). `back` = unit vector pointing behind the character.
        void SetPins(const V3* pins, const V3& back)
        {
            if (!pins || m_n == 0) { ++n.badPins; return; }
            for (int c = 0; c < m_p.cols; ++c)
                if (!Finite(pins[c])) { ++n.badPins; return; }
            if (Finite(back) && Len(back) > 1e-4f) m_back = Norm(back, V3(0, 0, -1));

            if (!m_pinsSet)
            {
                for (int c = 0; c < m_p.cols; ++c) { m_pinPrev[c] = pins[c]; m_pin[c] = pins[c]; }
                m_pinsSet = true;
                SnapToRest();
            }
            else
            {
                float maxJump = 0.0f;
                for (int c = 0; c < m_p.cols; ++c)
                {
                    const float d = Len(pins[c] - m_pin[c]);
                    if (d > maxJump) maxJump = d;
                }
                for (int c = 0; c < m_p.cols; ++c) { m_pinPrev[c] = m_pin[c]; m_pin[c] = pins[c]; }
                if (maxJump > m_p.resetDistance)
                {
                    ++n.resetsJump;
                    SnapToRest();
                }
            }
        }

        // World wind velocity (world units / s, scene space). Aerodynamics computes v_air = windVel - v_particle.
        void SetWindVelocity(const V3& windVel)
        {
            if (Finite(windVel)) m_windVel = windVel;
        }

        // Optional skinned shape-hold targets (length = cols * rows) and per-particle pull (0..1 per 1/60 s).
        // the wind's push on the cloth, units/s^2: what the flutter is driven by standing still
        void SetFlutterWind(float push) { m_flutWind = (push > 0.0f && push < 1e6f) ? push : 0.0f; }

        void SetTargets(const V3* targets, const float* pull)
        {
            if (!targets || !pull || m_n == 0) { m_tgtSet = false; return; }
            for (int i = 0; i < m_n; ++i)
                if (!Finite(targets[i]) || !(pull[i] == pull[i])) { ++n.badTargets; return; }
            for (int i = 0; i < m_n; ++i)
            {
                m_tgtPrev[i] = m_tgtSet ? m_tgt[i] : targets[i];
                m_tgt[i]     = targets[i];
                m_pull[i]    = Clamp01(pull[i]);
            }
            m_tgtSet = true;
        }

        void SetBackCape(bool on) { m_backCape = on; }
        void SetLeash(float dist) { m_leash = (dist == dist && dist > 0.0f) ? dist : -1.0f; }
        void SetGround(bool on, float y) { m_hasGround = on && (y == y && fabsf(y) < 1e9f); m_groundY = m_hasGround ? y : 0.0f; }

        void ClearColliders() { m_numCaps = 0; }
        void AddCollider(const TaperedCapsule& c)
        {
            if (m_numCaps >= MAX_CAPS) { ++n.capsDropped; return; }
            if (!Finite(c.a) || !Finite(c.b) || !(c.ra >= 0.0f && c.ra < 1e4f) || !(c.rb >= 0.0f && c.rb < 1e4f) || (c.ra <= 0.0f && c.rb <= 0.0f))
            {
                ++n.badColliders;
                return;
            }
            CapEntry& e = m_caps[m_numCaps++];
            e.c = c;
            e.ab = c.b - c.a;
            e.den = Dot(e.ab, e.ab);
            e.rMax = c.ra > c.rb ? c.ra : c.rb;
            e.lo = V3(c.a.x < c.b.x ? c.a.x : c.b.x, c.a.y < c.b.y ? c.a.y : c.b.y, c.a.z < c.b.z ? c.a.z : c.b.z);
            e.hi = V3(c.a.x > c.b.x ? c.a.x : c.b.x, c.a.y > c.b.y ? c.a.y : c.b.y, c.a.z > c.b.z ? c.a.z : c.b.z);
        }
        void AddCollider(const Capsule& c, bool hard = false, bool backPush = false)
        {
            AddCollider(TaperedCapsule::FromUniform(c, hard, backPush));
        }
        // something worn under a back cape (2026-12-26): see TaperedCapsule::over
        void AddOver(const Capsule& c) { TaperedCapsule t = TaperedCapsule::FromUniform(c); t.over = true; AddCollider(t); }

        void SnapToRest()
        {
            if (m_n == 0) return;
            ++n.snaps;
            // Place free particles along the rest offsets relative to each column's pin (hanging down along -Y)
            for (int r = 0; r < m_p.rows; ++r)
            {
                for (int c = 0; c < m_p.cols; ++c)
                {
                    const int i = Idx(r, c);
                    if (m_pinsSet)
                    {
                        const V3 restOff = m_rest[i] - m_rest[Idx(0, c)];
                        m_pos[i] = m_pin[c] + restOff;
                    }
                    else
                    {
                        m_pos[i] = m_rest[i];
                    }
                    m_prev[i] = m_pos[i];
                    m_vel[i]  = V3(0, 0, 0);
                }
            }
            if (m_pinsSet)
            {
                for (int c = 0; c < m_p.cols; ++c) m_pinPrev[c] = m_pin[c];
                UpdateFrame(m_pin, m_framePos, m_frameRight, m_frameUp, m_frameBack);
                m_frameValid = true;
            }
            m_valid = true;
        }

        void Step(float dt)
        {
            if (m_n == 0 || !m_pinsSet) return;
            if (!(dt > 0.0f && dt < 10.0f)) return;
            if (dt > 0.1f) dt = 0.1f;
            if (!m_valid) SnapToRest();
            ++n.steps;

            int subs = m_p.substeps;
            const int minSubs = (int)ceilf(dt / m_p.maxStep);
            if (minSubs > subs) subs = minSubs;
            if (subs < 1) subs = 1;
            if (subs > m_p.maxSubsteps) subs = m_p.maxSubsteps;
            const float h = dt / (float)subs;
            const float invH = 1.0f / h;
            const float keepGlobal = powf(1.0f - Clamp01(m_p.globalDamp), h * 60.0f);
            const int waves = m_p.folds > 0.0f ? FoldWaves() : 0;
            if (waves > 0) { FoldAir(dt); FoldRest(); }
            const float flutter = m_p.flutter > 0.0f ? FlutterPush(dt) : 0.0f;
            const float strainK = m_p.strainDamp > 0.0f ? (1.0f - powf(1.0f - Clamp01(m_p.strainDamp), h * 60.0f)) : 0.0f;

            for (int s = 1; s <= subs; ++s)
            {
                ++n.substeps;
                m_time += h;
                const float t = (float)s / (float)subs;

                // 1. Interpolate row-0 pins and compute local reference frame motion
                V3 curPins[MAX_COLS];
                for (int c = 0; c < m_p.cols; ++c)
                {
                    curPins[c] = m_pinPrev[c] + (m_pin[c] - m_pinPrev[c]) * t;
                    m_pos[c]   = curPins[c];
                    m_prev[c]  = curPins[c];
                    m_vel[c]   = (m_pin[c] - m_pinPrev[c]) * (1.0f / dt);
                }

                V3 newPos, newR, newU, newB;
                UpdateFrame(curPins, newPos, newR, newU, newB);

                // 2. Local-space inertia carry (NvCloth-style linear + angular + centrifugal)
                V3 rotAxis(0, 1, 0);
                float rotAngle = 0.0f;
                V3 overStep(0, 0, 0);   // how far the body went this substep, as the cloth's own speed sees it
                if (m_frameValid)
                {
                    const V3 dPos = newPos - m_framePos;
                    const float linCarry = 1.0f - m_p.linInertia;
                    overStep = dPos * m_p.linInertia;

                    // Extract small rotation angle & axis from old frame -> new frame
                    ExtractSmallRotation(m_frameRight, m_frameUp, m_frameBack, newR, newU, newB, rotAxis, rotAngle);
                    const float angCarry = 1.0f - m_p.angInertia;
                    const float carryAngle = rotAngle * angCarry;
                    const bool doRot = fabsf(carryAngle) > 1e-6f;
                    const float cs = doRot ? cosf(carryAngle) : 1.0f;
                    const float sn = doRot ? sinf(carryAngle) : 0.0f;

                    // Centrifugal angular speed (clamped so sudden snaps don't explode)
                    float omega = fabsf(rotAngle) * invH;
                    if (omega > 12.0f) omega = 12.0f;
                    const float centScale = m_p.centrifugal * omega * omega;

                    for (int i = m_p.cols; i < m_n; ++i)
                    {
                        if (linCarry > 0.0f)
                            m_pos[i] += dPos * linCarry;

                        if (doRot)
                        {
                            const V3 rel = m_pos[i] - newPos;
                            m_pos[i] = newPos + RotateRodrigues(rel, rotAxis, cs, sn);
                            m_vel[i] = RotateRodrigues(m_vel[i], rotAxis, cs, sn);
                        }

                        if (centScale > 1e-4f)
                        {
                            const V3 rel = m_pos[i] - newPos;
                            const V3 radial = rel - rotAxis * Dot(rel, rotAxis);
                            m_vel[i] += radial * (centScale * h);
                        }
                    }
                }
                m_framePos = newPos; m_frameRight = newR; m_frameUp = newU; m_frameBack = newB;
                m_frameValid = true;

                // 3. Accumulate external accelerations: gravity + per-triangle aerodynamic lift & drag
                V3 accel[MAX_N];
                for (int i = m_p.cols; i < m_n; ++i)
                    accel[i] = V3(0, -m_p.gravity, 0);

                if (waves > 0)   // the hero's cape flies: at speed the air carries up to a quarter of the hem's weight
                    for (int i = m_p.cols; i < m_n; ++i) accel[i].y *= 1.0f - 0.25f * m_p.folds * m_foldAir * FoldGrow(i / m_p.cols);
                ApplyAerodynamics(accel);
                if (flutter > 1e-4f) ApplyFlutter(accel, flutter, h);
                if (waves > 0) ApplyFolds(waves, h);

                // 4. Symplectic Euler predict
                for (int i = m_p.cols; i < m_n; ++i)
                {
                    m_vel[i] = (m_vel[i] + accel[i] * h) * keepGlobal;
                    m_prev[i] = m_pos[i];
                    m_pos[i] += m_vel[i] * h;

                    if (m_tgtSet && m_pull[i] > 0.0f)
                    {
                        const V3 tg = m_tgtPrev[i] + (m_tgt[i] - m_tgtPrev[i]) * t;
                        m_pos[i] += (tg - m_pos[i]) * (1.0f - powf(1.0f - m_pull[i], h * 60.0f));
                    }
                }
                if (m_tgtSet) ++n.holdSteps;

                // 5. XPBD constraint solve (reset Lagrange multipliers per substep)
                for (int k = 0; k < m_numLinks; ++k) m_lambda[k] = 0.0f;

                const float invH2 = invH * invH;
                m_overOff = false;   // part of the cape thrown over the shoulder to the front: the things under it let go until it has slid back
                for (int i = m_p.cols; i < m_n && !m_overOff; ++i)
                {   // far in front, or in front and not hanging down (looped over the shoulder, round the neck)
                    const V3 at = m_pos[i] - m_framePos; const float front = -Dot(at, m_back);
                    m_overOff = front > 0.3f * m_p.unitsPerMetre || (front > 0.08f * m_p.unitsPerMetre && at.y > -0.4f * m_tether[i]);
                }
                m_overLag = V3(0, 0, 0);   // the shapes stand where the body is at the END of this step: move them back to this substep's shoulders
                for (int c = 0; c < m_p.cols; ++c) m_overLag += (curPins[c] - m_pin[c]) * (1.0f / (float)m_p.cols);
                for (int i = 0; i < m_n; ++i) m_overHit[i] = false;
                m_overMost = 6.0f * m_p.unitsPerMetre * h / (float)(m_p.iterations > 0 ? m_p.iterations : 1);   // at most 6 m/s out: a sword put away under the cape lifts it, no snap
                for (int it = 0; it < m_p.iterations; ++it)
                {
                    for (int k = 0; k < m_numLinks; ++k)
                        SolveLinkXpbd(k, invH2);

                    for (int i = m_p.cols; i < m_n; ++i)
                        CollideParticle(i);

                    if (m_p.virtualParticles && m_numCaps > 0)
                        CollideVirtualParticles();
                }

                if (m_p.maxTwist > 0.0f) Untwist(h);

                // 6. Hard bounds: leash, ground, pin tether
                for (int i = m_p.cols; i < m_n; ++i)
                {
                    if (m_hasGround)
                    {
                        const float minY = m_groundY + m_p.particleRadius;
                        if (m_pos[i].y < minY)
                        {
                            m_pos[i].y = minY;
                            ++n.groundHits;
                        }
                    }
                    if (m_leash > 0.0f && m_tgtSet)
                    {
                        const V3 tg = m_tgtPrev[i] + (m_tgt[i] - m_tgtPrev[i]) * t;
                        const V3 d = m_pos[i] - tg;
                        const float dl = Len(d);
                        if (dl > m_leash) m_pos[i] = tg + d * (m_leash / dl);
                    }
                    SolveTether(i);
                }

                // cloth lifted by something under it stays on it: the lift is no throw (at most 0.5 m/s away from the body is kept)
                for (int i = m_p.cols; i < m_n; ++i)
                {
                    m_overRub[i] = m_overHit[i] ? 1.0f : m_overRub[i] - 4.0f * h;
                    if (!(m_overRub[i] > 0.0f)) { m_overRub[i] = 0.0f; continue; }
                    const V3 rel = m_pos[i] - m_prev[i] - overStep;
                    const float away = Dot(rel, m_back), keep = 0.5f * m_p.unitsPerMetre * h, most = away > keep && m_overHit[i] ? keep : away;
                    const float rub = 1.0f - powf(1.0f - 0.6f * m_overRub[i], h * 60.0f);   // and it rubs on it: seams that pull the other way come to rest
                    m_prev[i] += m_back * (away - most) + (rel - m_back * (away - most)) * rub;
                }

                // 7. XPBD velocity recovery + internal strain damping
                for (int i = m_p.cols; i < m_n; ++i)
                    m_vel[i] = (m_pos[i] - m_prev[i]) * invH;

                if (strainK > 0.0f)
                    ApplyStrainDamping(strainK);
            }

            Unloop(dt);

            // NaN / Inf safety net
            for (int i = 0; i < m_n; ++i)
            {
                if (!Finite(m_pos[i]) || !Finite(m_vel[i]))
                {
                    ++n.resetsNaN;
                    SnapToRest();
                    break;
                }
            }
        }

        int       Cols()  const { return m_p.cols; }
        int       Rows()  const { return m_p.rows; }
        int       Count() const { return m_n; }
        int       NumColliders() const { return m_numCaps; }
        const V3& Pos(int r, int c) const { return m_pos[Idx(r, c)]; }
        const V3& Pos(int i) const { return m_pos[i]; }
        const V3& Vel(int i) const { return m_vel[i]; }
        float     RestTether(int i) const { return m_tether[i]; }

        XpbdClothCounters n;

        // How many hero folds this grid can carry: about four columns a fold; none on a wrap or under five columns
        int FoldWaves() const
        {
            if (m_n == 0 || m_p.wrapCols || m_p.cols < 5 || m_p.rows < 3) return 0;
            const int w = (int)((m_p.cols - 1) / 3.67f + 0.5f);
            return w < 1 ? 1 : w;
        }
        // The hem's fold depth now: rms distance of the last row from its own smooth curve, over its width (0 = flat)
        float HemFold() const
        {
            if (m_n == 0) return 0.0f;
            V3 k[3]; RowFit(m_p.rows - 1, k);
            float s = 0.0f;
            for (int c = 0; c < m_p.cols; ++c) { const V3 d = m_pos[Idx(m_p.rows - 1, c)] - RowAt(k, c); s += Dot(d, d); }
            const float w = Len(RowAt(k, m_p.cols - 1) - RowAt(k, 0));
            return w > 1e-4f ? sqrtf(s / (float)m_p.cols) / w : 0.0f;
        }

    private:
        struct Link { int a, b; float rest; int kind; float hem; float rest0; };   // rest0: the modelled length (rest = with the folds' spare cloth)
        struct Tri  { int a, b, c; float areaM2; };
        struct CapEntry { TaperedCapsule c; V3 ab, lo, hi; float den, rMax; };

        int Idx(int r, int c) const { return r * m_p.cols + c; }
        static float Clamp01(float v) { return v < 0.0f ? 0.0f : (v > 1.0f ? 1.0f : v); }
        static bool  Finite(const V3& v)
        {
            return v.x == v.x && v.y == v.y && v.z == v.z &&
                   fabsf(v.x) < 1e9f && fabsf(v.y) < 1e9f && fabsf(v.z) < 1e9f;
        }
        float HemWeight(int r) const
        {
            if (m_p.rows <= 2) return 0.0f;
            const float u = (float)r / (float)(m_p.rows - 1);
            return u * u;
        }

        void SanitizeParams()
        {
            if (!(m_p.unitsPerMetre > 0.01f && m_p.unitsPerMetre < 1e4f)) m_p.unitsPerMetre = 10.0f;
            if (!(m_p.gravity >= 0.0f && m_p.gravity < 1e5f)) m_p.gravity = 98.1f;
            if (!(m_p.stretchComp >= 0.0f)) m_p.stretchComp = 0.0f;
            if (!(m_p.shearComp   >= 0.0f)) m_p.shearComp   = 0.0f;
            if (!(m_p.bendComp    >= 0.0f)) m_p.bendComp    = 0.0f;
            m_p.hemLoose    = Clamp01(m_p.hemLoose);
            m_p.strainDamp  = Clamp01(m_p.strainDamp);
            m_p.globalDamp  = Clamp01(m_p.globalDamp);
            if (!(m_p.fabricDensity > 1e-4f)) m_p.fabricDensity = 0.30f;
            if (!(m_p.airDensity >= 0.0f))    m_p.airDensity = 0.0f;
            if (!(m_p.dragCoeff  >= 0.0f))    m_p.dragCoeff  = 0.0f;
            if (!(m_p.liftCoeff  >= 0.0f))    m_p.liftCoeff  = 0.0f;
            m_p.gustAmp     = Clamp01(m_p.gustAmp);
            if (!(m_p.gustHz >= 0.0f)) m_p.gustHz = 0.0f;
            if (!(m_p.maxAirSpeed > 0.0f)) m_p.maxAirSpeed = 250.0f;
            m_p.linInertia  = Clamp01(m_p.linInertia);
            m_p.angInertia  = Clamp01(m_p.angInertia);
            m_p.centrifugal = Clamp01(m_p.centrifugal);
            if (!(m_p.particleRadius >= 0.0f)) m_p.particleRadius = 0.3f;
            if (!(m_p.maxStretch >= 1.0f)) m_p.maxStretch = 1.0f;
            m_p.capFriction = Clamp01(m_p.capFriction);
            if (m_p.substeps < 1) m_p.substeps = 1;
            if (m_p.substeps > 16) m_p.substeps = 16;
            if (m_p.iterations < 1) m_p.iterations = 1;
            if (m_p.iterations > 16) m_p.iterations = 16;
            if (!(m_p.maxStep > 0.0005f)) m_p.maxStep = 1.0f / 240.0f;
            if (m_p.maxSubsteps < 1) m_p.maxSubsteps = 1;
            if (m_p.maxSubsteps > 32) m_p.maxSubsteps = 32;
            if (!(m_p.resetDistance > 0.1f)) m_p.resetDistance = 50.0f;
            m_p.folds = m_p.folds == m_p.folds ? Clamp01(m_p.folds) : 0.0f;
            m_p.flutter = (m_p.flutter > 0.0f) ? (m_p.flutter < 8.0f ? m_p.flutter : 8.0f) : 0.0f;
            if (!(m_p.flutterHz > 0.0f && m_p.flutterHz <= 20.0f)) m_p.flutterHz = 2.5f;
            if (!(m_p.maxTwist > 0.0f && m_p.maxTwist < 180.0f)) m_p.maxTwist = 0.0f;
        }

        void AddTri(int a, int b, int c, float* mass, float invUpm2)
        {
            if (m_numTris >= MAX_TRIS) return;
            const V3 cr = Cross(m_rest[b] - m_rest[a], m_rest[c] - m_rest[a]);
            const float areaM2 = 0.5f * Len(cr) * invUpm2;
            if (areaM2 < 1e-7f) return;
            Tri& tr = m_tris[m_numTris++];
            tr.a = a; tr.b = b; tr.c = c; tr.areaM2 = areaM2;
            const float m3 = (m_p.fabricDensity * areaM2) / 3.0f;
            mass[a] += m3; mass[b] += m3; mass[c] += m3;
        }

        void AddLink(int a, int b, int kind)
        {
            if (m_numLinks >= MAX_LINKS) return;
            const float d = Len(m_rest[b] - m_rest[a]);
            if (d < 1e-5f) return;
            Link& l = m_links[m_numLinks++];
            l.a = a; l.b = b; l.rest = d; l.rest0 = d; l.kind = kind;
            l.hem = HemWeight((a / m_p.cols + b / m_p.cols) / 2);
        }

        // Build orthonormal basis from the shoulder pin line + m_back
        void UpdateFrame(const V3* pins, V3& pos, V3& right, V3& up, V3& back) const
        {
            pos = V3(0, 0, 0);
            for (int c = 0; c < m_p.cols; ++c) pos += pins[c];
            pos = pos * (1.0f / (float)m_p.cols);

            V3 rVec = pins[m_p.cols - 1] - pins[0];
            if (Len(rVec) < 1e-4f) rVec = V3(1, 0, 0);
            right = Norm(rVec, V3(1, 0, 0));

            V3 bVec = m_back - right * Dot(m_back, right);
            if (Len(bVec) < 1e-4f)
            {
                V3 alt = fabsf(right.y) < 0.9f ? V3(0, 1, 0) : V3(0, 0, 1);
                bVec = Cross(right, alt);
            }
            back = Norm(bVec, V3(0, 0, -1));
            up   = Norm(Cross(back, right), V3(0, 1, 0));
        }

        static void ExtractSmallRotation(const V3& r0, const V3& u0, const V3& b0,
                                         const V3& r1, const V3& u1, const V3& b1,
                                         V3& axis, float& angle)
        {
            // Relative rotation dR = R1 * R0^T. Trace = 1 + 2 cos(theta); skew part gives 2 sin(theta) * axis.
            const float tr = Dot(r0, r1) + Dot(u0, u1) + Dot(b0, b1);
            float cs = 0.5f * (tr - 1.0f);
            if (cs >  1.0f) cs =  1.0f;
            if (cs < -1.0f) cs = -1.0f;
            const V3 skew = Cross(r0, r1) + Cross(u0, u1) + Cross(b0, b1);
            const float sn2 = Len(skew);
            if (sn2 < 1e-6f) { axis = V3(0, 1, 0); angle = 0.0f; return; }
            axis  = skew * (1.0f / sn2);
            angle = atan2f(0.5f * sn2, cs);
        }

        static V3 RotateRodrigues(const V3& v, const V3& k, float cs, float sn)
        {
            return v * cs + Cross(k, v) * sn + k * (Dot(k, v) * (1.0f - cs));
        }

        // Per-triangle aerodynamic drag + lift (winding-invariant)
        void ApplyAerodynamics(V3* accel) const
        {
            if (m_p.airDensity <= 0.0f || (m_p.dragCoeff <= 0.0f && m_p.liftCoeff <= 0.0f)) return;
            const float upm = m_p.unitsPerMetre;
            const float invUpm = 1.0f / upm;
            const float maxSpdMps = m_p.maxAirSpeed * invUpm;
            const float maxAeroAcc = 4.5f * (m_p.gravity > 1.0f ? m_p.gravity : 98.1f);
            const float halfRho = 0.5f * m_p.airDensity;
            const float wGust = 6.2831853f * m_p.gustHz;

            for (int t = 0; t < m_numTris; ++t)
            {
                const Tri& tr = m_tris[t];
                const V3& pa = m_pos[tr.a], &pb = m_pos[tr.b], &pc = m_pos[tr.c];
                const V3 cr = Cross(pb - pa, pc - pa);
                const float crLen = Len(cr);
                if (crLen < 1e-6f) continue;
                const V3 nrm = cr * (1.0f / crLen);
                const float areaM2 = 0.5f * crLen * (invUpm * invUpm);

                const V3 vTri = (m_vel[tr.a] + m_vel[tr.b] + m_vel[tr.c]) * (1.0f / 3.0f);
                V3 u = (m_windVel - vTri) * invUpm;   // airflow vector in m/s

                // Subtle spatially-varying gust turbulence along the cape so steady wind ripples naturally
                if (m_p.gustAmp > 0.0f)
                {
                    const float spd0 = Len(u);
                    if (spd0 > 0.2f)
                    {
                        const float phase = wGust * m_time - 0.35f * (float)(tr.a / m_p.cols) + 0.55f * (float)(tr.a % m_p.cols);
                        const float gWave = m_p.gustAmp * sinf(phase) * cosf(0.61f * phase + 1.1f);
                        u += nrm * (spd0 * gWave);
                    }
                }

                float spd = Len(u);
                if (spd < 1e-4f) continue;
                if (spd > maxSpdMps) { u = u * (maxSpdMps / spd); spd = maxSpdMps; }
                const V3 uHat = u * (1.0f / spd);

                const float cn = Dot(nrm, uHat);
                const float qA = halfRho * spd * spd * areaM2;

                // Drag: pushes with airflow, scaled by |n . u|
                V3 force = uHat * (qA * m_p.dragCoeff * fabsf(cn));
                // Lift: perpendicular to airflow, winding-invariant (cn * (n - cn * uHat))
                if (m_p.liftCoeff > 0.0f)
                {
                    const V3 liftDir = nrm - uHat * cn;
                    force += liftDir * (qA * m_p.liftCoeff * cn);
                }

                // Distribute 1/3 force to each vertex (convert N/kg -> world units/s^2 via * upm)
                const V3 f3 = force * (upm / 3.0f);
                const int verts[3] = { tr.a, tr.b, tr.c };
                for (int j = 0; j < 3; ++j)
                {
                    const int vi = verts[j];
                    const float w = m_invMass[vi];
                    if (w <= 0.0f) continue;
                    V3 da = f3 * w;
                    const float dal = Len(da);
                    if (dal > maxAeroAcc) da = da * (maxAeroAcc / dal);
                    accel[vi] += da;
                }
            }
        }

        // ---- The Legacy solver's flutter (GridCloth, 2026-11-15; missing here until the user asked on 2026-12-26 why capes no longer
        // flutter): a wave that travels down the cloth along its own normal, growing toward the hem, from the wearer's speed or the wind.
        float FlutterPush(float dt)
        {
            V3 v(0, 0, 0);
            for (int c = 0; c < m_p.cols; ++c) v += m_pin[c] - m_pinPrev[c];
            v = v * (1.0f / ((float)m_p.cols * dt));
            m_flutVel += (v - m_flutVel) * (1.0f - expf(-dt / 0.25f));
            const float g = m_p.gravity > 1e-3f ? m_p.gravity : 98.1f, sw = m_flutWind / g;
            float sf = Len(m_flutVel) / (0.6f * g);
            if (sw > sf) sf = sw;
            if (!(sf <= 1.5f)) sf = 1.5f;
            m_flutSpeed = sf;
            // at 5x game speed or a few frames a second the wave outruns the picture and only buzzes: full to 30 steps a second, none under 14
            float seen = (0.07f - dt) / (0.07f - 1.0f / 30.0f); seen = Clamp01(seen);
            if (!(seen > 0.0f)) return 0.0f;
            // one and a half waves down the cloth need rows to show them: a banner under five columns or four rows only whips, so it stays as it was
            const float fine = Clamp01(((float)m_p.rows - 3.0f) / 9.0f) * Clamp01((float)m_p.cols / 8.0f);
            if (m_p.cols < 5 || m_p.rows < 4) return 0.0f;
            const float s2 = 2.2f * sf * sf;   // this solver's air damps a small wave harder than Legacy: as much flutter at a run, the same most
            const float still = sw < 1.0f ? 1.0f - sw : 0.0f;   // running in still air the stream pulls the cape straight: twice the push there
            return m_p.flutter * (s2 < 2.25f ? s2 : 2.25f) * (1.0f + still) * seen * fine * g;
        }
        void ApplyFlutter(V3* accel, float push, float h)
        {
            m_flutPhase += 6.2831853f * m_p.flutterHz * m_flutSpeed * h;
            if (!(m_flutPhase < 6283.1853f)) m_flutPhase = 0.0f;
            const int C = m_p.cols, R = m_p.rows;
            for (int r = 1; r < R; ++r)
            {
                const float fr = (float)r / (float)(R - 1);
                float x = (fr - 0.33f) / 0.67f; if (x <= 0.0f) continue; if (x > 1.0f) x = 1.0f;
                const float w = x * x * (3.0f - 2.0f * x);
                for (int c = 0; c < C; ++c)
                {
                    const V3 across = m_pos[Idx(r, c < C - 1 ? c + 1 : c)] - m_pos[Idx(r, c > 0 ? c - 1 : c)];
                    const V3 down = m_pos[Idx(r < R - 1 ? r + 1 : r, c)] - m_pos[Idx(r - 1, c)];
                    accel[Idx(r, c)] += Norm(Cross(across, down), m_back) * (push * w * sinf(6.2831853f * 1.5f * fr - m_flutPhase + 0.5f * (float)c));
                }
            }
            ++n.flutterSteps;
        }

        // ---- Hero folds (2026-12-26, the user: a comic-book cape's long folds and scalloped hem). Lengthwise folds that start flat at
        // the shoulders and are deepest at the hem. Two parts: spare cloth (the rows get wider toward the hem than they are modelled,
        // or the links would pull every fold flat), and a pull of each row toward its OWN smooth curve plus a slowly drifting wave.
        // The pull is taken relative to the row and its average removed, and it moves pos and prev alike: it shapes the
        // cloth and never pushes, lifts or swings it. Off (folds 0) runs none of this.
        enum { FOLD_ROW0 = 1 };
        static float FoldDepth(float folds) { return 0.40f * folds; }   // amplitude over the length of one fold
        float FoldGrow(int r) const
        {   // 0 at the pins, 1 at the hem
            const float u = (float)r / (float)(m_p.rows - 1);
            return u * (1.6f - 0.6f * u);
        }
        float FoldLive() const { return 0.30f + 0.70f * m_foldAir; }   // softer standing still, full at a run
        void FoldRest()
        {
            // as deep as the folds are now: spare cloth beyond that crumples and snaps (torture test, 2026-12-26)
            const float want = (m_p.folds > 0.0f && FoldWaves() > 0) ? m_p.folds * FoldLive() : 0.0f;
            if (want == m_foldRest || (want > 0.0f && fabsf(want - m_foldRest) < 0.02f)) return;
            m_foldRest = want;
            const float slope = 6.2831853f * FoldDepth(want);
            for (int k = 0; k < m_numLinks; ++k)
            {
                Link& l = m_links[k];
                l.rest = l.rest0;
                const int ra = l.a / m_p.cols, rb = l.b / m_p.cols, ca = l.a % m_p.cols, cb = l.b % m_p.cols;
                if (!(want > 0.0f) || ca == cb) continue;
                const float g = 0.5f * (FoldGrow(ra) + FoldGrow(rb)), wide = sqrtf(1.0f + 0.4f * slope * slope * g * g);   // a sine's length over its chord
                const V3 across = (m_rest[Idx(ra, cb)] - m_rest[l.a]), d = m_rest[l.b] - m_rest[l.a];
                l.rest = Len(d + across * (wide - 1.0f));
            }
        }
        // the air the cape feels (its wearer's own speed and the wind), eased over 0.4 s: 0 still .. 1 at a run (5 m/s)
        void FoldAir(float dt)
        {
            V3 v(0, 0, 0);
            for (int c = 0; c < m_p.cols; ++c) v += m_pin[c] - m_pinPrev[c];
            v = m_windVel - v * (1.0f / ((float)m_p.cols * dt));
            float want = Len(v) / (5.0f * m_p.unitsPerMetre);
            if (!(want < 1.0f)) want = 1.0f;
            m_foldAir += (want - m_foldAir) * (1.0f - expf(-dt / 0.4f));
            m_foldPhase += 6.2831853f * (0.04f + 0.22f * m_foldAir) * dt;
            if (!(m_foldPhase < 6283.1853f)) m_foldPhase = 0.0f;
        }
        // least-squares parabola through a row, in x = -1..1
        void RowFit(int r, V3* k) const
        {
            const int C = m_p.cols;
            float s2 = 0.0f, s4 = 0.0f; V3 p0(0, 0, 0), p1(0, 0, 0), p2(0, 0, 0);
            for (int c = 0; c < C; ++c)
            {
                const float x = 2.0f * (float)c / (float)(C - 1) - 1.0f, x2 = x * x; const V3& p = m_pos[Idx(r, c)];
                s2 += x2; s4 += x2 * x2; p0 += p; p1 += p * x; p2 += p * x2;
            }
            const float n0 = (float)C, det = n0 * s4 - s2 * s2;
            k[1] = p1 * (1.0f / s2);
            if (det > 1e-5f) { k[0] = (p0 * s4 - p2 * s2) * (1.0f / det); k[2] = (p2 * n0 - p0 * s2) * (1.0f / det); }
            else { k[0] = p0 * (1.0f / n0); k[2] = V3(0, 0, 0); }
        }
        V3 RowAt(const V3* k, int c) const { const float x = 2.0f * (float)c / (float)(m_p.cols - 1) - 1.0f; return k[0] + k[1] * x + k[2] * (x * x); }
        void ApplyFolds(int waves, float h)
        {
            const int C = m_p.cols, R = m_p.rows;
            const float live = FoldLive(), most = 2.5f * m_p.unitsPerMetre * h;   // the shaping moves cloth at 2.5 m/s at most: never a snap
            const float pull = 1.0f - powf(1.0f - 0.45f, h * 60.0f);
            V3 prevK[3]; RowFit(0, prevK);
            for (int r = FOLD_ROW0; r < R; ++r)
            {
                V3 k[3]; RowFit(r, k);
                const float width = Len(RowAt(k, C - 1) - RowAt(k, 0));
                const float amp = FoldDepth(m_p.folds) * live * FoldGrow(r) * width / (float)waves;
                // the spare cloth would only make the cape flare: the row keeps close to its modelled width, so it goes into the folds
                const float wide = 1.06f * Len(m_rest[Idx(r, C - 1)] - m_rest[Idx(r, 0)]);
                const float gather = width > wide && width > 1e-4f ? wide / width - 1.0f : 0.0f;
                V3 move[MAX_COLS], mean(0, 0, 0), nrm[MAX_COLS]; float off[MAX_COLS], sn[MAX_COLS], cs[MAX_COLS];
                float ss = 0.0f, cc = 0.0f, sc = 0.0f, ds = 0.0f, dc = 0.0f;
                for (int c = 0; c < C; ++c)
                {
                    const float x = (float)c / (float)(C - 1);
                    const V3 base = RowAt(k, c), along = k[1] + k[2] * (2.0f * (2.0f * x - 1.0f)), down = base - RowAt(prevK, c);
                    const V3 nn = Norm(Cross(along, down), m_back);
                    // uneven on purpose: the folds' spacing wanders, as real cloth's does
                    const float th = 6.2831853f * (float)waves * x + m_foldPhase + 0.55f * sinf(4.1f * x + 0.37f * m_foldPhase) - 0.35f * (float)r / (float)(R - 1);
                    nrm[c] = nn; sn[c] = sinf(th); cs[c] = cosf(th); off[c] = Dot(m_pos[Idx(r, c)] - base, nn);
                    ss += sn[c] * sn[c]; cc += cs[c] * cs[c]; sc += sn[c] * cs[c]; ds += off[c] * sn[c]; dc += off[c] * cs[c];
                }
                // how much of the fold's own wave the row has now (least squares). Only that part is steered: every other ripple is the
                // cloth's own and stays (until 2026-12-26 the whole row was pulled smooth, which took the flutter away)
                const float det = ss * cc - sc * sc;
                const float hs = det > 1e-3f ? (ds * cc - dc * sc) / det : 0.0f, hc = det > 1e-3f ? (dc * ss - ds * sc) / det : 0.0f;
                for (int c = 0; c < C; ++c)
                {
                    const float x = (float)c / (float)(C - 1);
                    move[c] = nrm[c] * (((amp - hs) * sn[c] - hc * cs[c]) * pull) + k[1] * ((2.0f * x - 1.0f) * gather * pull);
                    mean += move[c];
                }
                mean = mean * (1.0f / (float)C);
                for (int c = 0; c < C; ++c)
                {
                    V3 d = move[c] - mean; const int i = Idx(r, c);
                    if (!Finite(d)) continue;
                    const float dl = Len(d); if (dl > most) d = d * (most / dl);
                    m_pos[i] += d;   // the predict step takes prev from here: no speed is added
                }
                for (int j = 0; j < 3; ++j) prevK[j] = k[j];
            }
            ++n.foldSteps;
        }

        void SolveLinkXpbd(int k, float invH2)
        {
            const Link& l = m_links[k];
            const float wa = m_invMass[l.a], wb = m_invMass[l.b];
            const float wSum = wa + wb;
            if (wSum <= 0.0f) return;

            const V3 d = m_pos[l.b] - m_pos[l.a];
            const float len = Len(d);
            if (len < 1e-6f) return;

            float alpha = (l.kind == 0) ? m_p.stretchComp : (l.kind == 2 ? m_p.shearComp : m_p.bendComp);
            if (l.kind == 1 && m_p.hemLoose > 0.0f)
                alpha *= 1.0f + 3.0f * m_p.hemLoose * l.hem;
            if (l.kind == 1 && m_foldRest > 0.0f && l.a / m_p.cols == l.b / m_p.cols)
                alpha *= 1.0f + 60.0f * m_foldRest;   // a fold is a bend across: let it

            const float C = len - l.rest;
            const float aTilde = alpha * invH2;
            const float dLambda = (-C - aTilde * m_lambda[k]) / (wSum + aTilde);
            m_lambda[k] += dLambda;

            const V3 corr = d * (dLambda / len);
            if (wa > 0.0f) m_pos[l.a] -= corr * wa;
            if (wb > 0.0f) m_pos[l.b] += corr * wb;
        }

        // How far a point under a worn thing has to move along the back direction to lie on it (0: clear of it). The thing's outline as seen
        // from behind counts, so cloth that slipped between it and the body comes out again the right way.
        float OverPush(const CapEntry& e, const V3& p, float pr, float hang) const
        {
            if (m_overOff) return 0.0f;
            const V3 flat = e.ab - m_back * Dot(e.ab, m_back); const float den = Dot(flat, flat);
            const float s = den > 1e-6f ? Clamp01(Dot(p - e.c.a, flat) / den) : (Dot(e.ab, m_back) > 0.0f ? 1.0f : 0.0f);
            const V3 d = p - (e.c.a + e.ab * s + m_overLag);
            const float r = e.c.ra + (e.c.rb - e.c.ra) * s + pr, along = Dot(d, m_back), lat2 = Dot(d, d) - along * along;
            if (!(lat2 < r * r) || along < -(r + 0.3f * m_p.unitsPerMetre)) return 0.0f;   // beside it, or far in front (the other side of the body)
            // a sheath's end that sticks far out behind (sword drawn) is out of the cloth's reach: it hangs beside it. Pulling it over would bunch the hem
            // up for good. The fade lowers where the cloth should LIE, not how fast it gets there: that way it has a place to rest and stays still.
            const float m = m_p.unitsPerMetre, axis = Dot(e.c.a + e.ab * s + m_overLag - m_framePos, m_back);
            const float reach = 1.0f - Clamp01((axis + r - (0.1f * m + 0.25f * hang)) / (0.1f * m + 0.15f * hang));
            if (!(reach > 0.0f)) return 0.0f;
            const float lie = axis + sqrtf(r * r - (lat2 > 0.0f ? lat2 : 0.0f)), at = axis + along;
            const float need = (lie > 0.0f ? lie * reach : lie) - at;
            if (!(need > 0.0f)) return 0.0f;
            const float in = Clamp01((1.0f - sqrtf(lat2 > 0.0f ? lat2 : 0.0f) / r) / 0.3f), w = in * in * (3.0f - 2.0f * in);   // eases in from the edge: no jump for cloth that slides off it
            return (need < m_overMost ? need : m_overMost) * w;
        }
        // one vertex of a triangle that lies on something: its triangles together lift it no more than the one that needs it most
        void OverLift(int i, float out)
        {
            m_overHit[i] = true;
            if (out > m_overOut[i]) { m_pos[i] += m_back * (out - m_overOut[i]); m_overOut[i] = out; }
        }
        // A sheet over a weapon can end up with its TOP rows thrown over the shoulder and round the neck (a hard blow, a fall); the shoulders then hold
        // it there for good. Standing, and looped for 0.8 s: it glides back to hanging in 0.4 s. Never without things under it, never lying down.
        void Unloop(float dt)
        {
            bool over = false; for (int k = 0; k < m_numCaps && !over; ++k) over = m_caps[k].c.over;
            const bool up = fabsf(m_back.y) < 0.5f && fabsf(m_frameRight.y) < 0.5f;
            if (!over || !up || m_p.wrapCols) { m_loopT = m_glideT = 0.0f; return; }
            if (m_glideT <= 0.0f)
            {
                bool looped = false;
                for (int r = 1; r < m_p.rows && r <= 2 && !looped; ++r)
                    for (int c = 0; c < m_p.cols && !looped; ++c)
                    {
                        const int i = Idx(r, c); const V3 at = m_pos[i] - m_pin[c];
                        looped = Dot(at, m_back) < -0.08f * m_p.unitsPerMetre && at.y > -0.1f * m_tether[i];
                    }
                m_loopT = looped ? m_loopT + dt : 0.0f;
                if (m_loopT < 0.8f) return;
                m_loopT = 0.0f; m_glideT = 0.4f; ++n.unloops;
            }
            const float k = Clamp01(dt / m_glideT); m_glideT -= dt;
            for (int r = 1; r < m_p.rows; ++r)
                for (int c = 0; c < m_p.cols; ++c)
                {
                    const int i = Idx(r, c);
                    const V3 hang = m_pin[c] + V3(0, -m_tether[i], 0) + m_back * (0.1f * m_p.unitsPerMetre);
                    m_pos[i] += (hang - m_pos[i]) * k; m_prev[i] = m_pos[i]; m_vel[i] = V3(0, 0, 0);
                }
        }
        void CollideParticle(int i)
        {
            const float pr = m_p.particleRadius;
            for (int c = 0; c < m_numCaps; ++c)
            {
                const CapEntry& e = m_caps[c];
                if (e.c.over)
                {
                    const float out = OverPush(e, m_pos[i], pr, m_tether[i]);
                    if (out > 0.0f) { m_pos[i] += m_back * out; m_overHit[i] = true; ++n.capPushes; ++n.pushBySlot[c]; }
                    continue;
                }
                const float margin = e.rMax + pr;
                if (m_pos[i].x < e.lo.x - margin || m_pos[i].x > e.hi.x + margin ||
                    m_pos[i].y < e.lo.y - margin || m_pos[i].y > e.hi.y + margin ||
                    m_pos[i].z < e.lo.z - margin || m_pos[i].z > e.hi.z + margin)
                    continue;

                float s = e.den > 1e-8f ? Dot(m_pos[i] - e.c.a, e.ab) / e.den : 0.0f;
                s = Clamp01(s);
                const V3 closest = e.c.a + e.ab * s;
                const float r = e.c.ra + (e.c.rb - e.c.ra) * s + pr;
                V3 diff = m_pos[i] - closest;
                const float d = Len(diff);
                if (d >= r) continue;

                V3 nrm;
                if (d > 1e-5f) nrm = diff * (1.0f / d);
                else           nrm = m_back;

                if (m_backCape && e.c.backPush && Dot(nrm, m_back) < 0.0f)
                {
                    nrm = m_back;
                    ++n.frontToBack;
                }

                const float pen = r - d;
                m_pos[i] = closest + nrm * r;
                ++n.capPushes;
                ++n.pushBySlot[c];

                // Tangential Coulomb friction: damp tangential displacement on contact
                if (m_p.capFriction > 0.0f)
                {
                    const V3 disp = m_pos[i] - m_prev[i];
                    const V3 tang = disp - nrm * Dot(disp, nrm);
                    const float tLen = Len(tang);
                    if (tLen > 1e-6f)
                    {
                        const float maxFric = m_p.capFriction * pen;
                        const float scale = tLen <= maxFric ? 1.0f : (maxFric / tLen);
                        m_pos[i] -= tang * (scale * 0.5f);
                    }
                }
            }
        }

        // Virtual collision particles at triangle centroids (prevents mid-triangle capsule poking on coarse grids)
        void CollideVirtualParticles()
        {
            const float pr = m_p.particleRadius * 0.85f;
            for (int i = 0; i < m_n; ++i) m_overOut[i] = 0.0f;
            for (int t = 0; t < m_numTris; ++t)
            {
                const Tri& tr = m_tris[t];
                const float wa = m_invMass[tr.a], wb = m_invMass[tr.b], wc = m_invMass[tr.c];
                const float wSum = wa + wb + wc;
                if (wSum <= 0.0f) continue;

                const V3 mid = (m_pos[tr.a] + m_pos[tr.b] + m_pos[tr.c]) * (1.0f / 3.0f);
                for (int c = 0; c < m_numCaps; ++c)
                {
                    const CapEntry& e = m_caps[c];
                    if (e.c.over)
                    {
                        const float out = OverPush(e, mid, pr, m_tether[tr.a]);
                        if (out > 0.0f)
                        {
                            if (wa > 0.0f) OverLift(tr.a, out);
                            if (wb > 0.0f) OverLift(tr.b, out);
                            if (wc > 0.0f) OverLift(tr.c, out);
                            ++n.virtualPushes;
                        }
                        continue;
                    }
                    const float margin = e.rMax + pr;
                    if (mid.x < e.lo.x - margin || mid.x > e.hi.x + margin ||
                        mid.y < e.lo.y - margin || mid.y > e.hi.y + margin ||
                        mid.z < e.lo.z - margin || mid.z > e.hi.z + margin)
                        continue;

                    float s = e.den > 1e-8f ? Dot(mid - e.c.a, e.ab) / e.den : 0.0f;
                    s = Clamp01(s);
                    const V3 closest = e.c.a + e.ab * s;
                    const float r = e.c.ra + (e.c.rb - e.c.ra) * s + pr;
                    const V3 diff = mid - closest;
                    const float d = Len(diff);
                    if (d >= r) continue;

                    const V3 nrm = d > 1e-5f ? (diff * (1.0f / d)) : m_back;
                    const V3 push = nrm * (r - d);
                    const float invW = 3.0f / wSum;
                    if (wa > 0.0f) m_pos[tr.a] += push * (wa * invW * (1.0f / 3.0f));
                    if (wb > 0.0f) m_pos[tr.b] += push * (wb * invW * (1.0f / 3.0f));
                    if (wc > 0.0f) m_pos[tr.c] += push * (wc * invW * (1.0f / 3.0f));
                    ++n.virtualPushes;
                }
            }
        }

        // The older solver's anti-twist (GridCloth, 2026-11-03), here since 2026-12-27: a row turned further against the shoulder line than its
        // share of maxTwist is turned back about its own centre, half of the rest per 1/120 s. A row above the pins has no twist to speak of.
        void Untwist(float h)
        {
            const int C = m_p.cols, R = m_p.rows;
            if (m_p.wrapCols || C < 2) return;
            V3 c0(0, 0, 0); for (int c = 0; c < C; ++c) c0 += m_pos[c]; c0 = c0 * (1.0f / (float)C);
            const V3 a0 = m_pos[C - 1] - m_pos[0], down(0, -1, 0);
            const float lim = m_p.maxTwist * 0.01745329f, part = 1.0f - powf(0.5f, h * 120.0f);
            for (int r = 1; r < R; ++r)
            {
                V3 mid(0, 0, 0); for (int c = 0; c < C; ++c) mid += m_pos[Idx(r, c)]; mid = mid * (1.0f / (float)C);
                const V3 d = Norm(mid - c0, down);
                if (Dot(d, down) < 0.0f) continue;
                V3 p0 = a0 - d * Dot(a0, d), pr = m_pos[Idx(r, C - 1)] - m_pos[Idx(r, 0)]; pr = pr - d * Dot(pr, d);
                const float l0 = Len(p0), lr = Len(pr);
                if (l0 < 1e-5f || lr < 1e-5f) continue;
                const float ang = atan2f(Dot(Cross(p0, pr), d), Dot(p0, pr)), allowed = lim * (float)r / (float)(R - 1);
                if (!(fabsf(ang) > allowed)) continue;
                const float rot = -(fabsf(ang) - allowed) * part * (ang < 0.0f ? -1.0f : 1.0f), cs = cosf(rot), sn = sinf(rot);
                for (int c = 0; c < C; ++c) { V3& x = m_pos[Idx(r, c)]; x = mid + RotateRodrigues(x - mid, d, cs, sn); }
                ++n.twistFixes;
            }
        }

        void SolveTether(int i)
        {
            const int pinIdx = i % m_p.cols;
            const float maxD = m_tether[i] * m_p.maxStretch;
            const V3 d = m_pos[i] - m_pos[pinIdx];
            const float dl = Len(d);
            if (dl > maxD && dl > 1e-6f)
            {
                m_pos[i] = m_pos[pinIdx] + d * (maxD / dl);
                ++n.tetherClamps;
            }
        }

        void ApplyStrainDamping(float k)
        {
            for (int j = 0; j < m_numLinks; ++j)
            {
                const Link& l = m_links[j];
                if (l.kind == 1) continue;   // damp structural + shear relative motion
                const float wa = m_invMass[l.a], wb = m_invMass[l.b];
                if (wa <= 0.0f && wb <= 0.0f) continue;
                const V3 dv = m_vel[l.b] - m_vel[l.a];
                if (wa <= 0.0f)      m_vel[l.b] -= dv * k;
                else if (wb <= 0.0f) m_vel[l.a] += dv * k;
                else { m_vel[l.a] += dv * (0.5f * k); m_vel[l.b] -= dv * (0.5f * k); }
            }
        }

        XpbdClothParams m_p;
        int   m_n, m_numLinks, m_numTris, m_numCaps;
        bool  m_valid, m_pinsSet, m_tgtSet, m_hasGround, m_backCape, m_frameValid;
        float m_groundY, m_leash, m_time;
        V3    m_windVel, m_back;
        float m_flutPhase, m_flutWind, m_flutSpeed; V3 m_flutVel;   // flutter: the wave's phase, the wind's push, the speed factor, the eased body speed
        float m_foldPhase, m_foldAir, m_foldRest;   // hero folds: the wave's phase, the eased air, the strength the links' spare cloth is made for
        V3    m_framePos, m_frameRight, m_frameUp, m_frameBack;

        V3    m_rest[MAX_N], m_pos[MAX_N], m_prev[MAX_N], m_vel[MAX_N];
        V3    m_pin[MAX_COLS], m_pinPrev[MAX_COLS];
        V3    m_tgt[MAX_N], m_tgtPrev[MAX_N];
        float m_pull[MAX_N], m_invMass[MAX_N], m_tether[MAX_N];
        Link  m_links[MAX_LINKS];
        float m_lambda[MAX_LINKS];
        Tri   m_tris[MAX_TRIS];
        CapEntry m_caps[MAX_CAPS];
        float m_overMost;
        V3    m_overLag;
        bool  m_overOff;
        float m_loopT, m_glideT;
        bool  m_overHit[MAX_N];
        float m_overOut[MAX_N];   // how far this pass lifted it
        float m_overRub[MAX_N];   // 1 = lies on something, fades over about a quarter of a second
    };
}
