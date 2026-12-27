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
        TaperedCapsule() : a(0, 0, 0), b(0, 0, 0), ra(0), rb(0), hard(false), backPush(false) {}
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

        XpbdClothParams()
            : cols(6), rows(7), wrapCols(false), unitsPerMetre(10.0f), gravity(98.1f),
              stretchComp(1e-5f), shearComp(1.8e-3f), bendComp(1.4e-2f), hemLoose(0.85f),
              strainDamp(0.06f), globalDamp(0.012f),
              fabricDensity(0.22f), airDensity(1.225f), dragCoeff(0.85f), liftCoeff(0.90f),
              gustAmp(0.28f), gustHz(2.6f), maxAirSpeed(250.0f),
              linInertia(0.78f), angInertia(0.45f), centrifugal(0.50f),
              particleRadius(0.30f), maxStretch(1.08f), capFriction(0.35f), virtualParticles(true),
              substeps(4), iterations(2), maxStep(1.0f / 240.0f), maxSubsteps(24), resetDistance(50.0f) {}   // 24: dt 0.1 at 1/240 (5x game speed keeps its small steps)
    };

    struct XpbdClothCounters
    {
        long steps, substeps, snaps, resetsJump, resetsNaN;
        long capPushes, virtualPushes, frontToBack, tetherClamps, groundHits, holdSteps;
        long badPins, badColliders, badInit, badTargets;
        long pushBySlot[24];
        XpbdClothCounters() { Reset(); }
        void Reset() { memset(this, 0, sizeof(*this)); }
    };

    class XpbdCloth
    {
    public:
        enum { MAX_COLS = 12, MAX_ROWS = 14, MAX_N = MAX_COLS * MAX_ROWS, MAX_CAPS = 24,
               MAX_LINKS = MAX_N * 8, MAX_TRIS = MAX_COLS * (MAX_ROWS - 1) * 2 };

        XpbdCloth()
            : m_n(0), m_numLinks(0), m_numTris(0), m_numCaps(0), m_valid(false), m_pinsSet(false),
              m_tgtSet(false), m_hasGround(false), m_groundY(0.0f), m_backCape(true), m_leash(-1.0f),
              m_windVel(0, 0, 0), m_time(0.0f), m_frameValid(false),
              m_framePos(0, 0, 0), m_frameRight(1, 0, 0), m_frameUp(0, 1, 0), m_frameBack(0, 0, -1),
              m_back(0, 0, -1) {}

        void Init(const XpbdClothParams& p, const V3* rest)
        {
            m_p = p;
            m_n = 0; m_numLinks = 0; m_numTris = 0; m_valid = false; m_pinsSet = false;
            m_tgtSet = false; m_frameValid = false; m_time = 0.0f;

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
        }

        void SetParams(const XpbdClothParams& p)
        {
            const int oldC = m_p.cols, oldR = m_p.rows;
            const bool oldW = m_p.wrapCols;
            m_p = p;
            m_p.cols = oldC; m_p.rows = oldR; m_p.wrapCols = oldW;
            SanitizeParams();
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
            if (m_numCaps >= MAX_CAPS) return;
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
                if (m_frameValid)
                {
                    const V3 dPos = newPos - m_framePos;
                    const float linCarry = 1.0f - m_p.linInertia;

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

                ApplyAerodynamics(accel);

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
                for (int it = 0; it < m_p.iterations; ++it)
                {
                    for (int k = 0; k < m_numLinks; ++k)
                        SolveLinkXpbd(k, invH2);

                    for (int i = m_p.cols; i < m_n; ++i)
                        CollideParticle(i);

                    if (m_p.virtualParticles && m_numCaps > 0)
                        CollideVirtualParticles();
                }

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

                // 7. XPBD velocity recovery + internal strain damping
                for (int i = m_p.cols; i < m_n; ++i)
                    m_vel[i] = (m_pos[i] - m_prev[i]) * invH;

                if (strainK > 0.0f)
                    ApplyStrainDamping(strainK);
            }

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

    private:
        struct Link { int a, b; float rest; int kind; float hem; };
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
            l.a = a; l.b = b; l.rest = d; l.kind = kind;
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

            const float C = len - l.rest;
            const float aTilde = alpha * invH2;
            const float dLambda = (-C - aTilde * m_lambda[k]) / (wSum + aTilde);
            m_lambda[k] += dLambda;

            const V3 corr = d * (dLambda / len);
            if (wa > 0.0f) m_pos[l.a] -= corr * wa;
            if (wb > 0.0f) m_pos[l.b] += corr * wb;
        }

        void CollideParticle(int i)
        {
            const float pr = m_p.particleRadius;
            for (int c = 0; c < m_numCaps; ++c)
            {
                const CapEntry& e = m_caps[c];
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
        V3    m_framePos, m_frameRight, m_frameUp, m_frameBack;

        V3    m_rest[MAX_N], m_pos[MAX_N], m_prev[MAX_N], m_vel[MAX_N];
        V3    m_pin[MAX_COLS], m_pinPrev[MAX_COLS];
        V3    m_tgt[MAX_N], m_tgtPrev[MAX_N];
        float m_pull[MAX_N], m_invMass[MAX_N], m_tether[MAX_N];
        Link  m_links[MAX_LINKS];
        float m_lambda[MAX_LINKS];
        Tri   m_tris[MAX_TRIS];
        CapEntry m_caps[MAX_CAPS];
    };
}
