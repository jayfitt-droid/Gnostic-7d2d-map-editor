namespace MapEditor.Core.Generate;

internal static class SeedHash
{
    /// <summary>A seed for one choice, the same on every run.</summary>
    internal static int Mix(params ReadOnlySpan<int> values)
    {
        unchecked
        {
            uint h = 2166136261;
            foreach (int v in values)
            {
                h = (h ^ (uint)v) * 16777619;
                h ^= h >> 15;
            }
            return (int)(h & int.MaxValue);
        }
    }
}
