/*
 * This file is part of BetterRimworlds.PoluxKeeper, a Better Rimworlds Project.
 *
 * Copyright © 2026 Theodore R. Smith
 * Author: Theodore R. Smith <hopeseekr@gmail.com>
 *   GPG Fingerprint: D8EA 6E4D 5952 159D 7759  2BB4 EEB6 CE72 F441 EC41
 *   https://github.com/BetterRimworlds/BetterRimworlds.PoluxKeeper
 *
 * This file is licensed under the MIT License.
 *
 */

using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace BetterRimworlds.PoluxKeeper;

// Renders bioluminescent roots creeping across the ground from each active
// Polux Terraformer toward the next polluted tile its Polux tree will consume.
//
// Performance & dark-visibility design:
// - Uses ShaderDatabase.MoteGlow (additive, unlit) so roots shine brightly
//   even in pitch dark with zero GlowGrid overhead.
// - Precomputes gnarled main + branching lateral root polylines once per target
//   cell, then slices them smoothly by live pump progress into ONE batched
//   dynamic Mesh (one draw call per map, zero per-frame GC allocations).
// - Resolves contested squares map-wide so only the terraformer arriving first
//   (lowest ticksUntilPump) draws a root to that tile.
[StaticConstructorOnStartup]
public sealed class PoluxTerraformerTendrilRenderer
{
    private const int MainPointCount = 21;
    private const int MaxBranches = 5;
    private const int BranchPointCount = 7;
    private const int TipRootletCount = 3;
    private const int TipRootletPointCount = 5;
    private const int RingSegments = 20;
    private const int TargetRefreshInterval = 30;
    private const int IdleTargetRefreshInterval = 120;
    private const int StateUpdateIntervalTicks = 20;
    private const float StateRefreshIntervalSeconds = 0.5f;
    private const float MeshRefreshIntervalSeconds = 1.0f;
    private const float ProgressRebuildThreshold = 0.025f;
    private const int MaxBatchVertices = 60000;
    private const float MinVisibleProgress = 0.025f;

    // Saturated 4-stop gradient: brief glowing green collar root -> rich violet/purple stalk -> radiant magenta hit.
    private static readonly Color StartGreen = new Color(0.14f, 0.96f, 0.36f, 1f);
    private static readonly Color EarlyViolet = new Color(0.52f, 0.22f, 1.00f, 1f);
    private static readonly Color RichPurple = new Color(0.76f, 0.14f, 1.00f, 1f);
    private static readonly Color HitMagenta = new Color(1.00f, 0.16f, 0.84f, 1f);

    private static readonly Texture2D ribbonTexture;
    private static readonly Material ribbonMaterial;
    private static readonly Texture2D softGlowTexture;
    private static readonly Material softGlowMaterial;
    private static MaterialPropertyBlock glowProps;

    static PoluxTerraformerTendrilRenderer()
    {
        ribbonTexture = BuildRootTexture();
        ribbonMaterial = MaterialPool.MatFrom(
            ribbonTexture,
            ShaderDatabase.MoteGlow,
            Color.white);
        softGlowTexture = BuildSoftGlowTexture();
        softGlowMaterial = MaterialPool.MatFrom(
            softGlowTexture,
            ShaderDatabase.MoteGlow,
            Color.white);
    }

    private struct GlowDraw
    {
        public Matrix4x4 Matrix;
        public Color Color;
    }

    private sealed class RootBranch
    {
        public float ForkProgress;
        public float GrowSpan;
        public float BaseHalfWidth;
        public readonly Vector2[] Points = new Vector2[BranchPointCount];
        public readonly Vector2[] Normals = new Vector2[BranchPointCount];
    }

    private sealed class TipRootlet
    {
        public float BaseHalfWidth;
        public readonly Vector2[] Points = new Vector2[TipRootletPointCount];
        public readonly Vector2[] Normals = new Vector2[TipRootletPointCount];
    }

    private sealed class TendrilEntry
    {
        public Building_PoluxRootEnricher Terraformer;
        public IntVec3 Position;
        public IntVec3 TargetCell = IntVec3.Invalid;
        public int NextTargetScanTick = -1;
        public bool Operational;
        public bool ActiveThisFrame;
        public float PumpRadius;
        public float Progress;
        public int TicksLeft;
        public float LastMeshProgress = -1f;
        public IntVec3 LastMeshTargetCell = IntVec3.Invalid;

        // Precomputed gnarled root geometry (rebuilt only when TargetCell changes).
        public Vector2 Origin2D;
        public Vector2 Target2D;
        public float PathLength;
        public float PhaseOffset;
        public readonly Vector2[] MainPoints = new Vector2[MainPointCount];
        public readonly Vector2[] MainNormals = new Vector2[MainPointCount];
        public readonly float[] MainKnotWidth = new float[MainPointCount];
        public int BranchCount;
        public readonly RootBranch[] Branches = new RootBranch[MaxBranches];
        public readonly TipRootlet[] TipRootlets = new TipRootlet[TipRootletCount];

