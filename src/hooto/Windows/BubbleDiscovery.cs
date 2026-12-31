namespace Hooto.Windows;

// Handles can be recycled. Owner IDs guard against reuse, never identify a vendor.
internal readonly record struct WindowId(nint Handle, uint Process, uint Thread);

internal sealed class BubbleDiscovery(HashSet<WindowId> before, WindowId? previous)
{
    private const int StableMilliseconds = 100;
    private WindowId? candidate;
    private long since;
    internal WindowId? Target { get; private set; }

    internal WindowId? Observe(IEnumerable<WindowId> visible, long now)
    {
        if (Target.HasValue) return Target;
        WindowId? single = null;
        bool ambiguous = false;
        foreach (var window in visible)
        {
            if (before.Contains(window)) continue;
            if (window == previous) return Target = window;
            if (single.HasValue) ambiguous = true;
            single = window;
        }
        if (ambiguous) single = null;
        if (candidate != single)
        {
            candidate = single;
            since = now;
        }
        if (candidate.HasValue && now - since >= StableMilliseconds)
            Target = candidate;
        return Target;
    }
}
