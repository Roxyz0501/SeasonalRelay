using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace SeasonalRelay;

public sealed record Character(ulong Cid, string Name, string World)
{
    public string Address => $"{Name}@{World}";
}

internal sealed class RetainerClient(IDalamudPluginInterface pi)
{
    // Dalamud converts the provider's offline rows to our three-field DTO.
    // One batch supplies home worlds. Registered CIDs enforce AutoRetainer's blacklist.
    private readonly ICallGateSubscriber<List<ulong>> registered =
        pi.GetIpcSubscriber<List<ulong>>("AutoRetainer.GetRegisteredCIDs");
    private readonly ICallGateSubscriber<List<Character>> offline =
        pi.GetIpcSubscriber<List<Character>>("AutoRetainer.GetConfig.OfflineData");
    private readonly ICallGateSubscriber<bool> busy =
        pi.GetIpcSubscriber<bool>("AutoRetainer.PluginState.IsBusy");
    private readonly ICallGateSubscriber<bool> multiMode =
        pi.GetIpcSubscriber<bool>("AutoRetainer.GetMultiModeEnabled");
    private readonly ICallGateSubscriber<string, string, int?> changeCharacter =
        pi.GetIpcSubscriber<string, string, int?>("Lifestream.ChangeCharacter");

    // AutoRetainer's busy check includes Lifestream. Its own Relog IPC is title-only.
    public bool Busy => busy.InvokeFunc();
    public bool MultiMode => multiMode.InvokeFunc();
    public bool CanSwitch => changeCharacter.HasFunction;

    public Character[] ReadRoster() => FilterRoster(registered.InvokeFunc(), offline.InvokeFunc());

    public bool Relog(Character target)
    {
        // Revalidate the snapshot before requesting a switch. Success only means
        // the request was accepted. The caller must verify the new in-game CID.
        if (!CanSwitch || MultiMode || Busy || !ReadRoster().Contains(target))
            return false;

        return changeCharacter.InvokeFunc(target.Name, target.World) == 0;
    }

    internal static Character[] FilterRoster(IEnumerable<ulong> registered, IEnumerable<Character> offline)
    {
        var allowed = registered.ToHashSet();
        var seenIds = new HashSet<ulong>();
        var addresses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ambiguous = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<Character>();
        foreach (var row in offline)
        {
            if (row is null || row.Cid == 0)
                continue;

            if (!seenIds.Add(row.Cid))
                allowed.Remove(row.Cid);
            if (!ValidPart(row.Name) || !ValidPart(row.World))
                continue;

            // Lifestream identifies targets by name and home world, even if a
            // conflicting AutoRetainer entry is itself hidden from selection.
            if (!addresses.Add(row.Address))
                ambiguous.Add(row.Address);
            rows.Add(row);
        }

        return rows.Where(row => allowed.Contains(row.Cid) && !ambiguous.Contains(row.Address)).ToArray();
    }

    private static bool ValidPart(string value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 64 && value == value.Trim() &&
        !value.Equals("Unknown", StringComparison.OrdinalIgnoreCase) &&
        !value.Any(c => c is '@' or '#' or '/' || char.IsControl(c));
}