        public TendrilEntry()
        {
            for (int i = 0; i < MaxBranches; i++)
                Branches[i] = new RootBranch();
            for (int i = 0; i < TipRootletCount; i++)
                TipRootlets[i] = new TipRootlet();
        }
    }

    private readonly Map map;
    private readonly PoluxTeamworkService teamwork;
    private readonly List<TendrilEntry> entries = new List<TendrilEntry>();
    private readonly Dictionary<int, TendrilEntry> entriesById = new Dictionary<int, TendrilEntry>();
    private readonly Dictionary<IntVec3, TendrilEntry> winnersByCell = new Dictionary<IntVec3, TendrilEntry>();
    private readonly List<TendrilEntry> visibleCandidates = new List<TendrilEntry>(64);

    // Cached render state so paused/stationary frames reuse the built mesh directly.
    private int maxPumpRadius = 9;
    private int lastStateTick = int.MinValue;
    private float lastStateTime = -1f;
    private CellRect lastViewRect;
    private bool stateDirty = true;
    private bool meshDirty = true;
    private bool meshUrgent = true;
    private int lastVisibleCandidateCount = -1;
    private float lastMeshBuildTime = -1f;
    private bool hasMeshGeometry;

    // Reusable mesh and scratch buffers (zero per-frame GC allocations).
    private Mesh batchMesh;
    private readonly List<Vector3> vertices = new List<Vector3>(2048);
    private readonly List<Vector2> uvs = new List<Vector2>(2048);
    private readonly List<int> triangles = new List<int>(4096);
    private readonly List<GlowDraw> glows = new List<GlowDraw>(64);

    public PoluxTerraformerTendrilRenderer(Map map, PoluxTeamworkService teamwork = null)
    {
        this.map = map;
        this.teamwork = teamwork;
    }

    public void Register(Building_PoluxRootEnricher terraformer)
    {
        if (terraformer == null || terraformer.Destroyed)
            return;
        if (entriesById.ContainsKey(terraformer.thingIDNumber))
            return;

        TendrilEntry entry = new TendrilEntry
        {
            Terraformer = terraformer,
            Position = terraformer.Position,
            PhaseOffset = (terraformer.thingIDNumber * 0.6180339f) % 1f * Mathf.PI * 2f
        };
        entries.Add(entry);
        entriesById[terraformer.thingIDNumber] = entry;
        stateDirty = true;
        meshDirty = true;
        meshUrgent = true;
    }

    public void Deregister(Building_PoluxRootEnricher terraformer)
    {
        if (terraformer == null)
            return;
        if (!entriesById.TryGetValue(terraformer.thingIDNumber, out TendrilEntry entry))
            return;

        entriesById.Remove(terraformer.thingIDNumber);
        entries.Remove(entry);
        stateDirty = true;
        meshDirty = true;
        meshUrgent = true;
    }

    public void NotifyPollutionConsumed(Building_PoluxRootEnricher terraformer)
    {
        if (terraformer == null)
            return;
        if (!entriesById.TryGetValue(terraformer.thingIDNumber, out TendrilEntry entry))
            return;

        // Disappear immediately upon absorption and refresh for the next polluted cell.
        bool wasVisible = entry.ActiveThisFrame;
        entry.TargetCell = IntVec3.Invalid;
        entry.NextTargetScanTick = -1;
        entry.ActiveThisFrame = false;
        if (wasVisible)
        {
            stateDirty = true;
            meshDirty = true;
            meshUrgent = true;
        }
    }

    public void ResetForLoad()
    {
        entries.Clear();
        entriesById.Clear();
        winnersByCell.Clear();
        visibleCandidates.Clear();
        glows.Clear();
        hasMeshGeometry = false;
        lastStateTick = int.MinValue;
        lastStateTime = -1f;
        lastVisibleCandidateCount = -1;
        stateDirty = true;
        meshDirty = true;
        meshUrgent = true;

        ThingDef def = PoluxTerraformerUtility.BuildingDef;
        if (def == null || map?.listerThings == null)
            return;

        List<Thing> buildings = map.listerThings.ThingsOfDef(def);
        for (int i = 0; i < buildings.Count; i++)
        {
            if (buildings[i] is Building_PoluxRootEnricher terraformer && !terraformer.Destroyed)
                Register(terraformer);
        }
    }

