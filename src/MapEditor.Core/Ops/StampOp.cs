using System.Runtime.Intrinsics;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

/// <param name="X">Centre, grid column (metres from the west edge).</param>
/// <param name="Z">Centre, grid row (metres from the south edge).</param>
/// <param name="SizeMetres">Width of the stamp on the ground.</param>
/// <param name="RotationDegrees">Clockwise rotation as seen on the north-up map.</param>
/// <param name="Strength">Multiplies the stamp's alpha (0..1); the game uses 1 for the first stamp of a cluster.</param>
/// <param name="Additive">Add the stamp's height instead of blending toward it.</param>
/// <param name="HeightScale">Multiplies the stamp's height values.</param>
/// <param name="HeightOffset">Added to the stamp's height values (metres).</param>
/// <param name="ApplyWater">
/// Also fill water: the stamp's water mask if it has one (lakes), otherwise its alpha (as the game does for
/// water_border). Water only stays where the terrain ends up at or below the surface.
/// </param>
public sealed record StampPlacement(
    float X,
    float Z,
    float SizeMetres,
    float RotationDegrees,
    float Strength = 1,
    bool Additive = false,
    float HeightScale = 1,
    float HeightOffset = 0,
    bool ApplyWater = false,
    byte WaterLevel = StampOp.DefaultWaterLevel);

/// <summary>What one stamp did to the world.</summary>
/// <param name="Rect">The cells it could reach.</param>
/// <param name="Lowered">The most it took off any cell, in metres.</param>
/// <param name="Raised">The most it added to any cell, in metres.</param>
/// <param name="WaterCells">Cells that are under water now and were dry before.</param>
public sealed record StampResult(GridRect Rect, float Lowered, float Raised, long WaterCells);

/// <summary>Draws a game stamp into the heightmap the way RWG does (StampManager.DrawStamp).</summary>
public static class StampOp
{
    /// <summary>RWG's water surface height (WorldBuilder.WaterHeight).</summary>
    public const byte DefaultWaterLevel = 30;

