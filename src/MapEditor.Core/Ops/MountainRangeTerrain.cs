namespace MapEditor.Core.Ops;

internal sealed class MountainRangeTerrain(MountainRangeSettings settings)
{
    internal readonly record struct SampleFields(float Relief, float WidthScale, float Mix, float Outcrop);

    private readonly TerrainGradientNoise _noise = new(settings.Seed);
    private readonly float _spacing = Math.Clamp(settings.RidgeSpacing, MountainRangeSettings.MinRidgeSpacing,
        MountainRangeSettings.MaxRidgeSpacing);
    private readonly float _slopeWidth = Math.Clamp(settings.SlopeWidth, MountainRangeSettings.MinSlopeWidth,
        MountainRangeSettings.MaxSlopeWidth);
    private readonly float _roughness = Math.Clamp(settings.Roughness, 0, 100) / 100f;
    private readonly float _crags = Math.Clamp(settings.CraggyPeaks, 0, 100) / 100f;
    private readonly bool _hasLedges = settings.Foothills is MountainRangeFoothills.RockSteps or MountainRangeFoothills.Mixed;

    // Broad relief, slope width, foothill mix, and broken ledges are smooth fields in world space.
    // The outline distance is measured separately at every metre.
    public SampleFields Sample(int gx, int gz)
    {
        float x = gx / _spacing, z = gz / _spacing;
        float warpX = _noise.Fbm(x * 0.52f + 31.1f, z * 0.52f - 13.8f, 2);
        float warpZ = _noise.Fbm(x * 0.52f - 17.3f, z * 0.52f + 23.2f, 2);
        float u = x + 0.46f * warpX + 0.27f, v = z + 0.46f * warpZ - 0.61f;
        float shape = settings.Type switch
        {
            MountainRangeType.Hills => Hills(u, v),
            MountainRangeType.Highland => Highland(u, v),
            _ => Mountains(u, v)
        };

        if (_roughness > 0)
        {
            float frequency = Math.Min(6f, _spacing / 88f);
            float amplitude = settings.Type == MountainRangeType.Mountains ? 0.13f : 0.075f;
            shape += amplitude * _roughness * _noise.Fbm((x + 0.21f * warpX) * frequency - 42.7f,
                (z + 0.21f * warpZ) * frequency + 58.1f, 3);
        }
        // Detail and crags can dip below zero: keep the relief positive, so a raised range never lowers the ground.
        shape = Math.Max(shape, 0.02f);

        float edgeFrequency = _spacing / Math.Clamp(_slopeWidth * 0.76f, 115, 440);
        float widthScale = 1 + 0.94f * _noise.Fbm(x * edgeFrequency + 37.2f, z * edgeFrequency - 41.8f, 3);
        if (!_hasLedges) return new(shape, widthScale, 0, 0);
        float mix = _noise.Fbm(x * 0.88f * edgeFrequency + 75.3f, z * 0.88f * edgeFrequency - 38.1f, 2);
        float breaks = _noise.Fbm(u * 2.6f * edgeFrequency - 46.2f, v * 2.6f * edgeFrequency + 17.7f, 2);
        return new(shape, widthScale, mix, breaks);
    }

    public float Height(float distance, SampleFields field)
    {
        float t = distance * Math.Clamp(field.WidthScale, 0.4f, 1.7f) / _slopeWidth;
        bool plateau = settings.Type == MountainRangeType.Highland;
        float gentle = Ramp(t, plateau);
        if (settings.Foothills == MountainRangeFoothills.Gentle) return gentle * field.Relief;

        float steep = Ramp(t * 2.3f, plateau);
        if (settings.Foothills == MountainRangeFoothills.Steep) return steep * field.Relief;

        float height = Ramp(t * 1.36f, plateau) * field.Relief;
        // Each outcrop has a local height and thickness. Between outcrops the slope keeps
        // its original shape, and the two ledges can separate, converge, or disappear.
        float lower = Ledge(height, 0.24f + 0.25f * field.Mix + 0.22f * field.Outcrop, 0.105f + 0.065f * field.Outcrop);
        float upper = Ledge(height, 0.55f - 0.27f * field.Mix - 0.19f * field.Outcrop, 0.14f - 0.073f * field.Mix);
        float ledge = float.Lerp(upper, lower, Ease(0.52f + 2.5f * field.Outcrop));
        height += ledge * Ease(height * 8) * Ease((MathF.Abs(field.Outcrop) - 0.015f) * 5.2f);
        if (settings.Foothills == MountainRangeFoothills.RockSteps) return height;

        float rolling = float.Lerp(gentle, steep, Ease(0.57f + 1.9f * field.Mix)) * field.Relief;
        return float.Lerp(rolling, height, Ease((field.Mix + 0.06f) * 3.1f));
    }

    private float Mountains(float x, float z)
    {
        float main = Ridge(_noise.Sample(x, z));
        float summit = 0.78f + 0.38f * _noise.Fbm(x * 0.61f - 14.8f, z * 0.61f + 19.3f, 2);
        (x, z) = TerrainGradientNoise.NextOctave(x, z);
        float branch = Ridge(_noise.Sample(x, z));
        (float u, float v) = TerrainGradientNoise.NextOctave(x, z);
        float spur = Ridge(_noise.Sample(u, v));
        float relief = 0.095f + 0.61f * main * summit + 0.25f * branch * (0.25f + 0.75f * main)
            + 0.16f * spur * branch * main;
        if (_crags == 0) return relief;

        float frequency = Math.Min(8.2f, _spacing / 63f);
        x = u * (frequency / 4.12f) + 24.7f;
        z = v * (frequency / 4.12f) - 38.5f;
        float crag = Ridge(_noise.Sample(x, z));
        (x, z) = TerrainGradientNoise.NextOctave(x, z);
        crag = 0.72f * crag + 0.28f * Ridge(_noise.Sample(x, z));
        return relief + 0.21f * _crags * Ease((relief - 0.38f) * 2.55f) * (crag - 0.45f);
    }

    private float Hills(float x, float z)
    {
        float mound = Ease(0.48f + 0.85f * _noise.Fbm(x * 1.12f, z * 1.12f, 3));
        return 0.18f + 0.75f * mound;
    }

    private float Highland(float x, float z)
    {
        float broad = _noise.Fbm(x * 0.54f + 81.4f, z * 0.54f - 32.7f, 3);
        float valley = Ridge(_noise.Sample(x * 1.4f - 27.2f, z * 1.4f + 29.1f));
        return 0.95f + 0.13f * broad - 0.075f * valley * valley;
    }

    private static float Ridge(float noise)
    {
        float d = MathF.Abs(noise);
        // Round the fold near zero so ridges have a crest with a continuous slope.
        const float knee = 0.16f;
        float folded = d < knee ? d * d / (2 * knee) : d - knee * 0.5f;
        float ridge = Math.Max(1 - 1.3f * folded, 0);
        return ridge * ridge;
    }

    private static float Ramp(float t, bool plateau)
    {
        if (plateau)
        {
            t = Math.Min(t * 1.25f, 1);
            return t * t * t * (t * (6 * t - 15) + 10);
        }
        float squared = t * t;
        return squared / (squared + 0.34f);
    }

    private static float Ledge(float height, float center, float halfWidth)
    {
        float t = Math.Clamp((height - center + halfWidth) / (2 * halfWidth), 0, 1);
        float q = t * (1 - t);
        // A monotone height remap with shallow treads around the riser and unit slope at both ends.
        return 38 * halfWidth * q * q * (t - 0.5f);
    }

    private static float Ease(float t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }
}