    public void Draw()
    {
        if (entries.Count == 0 ||
            !PoluxKeeper.Settings.showTerraformerTendrils ||
            Find.CurrentMap != map ||
            map.pollutionGrid == null ||
            !ModsConfig.BiotechActive)
            return;

        int totalPollution = map.pollutionGrid.TotalPollution;
        if (totalPollution <= 0)
        {
            hasMeshGeometry = false;
            glows.Clear();
            return;
        }

        CellRect viewRect = Find.CameraDriver.CurrentViewRect.ExpandedBy(2);
        int tick = Find.TickManager.TicksGame;
        bool paused = Find.TickManager.Paused;
        float now = Time.realtimeSinceStartup;

        bool viewChanged = viewRect != lastViewRect;
        bool tickElapsed = tick < lastStateTick || (tick - lastStateTick) >= StateUpdateIntervalTicks;
        bool stateTimeElapsed = lastStateTime < 0f || (now - lastStateTime) >= StateRefreshIntervalSeconds;

        if (stateDirty || viewChanged || (!paused && tickElapsed && stateTimeElapsed))
        {
            bool urgentUpdate = stateDirty || viewChanged;
            bool stateChanged = UpdateVisibleState(viewRect, tick);
            lastStateTick = tick;
            lastStateTime = now;
            lastViewRect = viewRect;
            stateDirty = false;
            if (urgentUpdate)
            {
                if (visibleCandidates.Count > 0 || hasMeshGeometry || glows.Count > 0)
                {
                    meshDirty = true;
                    meshUrgent = true;
                }
            }
            else if (stateChanged)
            {
                meshDirty = true;
            }
        }

        if (meshUrgent || (meshDirty && (lastMeshBuildTime < 0f || (now - lastMeshBuildTime) >= MeshRefreshIntervalSeconds)))
        {
            RebuildBatchMesh(viewRect, now);
            lastMeshBuildTime = now;
            meshDirty = false;
            meshUrgent = false;
        }

        if (!hasMeshGeometry && glows.Count == 0)
            return;

        if (hasMeshGeometry && batchMesh != null)
            Graphics.DrawMesh(batchMesh, Matrix4x4.identity, ribbonMaterial, 0);

        if (glows.Count > 0)
        {
            glowProps ??= new MaterialPropertyBlock();
            for (int i = 0; i < glows.Count; i++)
            {
                GlowDraw g = glows[i];
                glowProps.SetColor(ShaderPropertyIDs.Color, g.Color);
                Graphics.DrawMesh(MeshPool.plane10, g.Matrix, softGlowMaterial, 0, null, 0, glowProps);
            }
        }
    }

    private bool UpdateVisibleState(CellRect viewRect, int tick)
    {
        winnersByCell.Clear();
        visibleCandidates.Clear();
        bool changed = false;

        // Any drawn terraformer is within viewRect + maxPumpRadius; its target cell
        // is within viewRect + 2*maxPumpRadius; any competing terraformer that could
        // contest that target cell must be within viewRect + 3*maxPumpRadius.
        int queryPad = maxPumpRadius * 3;
        int queryMinX = viewRect.minX - queryPad;
        int queryMaxX = viewRect.maxX + queryPad;
        int queryMinZ = viewRect.minZ - queryPad;
        int queryMaxZ = viewRect.maxZ + queryPad;

        PollutionGrid pollutionGrid = map.pollutionGrid;

        // Pass 1: update active pump state and resolve contested squares for
        // terraformers that can affect the visible viewport.
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            TendrilEntry entry = entries[i];
            IntVec3 pos = entry.Position;
            if (pos.x < queryMinX || pos.x > queryMaxX ||
                pos.z < queryMinZ || pos.z > queryMaxZ)
                continue;

            Building_PoluxRootEnricher tf = entry.Terraformer;
            if (tf == null || tf.Destroyed || !tf.Spawned || tf.Map != map)
            {
                if (tf != null)
                    entriesById.Remove(tf.thingIDNumber);
                entries.RemoveAt(i);
                continue;
            }

            entry.ActiveThisFrame = false;

            if (!tf.TryGetTendrilPumpState(
                    teamwork,
                    out Plant tree,
                    out CompProperties_PollutionPump props,
                    out float progress,
                    out int ticksLeft))
                continue;

            entry.PumpRadius = props.radius;
            int ceilRadius = Mathf.CeilToInt(props.radius);
            if (ceilRadius > maxPumpRadius)
                maxPumpRadius = ceilRadius;

            entry.Progress = progress;
            entry.TicksLeft = ticksLeft;

            bool targetCleaned = entry.TargetCell.IsValid && !pollutionGrid.IsPolluted(entry.TargetCell);
            if (targetCleaned || tick >= entry.NextTargetScanTick)
            {
                entry.Operational = PoluxWasteUtility.IsOperational(map, tree, props);
                IntVec3 nextTarget = entry.Operational
                    ? FindNextPollutedCell(map, pos, props.radius)
                    : IntVec3.Invalid;

                int stagger = tf.thingIDNumber & 15;
                entry.NextTargetScanTick = tick + (nextTarget.IsValid ? TargetRefreshInterval : IdleTargetRefreshInterval) + stagger;

                if (nextTarget != entry.TargetCell)
                {
                    entry.TargetCell = nextTarget;
                    if (nextTarget.IsValid)
                        RebuildRootNetwork(entry, pos, nextTarget);
                }
            }
            if (!entry.Operational || !entry.TargetCell.IsValid)
                continue;

            entry.ActiveThisFrame = true;
            visibleCandidates.Add(entry);

            if (entry.TargetCell != entry.LastMeshTargetCell ||
                Mathf.Abs(entry.Progress - entry.LastMeshProgress) >= ProgressRebuildThreshold)
            {
                changed = true;
            }

            if (!winnersByCell.TryGetValue(entry.TargetCell, out TendrilEntry currentWinner) ||
                IsEarlierArrival(entry, currentWinner))
            {
                winnersByCell[entry.TargetCell] = entry;
            }
        }

