namespace Hexta.PushCampaigns.Campaigns;

/// <summary>Helpers for stores that return device lists.</summary>
public static class PushDeviceLists
{
    /// <summary>
    /// One device per browser subscription: rows whose tokens are spellings of the same subscription (stored before
    /// tokens were canonical, see <see cref="PushDeviceTokens"/>) collapse into the most recently registered one, so a
    /// browser is never sent the same campaign twice. Phones are returned as they are. The order is kept.
    /// </summary>
    /// <param name="devices">The devices.</param>
    /// <returns>The devices without duplicate browsers.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="devices"/> is null.</exception>
    public static IReadOnlyList<PushDevice> WithoutDuplicates(IEnumerable<PushDevice> devices)
    {
        ArgumentNullException.ThrowIfNull(devices);
        var list = devices as IReadOnlyList<PushDevice> ?? [.. devices];
        if (!list.Any(x => x.Kind == PushDeviceKind.Browser))
        {
            return list;
        }

        var newest = new Dictionary<(AudienceScope Scope, string Token), PushDevice>();
        foreach (var device in list.Where(x => x.Kind == PushDeviceKind.Browser))
        {
            var key = (device.Scope, PushDeviceTokens.Normalize(device.Token));
            if (!newest.TryGetValue(key, out var kept) || device.RegisteredAt > kept.RegisteredAt)
            {
                newest[key] = device;
            }
        }

        if (newest.Count == list.Count(x => x.Kind == PushDeviceKind.Browser))
        {
            return list;
        }

        var keep = newest.Values.ToHashSet(ReferenceEqualityComparer.Instance);
        return [.. list.Where(x => x.Kind != PushDeviceKind.Browser || keep.Contains(x))];
    }
}