    /// <summary>
    /// Lake, river and ocean-border stamps. They are made to hold water: without it a lake is only a shallow bowl
    /// that is easy to miss, so the Stamp tool always fills water for them (#24).
    /// </summary>
    public static bool IsWaterStamp(string? name) =>
        name is not null && (name.StartsWith("lake", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("river", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("water", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// <see cref="Apply"/>, and measures what the stamp did: how far it lowered and raised the ground and how much
    /// new water it left, for the Stamp tool's status line.
    /// </summary>
    public static StampResult ApplyAndMeasure(World world, StampImage stamp, StampPlacement p, EditSession session)
    {
        var reach = Reach(p, world.Height.Width, world.Height.Height);
        if (reach.IsEmpty) return new StampResult(GridRect.Empty, 0, 0, 0);
        int w = reach.X1 - reach.X0, h = reach.Z1 - reach.Z0;
        var height = new ushort[w * h];
        var wet = new bool[w * h];
        for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                height[x + z * w] = world.Height[reach.X0 + x, reach.Z0 + z];
                wet[x + z * w] = WetGround.At(world, reach.X0 + x, reach.Z0 + z);
            }

        var rect = Apply(world, stamp, p, session);
        float lowered = 0, raised = 0;
        long water = 0;
        for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                float change = (world.Height[reach.X0 + x, reach.Z0 + z] - height[x + z * w]) / 257f;
                if (change < -lowered) lowered = -change;
                if (change > raised) raised = change;
                if (!wet[x + z * w] && WetGround.At(world, reach.X0 + x, reach.Z0 + z)) water++;
            }
        return new StampResult(rect, lowered, raised, water);
    }

    /// <summary>The cells a stamp can reach: the rotated square fits inside a circle of radius half*sqrt(2).</summary>
    public static GridRect Reach(StampPlacement p, int width, int height) =>
        GridRect.AroundCircle(p.X, p.Z, p.SizeMetres / 2 * 1.4143f).Clamp(width, height);

    public static GridRect Apply(World world, StampImage stamp, StampPlacement p, EditSession session)
    {
        var rect = Reach(p, world.Height.Width, world.Height.Height);
        if (rect.IsEmpty) return GridRect.Empty;
        Grid<byte>? waterGrid = null;
        if (p.ApplyWater)
        {
            waterGrid = world.Water ??= new Grid<byte>(world.Size, world.Size);
            session.Touch(waterGrid, rect);
        }
        session.Touch(world.Height, rect);
        return Draw(world.Height, waterGrid, stamp, p);
    }

    /// <summary>
    /// Draws a stamp straight into <paramref name="height"/> (and <paramref name="waterGrid"/> when the placement fills
    /// water), with no undo: the caller has already touched what it reaches.
    /// </summary>
    public static GridRect Draw(Grid<ushort> height, Grid<byte>? waterGrid, StampImage stamp, StampPlacement p)
    {
        var rect = Reach(p, height.Width, height.Height);
        if (rect.IsEmpty) return GridRect.Empty;
        bool water = p.ApplyWater && waterGrid is not null;
        if ((long)(rect.X1 - rect.X0) * (rect.Z1 - rect.Z0) < 1 << 16)
            DrawClipped(height, waterGrid, stamp, p, rect, water);
        else
        {
            var prepared = new PreparedStamp(stamp, p);
            Parallel.For(rect.Z0, rect.Z1, z => DrawRow(height, waterGrid, in prepared, rect.X0, rect.X1, z, water));
        }

        if (water) FinalizeWater(height, waterGrid!, rect);
        return rect;
    }

    internal readonly struct PreparedStamp
    {
        public readonly StampImage Stamp;
        public readonly float X, Z, Scale, InvScale, Cos, Sin, CosInv, SinInv, Centre;
        public readonly int StampSize, StampMax;
        public readonly float[]? AlphaData, HeightData, WaterData;
        public readonly float AlphaConst, HeightConst, Strength, HeightScale, HeightOffset;
        public readonly bool Additive, HasWater;
        public readonly byte WaterLevel;

        public PreparedStamp(StampImage stamp, StampPlacement p)
        {
            Stamp = stamp;
            X = p.X;
            Z = p.Z;
            Scale = p.SizeMetres / stamp.Size;
            InvScale = 1f / Scale;
            // Map rotation is clockwise on a north-up view; grid z points north, so that is a negative angle in grid space.
            float angle = -p.RotationDegrees * MathF.PI / 180f;
            Cos = MathF.Cos(angle);
            Sin = MathF.Sin(angle);
            CosInv = Cos * InvScale;
            SinInv = Sin * InvScale;
            Centre = stamp.Size / 2f;
            StampSize = stamp.Size;
            StampMax = StampSize - 1;
            AlphaData = stamp.Alpha;
            HeightData = stamp.Height;
            WaterData = stamp.Water;
            AlphaConst = stamp.AlphaConst;
            HeightConst = stamp.HeightConst;
            Strength = p.Strength;
            HeightScale = p.HeightScale;
            HeightOffset = p.HeightOffset;
            Additive = p.Additive;
            HasWater = stamp.HasWater;
            WaterLevel = p.WaterLevel;
        }
    }

    internal static void DrawClipped(Grid<ushort> height, Grid<byte>? waterGrid, StampImage stamp, StampPlacement p, GridRect clip, bool water = false)
    {
        var prepared = new PreparedStamp(stamp, p);
        DrawClipped(height, waterGrid, in prepared, clip, water);
    }

    internal static void DrawClipped(Grid<ushort> height, Grid<byte>? waterGrid, in PreparedStamp s, GridRect clip, bool water = false)
    {
        for (int z = clip.Z0; z < clip.Z1; z++)
            DrawRow(height, waterGrid, in s, clip.X0, clip.X1, z, water);
    }

    private static readonly Vector256<int> Offsets8 = Vector256.Create(0, 1, 2, 3, 4, 5, 6, 7);

    private static void DrawRow(Grid<ushort> height, Grid<byte>? waterGrid, in PreparedStamp s, int x0Bound, int x1Bound, int z, bool water)
    {
        float dz = z - s.Z;
        float cos = s.Cos, sin = s.Sin, scale = s.Scale, centre = s.Centre;
        float dzSin = dz * sin, dzCos = dz * cos;
        int xStart = x0Bound, xEnd = x1Bound;
        ClipLinear(s.CosInv, dz * s.SinInv + centre, s.X, s.StampSize, ref xStart, ref xEnd);
        ClipLinear(-s.SinInv, dz * s.CosInv + centre, s.X, s.StampSize, ref xStart, ref xEnd);
        if (xStart >= xEnd) return;

        var row = height.Row(z);
        float px = s.X;
        int stampSize = s.StampSize, stampMax = s.StampMax;
        float[]? alphaData = s.AlphaData, heightData = s.HeightData;
        float alphaConst = s.AlphaConst, heightConst = s.HeightConst;
        float strength = s.Strength, heightScale = s.HeightScale, heightOffset = s.HeightOffset;
        bool additive = s.Additive;
        const float maxRaw = 255f * 257f;

        if (!water)
        {
            int x = xStart;
            if (Vector256.IsHardwareAccelerated && xEnd - xStart >= 8)
            {
                var vPx = Vector256.Create(px);
                var vCos = Vector256.Create(cos);
                var vNegSin = Vector256.Create(-sin);
                var vDzSin = Vector256.Create(dzSin);
                var vDzCos = Vector256.Create(dzCos);
                var vScale = Vector256.Create(scale);
                var vCentre = Vector256.Create(centre);
                var vZero = Vector256<float>.Zero;
                var vLimit = Vector256.Create((float)(stampSize - 1));
                var vStampSize = Vector256.Create(stampSize);
                var vStrength = Vector256.Create(strength);
                var vEps = Vector256.Create(1e-5f);
                var vOne = Vector256<float>.One;
                var vHeightScale = Vector256.Create(heightScale);
                var vHeightOffset = Vector256.Create(heightOffset);
                var v257 = Vector256.Create(257f);
                var vMaxRaw = Vector256.Create(maxRaw);
                var vAlphaConst = Vector256.Create(alphaConst);
                var vHeightConst = Vector256.Create(heightConst);
                int xVecEnd = xEnd - 7;
                for (; x < xVecEnd; x += 8)
                {
                    // (x + lane) - X, rounded once like the per-cell path, so the result never depends on the CPU.
                    var vDx = Vector256.ConvertToSingle(Vector256.Create(x) + Offsets8) - vPx;
                    var vSx = (vDx * vCos + vDzSin) / vScale + vCentre;
                    var vSy = (vDx * vNegSin + vDzCos) / vScale + vCentre;

                    // Fast path when all 8 pixels are strictly inside [0, stampSize - 1), so x0+1 and y0+1 never clamp.
                    if (!Vector256.GreaterThanOrEqualAll(vSx, vZero) || !Vector256.LessThanAll(vSx, vLimit)
                        || !Vector256.GreaterThanOrEqualAll(vSy, vZero) || !Vector256.LessThanAll(vSy, vLimit))
                    {
                        for (int k = 0; k < 8; k++)
                            DrawPixelScalar(row, x + k, px, cos, sin, dzSin, dzCos, scale, centre, stampSize, stampMax,
                                alphaData, heightData, alphaConst, heightConst, strength, heightScale, heightOffset, additive);
                        continue;
                    }

                    var vX0 = Vector256.ConvertToInt32(vSx);
                    var vY0 = Vector256.ConvertToInt32(vSy);
                    var vFx = vSx - Vector256.ConvertToSingle(vX0);
                    var vFy = vSy - Vector256.ConvertToSingle(vY0);
                    var vIdx = vY0 * vStampSize + vX0;

                    int i0 = vIdx[0], i1 = vIdx[1], i2 = vIdx[2], i3 = vIdx[3];
                    int i4 = vIdx[4], i5 = vIdx[5], i6 = vIdx[6], i7 = vIdx[7];

                    Vector256<float> vAlphaSample;
                    if (alphaData is null) vAlphaSample = vAlphaConst;
                    else
                    {
                        var a00 = Vector256.Create(alphaData[i0], alphaData[i1], alphaData[i2], alphaData[i3],
                            alphaData[i4], alphaData[i5], alphaData[i6], alphaData[i7]);
                        var a10 = Vector256.Create(alphaData[i0 + 1], alphaData[i1 + 1], alphaData[i2 + 1], alphaData[i3 + 1],
                            alphaData[i4 + 1], alphaData[i5 + 1], alphaData[i6 + 1], alphaData[i7 + 1]);
                        var a01 = Vector256.Create(alphaData[i0 + stampSize], alphaData[i1 + stampSize], alphaData[i2 + stampSize], alphaData[i3 + stampSize],
                            alphaData[i4 + stampSize], alphaData[i5 + stampSize], alphaData[i6 + stampSize], alphaData[i7 + stampSize]);
                        var a11 = Vector256.Create(alphaData[i0 + stampSize + 1], alphaData[i1 + stampSize + 1], alphaData[i2 + stampSize + 1], alphaData[i3 + stampSize + 1],
                            alphaData[i4 + stampSize + 1], alphaData[i5 + stampSize + 1], alphaData[i6 + stampSize + 1], alphaData[i7 + stampSize + 1]);
                        var top = a00 + (a10 - a00) * vFx;
                        var bot = a01 + (a11 - a01) * vFx;
                        vAlphaSample = top + (bot - top) * vFy;
                    }
                    var vAlpha = vAlphaSample * vStrength;
                    var vActive = Vector256.GreaterThanOrEqual(vAlpha, vEps);
                    if (vActive == Vector256<float>.Zero) continue;

                    Vector256<float> vHeightSample;
                    if (heightData is null) vHeightSample = vHeightConst;
                    else
                    {
                        var h00 = Vector256.Create(heightData[i0], heightData[i1], heightData[i2], heightData[i3],
                            heightData[i4], heightData[i5], heightData[i6], heightData[i7]);
                        var h10 = Vector256.Create(heightData[i0 + 1], heightData[i1 + 1], heightData[i2 + 1], heightData[i3 + 1],
                            heightData[i4 + 1], heightData[i5 + 1], heightData[i6 + 1], heightData[i7 + 1]);
                        var h01 = Vector256.Create(heightData[i0 + stampSize], heightData[i1 + stampSize], heightData[i2 + stampSize], heightData[i3 + stampSize],
                            heightData[i4 + stampSize], heightData[i5 + stampSize], heightData[i6 + stampSize], heightData[i7 + stampSize]);
                        var h11 = Vector256.Create(heightData[i0 + stampSize + 1], heightData[i1 + stampSize + 1], heightData[i2 + stampSize + 1], heightData[i3 + stampSize + 1],
                            heightData[i4 + stampSize + 1], heightData[i5 + stampSize + 1], heightData[i6 + stampSize + 1], heightData[i7 + stampSize + 1]);
                        var top = h00 + (h10 - h00) * vFx;
                        var bot = h01 + (h11 - h01) * vFx;
                        vHeightSample = top + (bot - top) * vFy;
                    }

                    var vTarget = vHeightSample * vHeightScale + vHeightOffset;
                    var vCurRaw = Vector256.Create((float)row[x], row[x + 1], row[x + 2], row[x + 3],
                        row[x + 4], row[x + 5], row[x + 6], row[x + 7]);
                    var vH = vCurRaw / v257;
                    var vNewH = additive
                        ? vH + vTarget * vAlpha
                        : vH + (vTarget - vH) * Vector256.Min(vAlpha, vOne);
                    var vNewRaw = Vector256.Clamp(Vector256.Round(vNewH * v257), vZero, vMaxRaw);
                    var vOut = Vector256.ConditionalSelect(vActive, vNewRaw, vCurRaw);
                    var vInt = Vector256.ConvertToInt32(vOut);
                    row[x] = (ushort)vInt[0];
                    row[x + 1] = (ushort)vInt[1];
                    row[x + 2] = (ushort)vInt[2];
                    row[x + 3] = (ushort)vInt[3];
                    row[x + 4] = (ushort)vInt[4];
                    row[x + 5] = (ushort)vInt[5];
                    row[x + 6] = (ushort)vInt[6];
                    row[x + 7] = (ushort)vInt[7];
                }
            }
            for (; x < xEnd; x++)
                DrawPixelScalar(row, x, px, cos, sin, dzSin, dzCos, scale, centre, stampSize, stampMax,
                    alphaData, heightData, alphaConst, heightConst, strength, heightScale, heightOffset, additive);
        }
        else
        {
            var waterRow = waterGrid!.Row(z);
            float[]? waterData = s.WaterData;
            bool hasWater = s.HasWater;
            byte waterLevel = s.WaterLevel;
            for (int x = xStart; x < xEnd; x++)
            {
                float dx = x - px;
                float sx = (dx * cos + dzSin) / scale + centre;
                float sy = (-dx * sin + dzCos) / scale + centre;
                if (!(sx >= 0 && sx < stampSize && sy >= 0 && sy < stampSize)) continue;

                int x0 = (int)sx, y0 = (int)sy;
                int x1 = x0 < stampMax ? x0 + 1 : stampMax;
                int y1 = y0 < stampMax ? y0 + 1 : stampMax;
                float fx = sx - x0, fy = sy - y0;
                int r0 = y0 * stampSize, r1 = y1 * stampSize;
                int i00 = r0 + x0, i10 = r0 + x1, i01 = r1 + x0, i11 = r1 + x1;

                float alphaSample;
                if (alphaData is null) alphaSample = alphaConst;
                else
                {
                    float a = alphaData[i00], b = alphaData[i10];
                    float c = alphaData[i01], d = alphaData[i11];
                    float top = a + (b - a) * fx, bottom = c + (d - c) * fx;
                    alphaSample = top + (bottom - top) * fy;
                }
                float alpha = alphaSample * strength;
                if (alpha >= 1e-5f)
                {
                    float heightSample;
                    if (heightData is null) heightSample = heightConst;
                    else
                    {
                        float a = heightData[i00], b = heightData[i10];
                        float c = heightData[i01], d = heightData[i11];
                        float top = a + (b - a) * fx, bottom = c + (d - c) * fx;
                        heightSample = top + (bottom - top) * fy;
                    }
                    float target = heightSample * heightScale + heightOffset;
                    float h = row[x] / 257f;
                    h = additive ? h + target * alpha : h + (target - h) * Math.Min(alpha, 1f);
                    row[x] = TerrainBrush.ToRaw(h);
                }
                if (waterRow[x] == 0)
                {
                    float wSample = alphaSample;
                    if (hasWater)
                    {
                        float a = waterData![i00], b = waterData[i10];
                        float c = waterData[i01], d = waterData[i11];
                        float top = a + (b - a) * fx, bottom = c + (d - c) * fx;
                        wSample = top + (bottom - top) * fy;
                    }
                    if (wSample >= 1e-5f) waterRow[x] = waterLevel;
                }
            }
        }
    }

    private static void DrawPixelScalar(Span<ushort> row, int x, float px, float cos, float sin, float dzSin, float dzCos,
        float scale, float centre, int stampSize, int stampMax, float[]? alphaData, float[]? heightData, float alphaConst,
        float heightConst, float strength, float heightScale, float heightOffset, bool additive)
    {
        float dx = x - px;
        float sx = (dx * cos + dzSin) / scale + centre;
        float sy = (-dx * sin + dzCos) / scale + centre;
        if (!(sx >= 0 && sx < stampSize && sy >= 0 && sy < stampSize)) return;

        int x0 = (int)sx, y0 = (int)sy;
        int x1 = x0 < stampMax ? x0 + 1 : stampMax;
        int y1 = y0 < stampMax ? y0 + 1 : stampMax;
        float fx = sx - x0, fy = sy - y0;
        int r0 = y0 * stampSize, r1 = y1 * stampSize;
        int i00 = r0 + x0, i10 = r0 + x1, i01 = r1 + x0, i11 = r1 + x1;

        float alphaSample;
        if (alphaData is null) alphaSample = alphaConst;
        else
        {
            float a = alphaData[i00], b = alphaData[i10];
            float c = alphaData[i01], d = alphaData[i11];
            float top = a + (b - a) * fx, bottom = c + (d - c) * fx;
            alphaSample = top + (bottom - top) * fy;
        }
        float alpha = alphaSample * strength;
        if (alpha < 1e-5f) return;

        float heightSample;
        if (heightData is null) heightSample = heightConst;
        else
        {
            float a = heightData[i00], b = heightData[i10];
            float c = heightData[i01], d = heightData[i11];
            float top = a + (b - a) * fx, bottom = c + (d - c) * fx;
            heightSample = top + (bottom - top) * fy;
        }
        float target = heightSample * heightScale + heightOffset;
        float h = row[x] / 257f;
        h = additive ? h + target * alpha : h + (target - h) * Math.Min(alpha, 1f);
        row[x] = TerrainBrush.ToRaw(h);
    }

    /// <summary>
    /// Narrows [<paramref name="xStart"/>, <paramref name="xEnd"/>) towards where 0 &lt;= (x - origin) * slope + offset &lt; limit.
    /// The line only approximates the exact per-cell transform, so the range keeps a margin of float error plus one cell
    /// on both sides: it may keep cells outside the stamp (the per-cell check skips them) but never drops one inside.
    /// </summary>
    internal static void ClipLinear(float slope, float offset, float origin, int limit, ref int xStart, ref int xEnd)
    {
        // Bound on the rounding error of either transform, in stamp pixels: generous relative to the largest term.
        float reach = MathF.Max(MathF.Abs(xStart - origin), MathF.Abs(xEnd - origin));
        float eps = 1e-5f * (reach * MathF.Abs(slope) + MathF.Abs(offset) + limit) + 1e-4f;
        if (MathF.Abs(slope) < 1e-6f)
        {
            if (offset < -eps - 1 || offset > limit + eps + 1) xEnd = xStart;
            return;
        }
        double t0 = (-eps - offset) / (double)slope + origin;
        double t1 = (limit + eps - offset) / (double)slope + origin;
        if (t0 > t1) (t0, t1) = (t1, t0);
        double lo = Math.Floor(t0) - 1, hi = Math.Ceiling(t1) + 1;
        if (lo > xStart) xStart = lo >= xEnd ? xEnd : (int)lo;
        if (hi < xEnd) xEnd = hi <= xStart ? xStart : (int)hi;
    }

    /// <summary>Keeps water only where the terrain is at or below its surface (WorldBuilder.FinalizeWater).</summary>
    public static void FinalizeWater(Grid<ushort> height, Grid<byte> water, GridRect rect, CancellationToken cancel = default)
    {
        void Row(int z)
        {
            var w = water.Row(z);
            var slice = w.Slice(rect.X0, rect.X1 - rect.X0);
            if (!slice.ContainsAnyExcept((byte)0)) return;
            var h = height.Row(z);
            for (int x = rect.X0; x < rect.X1; x++)
                if (w[x] > 0 && h[x] / 257f - 0.5f > w[x]) w[x] = 0;
        }

        if ((long)(rect.X1 - rect.X0) * (rect.Z1 - rect.Z0) < 1 << 16)
        {
            for (int z = rect.Z0; z < rect.Z1; z++)
            {
                cancel.ThrowIfCancellationRequested();
                Row(z);
            }
        }
        else
        {
            Parallel.For(rect.Z0, rect.Z1, new ParallelOptions { CancellationToken = cancel }, Row);
        }
    }
}