        if (visibleCandidates.Count != lastVisibleCandidateCount)
            changed = true;

        return changed;
    }

    private void RebuildBatchMesh(CellRect viewRect, float now)
    {
        // Hug the ground just above floors/pollution/filth and underneath pawns, items, and trees.
        float altitude = AltitudeLayer.Filth.AltitudeFor() + 0.03f;

        vertices.Clear();
        uvs.Clear();
        triangles.Clear();
        glows.Clear();

        // Pass 2: frustum-cull and emit geometry only for the winning root per cell.
        for (int i = 0; i < visibleCandidates.Count; i++)
        {
            if (vertices.Count >= MaxBatchVertices)
                break;

            TendrilEntry entry = visibleCandidates[i];
            int cullPad = entry.PumpRadius > 0f ? Mathf.CeilToInt(entry.PumpRadius) : 9;
            IntVec3 pos = entry.Position;
            if (pos.x + cullPad < viewRect.minX || pos.x - cullPad > viewRect.maxX ||
                pos.z + cullPad < viewRect.minZ || pos.z - cullPad > viewRect.maxZ)
                continue;

            if (!entry.ActiveThisFrame)
                continue;

            if (!winnersByCell.TryGetValue(entry.TargetCell, out TendrilEntry winner) ||
                !ReferenceEquals(winner, entry))
                continue;

            float grow = Mathf.Clamp01(entry.Progress);
            if (grow < MinVisibleProgress)
                grow = MinVisibleProgress;

            entry.LastMeshProgress = entry.Progress;
            entry.LastMeshTargetCell = entry.TargetCell;

            if (entry.PathLength < 0.15f)
            {
                EmitSelfCellRoots(entry, grow, now, altitude);
            }
            else
            {
                EmitCreepingRoots(entry, grow, now, altitude);
            }
        }

        lastVisibleCandidateCount = visibleCandidates.Count;

        if (vertices.Count > 0)
        {
            if (batchMesh == null)
            {
                batchMesh = new Mesh { name = "PoluxTerraformerRoots" };
                batchMesh.MarkDynamic();
            }

            batchMesh.Clear();
            batchMesh.SetVertices(vertices);
            batchMesh.SetUVs(0, uvs);
            batchMesh.SetTriangles(triangles, 0);
            hasMeshGeometry = true;
        }
        else
        {
            hasMeshGeometry = false;
        }
    }

    // U (x): brief green root base (0) -> rich violet/purple stalk (0.18..0.55) -> radiant magenta hit (1).
    // V (y): crisp, defined bioluminescent root body with a tight glowing aura (not a wide laser blur).
    private static Texture2D BuildRootTexture()
    {
        const int width = 128;
        const int height = 32;
        Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false)
        {
            name = "BRW_PoluxRootRibbon",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };

        for (int x = 0; x < width; x++)
        {
            float u = x / (float)(width - 1);
            Color hue = EvaluateRootColor(u);

            for (int y = 0; y < height; y++)
            {
                float v = y / (float)(height - 1);
                float d = Mathf.Abs(v - 0.5f) * 2f; // 0 at center, 1 at edge

                // Defined, subtle root body + delicate outer glow (visible in pitch dark without overpowering).
                float body = Mathf.Clamp01(1f - Mathf.Pow(d / 0.40f, 2.4f));
                float vein = Mathf.Exp(-d * d * 30f);
                float aura = Mathf.Exp(-d * d * 8.5f) * 0.24f * Mathf.Clamp01(1f - d);
                float alpha = Mathf.Clamp01(Mathf.Max(body * 0.58f, aura) + vein * 0.18f);

                // Keep rich purple saturation in the body; gently brighten the narrow inner vein.
                float brighten = vein * 0.36f;
                Color pixel = new Color(
                    Mathf.Clamp01(hue.r + (1f - hue.r) * brighten),
                    Mathf.Clamp01(hue.g + (1f - hue.g) * brighten),
                    Mathf.Clamp01(hue.b + (1f - hue.b) * brighten),
                    alpha);
                tex.SetPixel(x, y, pixel);
            }
        }

        tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
        return tex;
    }

    // Soft organic radial glow for the creeping root tip and soil absorption bloom (no star spikes).
    private static Texture2D BuildSoftGlowTexture()
    {
        const int size = 48;
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false)
        {
            name = "BRW_PoluxRootSoftGlow",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };

        float half = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
        {
            float dy = (y - half) / half;
            for (int x = 0; x < size; x++)
            {
                float dx = (x - half) / half;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                if (r >= 1f)
                {
                    tex.SetPixel(x, y, Color.clear);
                    continue;
                }

                float halo = Mathf.Exp(-r * r * 5.5f) * 0.65f;
                float core = Mathf.Exp(-r * r * 18.0f) * 0.55f;
                float alpha = Mathf.Clamp01((halo + core) * (1f - r));
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
            }
        }

        tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
        return tex;
    }

    private static IntVec3 FindNextPollutedCell(Map map, IntVec3 origin, float radius)
    {
        PollutionGrid grid = map?.pollutionGrid;
        if (grid == null || radius <= 0f)
            return IntVec3.Invalid;

        int count = GenRadial.NumCellsInRadius(radius);
        IntVec3[] pattern = GenRadial.RadialPattern;
        int sizeX = map.Size.x;
        int sizeZ = map.Size.z;
        int ox = origin.x;
        int oz = origin.z;

        for (int i = 0; i < count; i++)
        {
            IntVec3 offset = pattern[i];
            int cx = ox + offset.x;
            int cz = oz + offset.z;
            if ((uint)cx < (uint)sizeX && (uint)cz < (uint)sizeZ)
            {
                IntVec3 cell = new IntVec3(cx, 0, cz);
                if (grid.IsPolluted(cell))
                    return cell;
            }
        }
        return IntVec3.Invalid;
    }

    private static void RebuildRootNetwork(TendrilEntry entry, IntVec3 origin, IntVec3 target)
    {
        Vector2 p0 = new Vector2(origin.x + 0.5f, origin.z + 0.5f);
        Vector2 p1 = new Vector2(target.x + 0.5f, target.z + 0.5f);
        Vector2 delta = p1 - p0;
        float dist = delta.magnitude;

        entry.Origin2D = p0;
        entry.Target2D = p1;
        entry.PathLength = dist;
        entry.BranchCount = 0;

        if (dist < 0.001f)
        {
            for (int i = 0; i < MainPointCount; i++)
            {
                entry.MainPoints[i] = p0;
                entry.MainKnotWidth[i] = 1f;
            }
            return;
        }

        Vector2 dir = delta / dist;
        Vector2 perp = new Vector2(-dir.y, dir.x);
        int seed = Gen.HashCombineInt(entry.Terraformer.thingIDNumber, target.x * 73856093 ^ target.z * 19349663);

        // Gentle organic meander so the root weaves softly across the ground without sharp kinks.
        float macroPhase = HashToSigned(seed * 13 + 7) * Mathf.PI;
        float midPhase = HashToSigned(seed * 29 + 19) * Mathf.PI;
        float microPhase = HashToSigned(seed * 47 + 31) * Mathf.PI;
        float macroAmp = Mathf.Clamp(dist * 0.065f, 0.06f, 0.28f);
        float midAmp = Mathf.Clamp(dist * 0.028f, 0.03f, 0.11f);
        float microAmp = 0.018f;

        for (int i = 0; i < MainPointCount; i++)
        {
            float t = i / (float)(MainPointCount - 1);
            // Smoothly pin endpoints (0 at origin and target) so root starts at collar and hits tile center.
            float envelope = Mathf.Sin(t * Mathf.PI);
            float wiggle =
                Mathf.Sin(t * Mathf.PI * 1.4f + macroPhase) * macroAmp +
                Mathf.Sin(t * Mathf.PI * 3.2f + midPhase) * midAmp +
                Mathf.Sin(t * Mathf.PI * 6.5f + microPhase) * microAmp +
                HashToSigned(seed + i * 97) * 0.012f;

            entry.MainPoints[i] = p0 + delta * t + perp * (wiggle * envelope);
            entry.MainKnotWidth[i] = 0.92f + 0.16f * (0.5f + 0.5f * HashToSigned(seed + i * 131 + 11));
        }
        ComputePolylineNormals(entry.MainPoints, entry.MainNormals, MainPointCount);

        // Generate 2 to 5 staggered lateral rootlets depending on distance.
        int desiredBranches = Mathf.Clamp(Mathf.RoundToInt(dist * 0.72f), 2, MaxBranches);
        entry.BranchCount = desiredBranches;

        float side = HashToSigned(seed * 59 + 3) >= 0f ? 1f : -1f;
        for (int b = 0; b < desiredBranches; b++)
        {
            RootBranch branch = entry.Branches[b];
            float forkT = Mathf.Lerp(0.16f, 0.78f, (b + 0.35f) / desiredBranches);
            forkT = Mathf.Clamp(forkT + HashToSigned(seed + b * 73) * 0.04f, 0.12f, 0.82f);

            SamplePolyline(entry.MainPoints, MainPointCount, forkT, out Vector2 forkPos, out Vector2 forkTan);

            // Alternate sides with gentle sweeping root fork angles (24..42 degrees).
            float angleDeg = 24f + Mathf.Abs(HashToSigned(seed + b * 89 + 5)) * 18f;
            float angleRad = side * angleDeg * Mathf.Deg2Rad;
            side = -side;

            Vector2 bDir = Rotate2D(forkTan, angleRad);
            float bLen = Mathf.Clamp(dist * (0.14f + 0.06f * Mathf.Abs(HashToSigned(seed + b * 41))), 0.24f, 0.85f);
            // Shorter rootlets near the tip, fuller roots nearer the tree.
            bLen *= Mathf.Lerp(1.10f, 0.65f, forkT);

            branch.ForkProgress = forkT;
            branch.GrowSpan = Mathf.Clamp(0.22f + bLen * 0.14f, 0.20f, 0.38f);
            branch.BaseHalfWidth = Mathf.Lerp(0.052f, 0.032f, forkT);

            // Build gently curving rootlet polyline.
            Vector2 cursor = forkPos;
            Vector2 curDir = bDir;
            float segLen = bLen / (BranchPointCount - 1);
            branch.Points[0] = cursor;
            for (int j = 1; j < BranchPointCount; j++)
            {
                float kink = HashToSigned(seed + b * 311 + j * 43) * 0.15f;
                curDir = Rotate2D(curDir, kink).normalized;
                cursor += curDir * segLen;
                branch.Points[j] = cursor;
            }
            ComputePolylineNormals(branch.Points, branch.Normals, BranchPointCount);
        }

        // Terminal grasping rootlets that curl gently into the polluted tile as the root arrives.
        SamplePolyline(entry.MainPoints, MainPointCount, 0.94f, out _, out Vector2 arrivalTan);
        for (int r = 0; r < TipRootletCount; r++)
        {
            TipRootlet rootlet = entry.TipRootlets[r];
            float spread = (r - 1) * 0.55f + HashToSigned(seed + r * 151) * 0.16f;
            Vector2 rDir = Rotate2D(arrivalTan, spread);
            float rLen = 0.20f + 0.10f * Mathf.Abs(HashToSigned(seed + r * 193));
            float segLen = rLen / (TipRootletPointCount - 1);

            rootlet.BaseHalfWidth = 0.032f;
            Vector2 cursor = p1;
            Vector2 curDir = rDir;
            rootlet.Points[0] = cursor;
            for (int j = 1; j < TipRootletPointCount; j++)
            {
                float curl = ((r == 0) ? -0.16f : (r == 2 ? 0.16f : HashToSigned(seed + j * 61) * 0.16f));
                curDir = Rotate2D(curDir, curl).normalized;
                cursor += curDir * segLen;
                rootlet.Points[j] = cursor;
            }
            ComputePolylineNormals(rootlet.Points, rootlet.Normals, TipRootletPointCount);
        }
    }

    private static void ComputePolylineNormals(Vector2[] points, Vector2[] normals, int count)
    {
        for (int i = 0; i < count; i++)
        {
            Vector2 prev = i > 0 ? points[i - 1] : points[i];
            Vector2 next = i < count - 1 ? points[i + 1] : points[i];
            Vector2 d = next - prev;
            float mag = d.magnitude;
            Vector2 tangent = mag > 0.0001f ? d / mag : Vector2.right;
            normals[i] = new Vector2(-tangent.y, tangent.x);
        }
    }

    private static Vector2 Rotate2D(Vector2 v, float radians)
    {
        float c = Mathf.Cos(radians);
        float s = Mathf.Sin(radians);
        return new Vector2(v.x * c - v.y * s, v.x * s + v.y * c);
    }

    private static void SamplePolyline(Vector2[] points, int count, float t, out Vector2 pos, out Vector2 tangent)
    {
        float scaled = Mathf.Clamp01(t) * (count - 1);
        int idx = Mathf.Min(Mathf.FloorToInt(scaled), count - 2);
        float frac = scaled - idx;

        Vector2 a = points[idx];
        Vector2 b = points[idx + 1];
        pos = Vector2.Lerp(a, b, frac);

        Vector2 d = b - a;
        float mag = d.magnitude;
        tangent = mag > 0.0001f ? d / mag : Vector2.right;
    }

    private static float HashToSigned(int seed)
    {
        unchecked
        {
            uint x = (uint)seed;
            x ^= x >> 16;
            x *= 0x7feb352du;
            x ^= x >> 15;
            x *= 0x846ca68bu;
            x ^= x >> 16;
            return (x & 0xFFFFu) / 32767.5f - 1f;
        }
    }

    private static bool IsEarlierArrival(TendrilEntry candidate, TendrilEntry existing)
    {
        if (candidate.TicksLeft != existing.TicksLeft)
            return candidate.TicksLeft < existing.TicksLeft;
        return candidate.Terraformer.thingIDNumber < existing.Terraformer.thingIDNumber;
    }

    private static Color EvaluateRootColor(float colorT)
    {
        float t = Mathf.Clamp01(colorT);
        if (t < 0.18f)
            return Color.Lerp(StartGreen, EarlyViolet, t / 0.18f);
        if (t < 0.55f)
            return Color.Lerp(EarlyViolet, RichPurple, (t - 0.18f) / 0.37f);
        return Color.Lerp(RichPurple, HitMagenta, (t - 0.55f) / 0.45f);
    }

    private void EmitCreepingRoots(TendrilEntry entry, float grow, float now, float altitude)
    {
        // Primary slender root creeping across the ground toward the polluted tile.
        EmitPolylineRoot(
            entry.MainPoints,
            entry.MainNormals,
            MainPointCount,
            entry.MainKnotWidth,
            grow,
            baseHalfWidth: 0.085f,
            tipHalfWidth: 0.014f,
            startColorU: 0f,
            endColorU: Mathf.Clamp01(grow + 0.18f),
            now,
            entry.PhaseOffset,
            altitude);

        // Staggered lateral rootlets sprouting outward as the main root creeps past each fork.
        for (int b = 0; b < entry.BranchCount; b++)
        {
            RootBranch branch = entry.Branches[b];
            if (grow <= branch.ForkProgress)
                continue;

            float bGrow = Mathf.Clamp01((grow - branch.ForkProgress) / branch.GrowSpan);
            if (bGrow < 0.06f)
                continue;

            float forkColor = Mathf.Clamp01(branch.ForkProgress + 0.18f);
            float tipColor = Mathf.Clamp01(forkColor + bGrow * 0.24f);
            EmitPolylineRoot(
                branch.Points,
                branch.Normals,
                BranchPointCount,
                knotWidths: null,
                bGrow,
                baseHalfWidth: branch.BaseHalfWidth * Mathf.Lerp(0.6f, 1f, bGrow),
                tipHalfWidth: 0.009f,
                startColorU: forkColor,
                endColorU: tipColor,
                now,
                entry.PhaseOffset + b * 0.9f,
                altitude - 0.002f);
        }

        // Terminal grasping rootlets curling into the polluted tile right as the root arrives.
        if (grow > 0.86f)
        {
            float graspGrow = Mathf.Clamp01((grow - 0.86f) / 0.14f);
            for (int r = 0; r < TipRootletCount; r++)
            {
                TipRootlet rootlet = entry.TipRootlets[r];
                EmitPolylineRoot(
                    rootlet.Points,
                    rootlet.Normals,
                    TipRootletPointCount,
                    knotWidths: null,
                    graspGrow,
                    baseHalfWidth: rootlet.BaseHalfWidth * graspGrow,
                    tipHalfWidth: 0.008f,
                    startColorU: 0.84f,
                    endColorU: 1.0f,
                    now,
                    entry.PhaseOffset + r * 1.4f,
                    altitude - 0.001f);
            }
        }

        // Subtle, soft organic bioluminescent glow right at the creeping root tip.
        SamplePolyline(entry.MainPoints, MainPointCount, grow, out Vector2 tipPos, out _);
        float breath = 0.88f + 0.14f * Mathf.Sin(now * 3.4f + entry.PhaseOffset);
        Color tipCol = EvaluateRootColor(Mathf.Clamp01(grow * 1.08f));
        tipCol.a = 0.48f;
        float glowSize = Mathf.Lerp(0.18f, 0.32f, grow) * breath;
        glows.Add(new GlowDraw
        {
            Matrix = Matrix4x4.TRS(
                new Vector3(tipPos.x, altitude + 0.008f, tipPos.y),
                Quaternion.identity,
                new Vector3(glowSize, 1f, glowSize)),
            Color = tipCol
        });
    }

    private void EmitSelfCellRoots(TendrilEntry entry, float grow, float now, float altitude)
    {
        float radius = Mathf.Lerp(0.16f, 0.42f, grow);
        float halfWidth = 0.062f;
        float colorU = Mathf.Clamp01(grow);
        int baseVert = vertices.Count;

        for (int i = 0; i <= RingSegments; i++)
        {
            float angle = (float)i / RingSegments * Mathf.PI * 2f;
            Vector2 radial = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            // Subtle organic wobble around the collar.
            float rMod = 1f + 0.07f * Mathf.Sin(angle * 5f + entry.PhaseOffset);
            Vector2 center = entry.Origin2D + radial * (radius * rMod);

            float sapPulse = 0.90f + 0.12f * Mathf.Sin(angle * 3f - now * 2.8f + entry.PhaseOffset);
            AddRibbonStation(center, -radial, halfWidth * sapPulse, colorU, altitude);
        }

        StitchRibbonTriangles(baseVert, RingSegments);

        Color tipCol = EvaluateRootColor(colorU);
        tipCol.a = 0.45f;
        float glowSize = Mathf.Lerp(0.24f, 0.40f, grow);
        glows.Add(new GlowDraw
        {
            Matrix = Matrix4x4.TRS(
                new Vector3(entry.Origin2D.x, altitude + 0.01f, entry.Origin2D.y),
                Quaternion.identity,
                new Vector3(glowSize, 1f, glowSize)),
            Color = tipCol
        });
    }

    private void EmitPolylineRoot(
        Vector2[] points,
        Vector2[] normals,
        int pointCount,
        float[] knotWidths,
        float fraction,
        float baseHalfWidth,
        float tipHalfWidth,
        float startColorU,
        float endColorU,
        float now,
        float phaseOffset,
        float altitude)
    {
        float scaledEnd = Mathf.Clamp01(fraction) * (pointCount - 1);
        int fullSegs = Mathf.FloorToInt(scaledEnd);
        float tipFrac = scaledEnd - fullSegs;
        bool hasPartialTip = tipFrac > 0.001f && fullSegs < pointCount - 1;
        int totalSegments = fullSegs + (hasPartialTip ? 1 : 0);
        if (totalSegments <= 0)
            return;

        int baseVert = vertices.Count;
        float invScaledEnd = scaledEnd > 0.0001f ? 1f / scaledEnd : 0f;
        float timePhase = phaseOffset - now * 2.4f;
        float widthDelta = tipHalfWidth - baseHalfWidth;
        float colorDelta = endColorU - startColorU;

        for (int i = 0; i <= totalSegments; i++)
        {
            Vector2 pos;
            Vector2 normal;
            float knot;
            float u;

            if (i <= fullSegs)
            {
                pos = points[i];
                normal = normals[i];
                knot = knotWidths != null ? knotWidths[i] : 1f;
                u = i * invScaledEnd;
            }
            else
            {
                Vector2 a = points[fullSegs];
                Vector2 b = points[fullSegs + 1];
                pos = Vector2.Lerp(a, b, tipFrac);
                knot = knotWidths != null ? Mathf.Lerp(knotWidths[fullSegs], knotWidths[fullSegs + 1], tipFrac) : 1f;
                Vector2 d = b - a;
                float mag = d.magnitude;
                normal = mag > 0.0001f ? new Vector2(-d.y / mag, d.x / mag) : Vector2.up;
                u = 1f;
            }

            // Slow, organic sap-flow pulse creeping from collar -> tip (not a fast sci-fi strobe).
            float sapPulse = 0.90f + 0.14f * Mathf.Sin(u * 9.0f + timePhase);
            float taper = u * (1.24f - 0.24f * u);
            float halfW = (baseHalfWidth + widthDelta * taper) * knot * sapPulse;
            float colorU = startColorU + colorDelta * u;

            AddRibbonStation(pos, normal, halfW, colorU, altitude);
        }

        StitchRibbonTriangles(baseVert, totalSegments);
    }

    private void AddRibbonStation(
        Vector2 pos,
        Vector2 normal,
        float halfWidth,
        float colorU,
        float altitude)
    {
        float nx = normal.x * halfWidth;
        float nz = normal.y * halfWidth;

        vertices.Add(new Vector3(pos.x - nx, altitude, pos.y - nz));
        uvs.Add(new Vector2(colorU, 0f));

        vertices.Add(new Vector3(pos.x + nx, altitude, pos.y + nz));
        uvs.Add(new Vector2(colorU, 1f));
    }

    private void StitchRibbonTriangles(int baseVert, int segments)
    {
        for (int i = 0; i < segments; i++)
        {
            int a = baseVert + i * 2;
            int b = a + 1;
            int c = a + 2;
            int d = a + 3;

            triangles.Add(a);
            triangles.Add(b);
            triangles.Add(c);

            triangles.Add(b);
            triangles.Add(d);
            triangles.Add(c);
        }
    }
}
