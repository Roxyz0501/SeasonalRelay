namespace SeasonalRelay;

// A command is issued at most once. The next tick must observe its effect independently.
internal interface IRelayHost
{
    ulong Cid { get; }
    bool Safe { get; }
    bool MultiMode { get; }
    bool Busy { get; }
    bool CanSwitch { get; }
    bool Switch(Character target);
    bool Active(uint festival, string id);
    bool Running { get; }
    string? Current { get; }
    bool HasPath(string id);
    bool Complete(string id);
    bool CanRun(string id);
    bool StartSingle(string id);
    bool Stop(string id);
}

internal enum Stage { Idle, Waiting, Switching, Running, Finished, Partial, Cancelled, Error }

internal sealed class Entry(Character character)
{
    public Character Character { get; } = character;
    public int Done, Already, Skipped;
    public int Count => Done + Already + Skipped;
}

internal sealed class Relay(IRelayHost host)
{
    private const long Settlement = 3500, SwitchTimeout = 180_000, WaitTimeout = 120_000;
    private long deadline, stableSince = -1, idleSince = -1, startedAt;
    private int minutes;
    private uint festival;
    private ulong expected;
    private bool skipLocked, switchedOut, observed;
    private string? owned;
    private EventQuest[] quests = [];

    public Stage Stage { get; private set; }
    public string Status { get; private set; } = "Idle";
    public Entry[] Entries { get; private set; } = [];
    public int Index { get; private set; }
    public bool Active => Stage is Stage.Waiting or Stage.Switching or Stage.Running;
    public Entry? Target => Index < Entries.Length ? Entries[Index] : null;
    public EventQuest? Quest => Target is { } e && e.Count < quests.Length ? quests[e.Count] : null;
    public int Total => Entries.Length * quests.Length;
    public int Processed => Entries.Sum(e => e.Count);

    public void Begin(IReadOnlyList<Character> selected, uint eventId, EventQuest[] plan,
        Configuration settings, bool switchAllowed, long now)
    {
        if (Active) return;
        Entries = [];
        Index = 0;
        owned = null;
        if (selected.Count == 0 || eventId == 0 || plan.Length == 0 ||
            selected.Any(c => c.Cid == 0) || selected.DistinctBy(c => c.Cid).Count() != selected.Count ||
            plan.DistinctBy(q => q.Id).Count() != plan.Length)
        { Fail("SelectHint"); return; }

        expected = host.Cid;
        if (expected == 0 || !host.Safe) { Fail("Login"); return; }
        if (host.MultiMode) { Fail("Multi"); return; }
        if (host.Busy || host.Running) { Fail("Busy"); return; }
        if (selected.Any(c => c.Cid != expected) && (!switchAllowed || !host.CanSwitch))
        { Fail(switchAllowed ? "Missing" : "Confirm"); return; }
        foreach (var quest in plan)
        {
            if (!host.Active(eventId, quest.Id)) { Fail("Unavailable"); return; }
            if (!host.HasPath(quest.Id)) { Fail("NoPath"); return; }
        }

        Entries = selected.Select(c => new Entry(c)).ToArray();
        festival = eventId;
        quests = [.. plan];
        minutes = Math.Clamp(settings.QuestMinutes, 5, 90);
        skipLocked = settings.SkipLocked;
        Wait(now);
    }

    public void Tick(long now)
    {
        if (!Active) return;
        if (now >= deadline) { Fail("Timeout"); return; }
        var cid = host.Cid;
        var target = Target!.Character;
        if (Stage == Stage.Switching)
        {
            // Until logout, the original character may remain visible for several seconds.
            if (cid == 0) { switchedOut = true; stableSince = -1; return; }
            if (cid != target.Cid)
            {
                if (cid != expected || switchedOut) Fail("Wrong");
                return;
            }
            expected = cid;
            Wait(now);
        }
        // An area load can briefly hide the player. A real logout is handled by Logout().
        // Do not query providers, issue actions, or extend deadlines during this gap.
        if (cid == 0) { stableSince = idleSince = -1; return; }
        if (cid != expected) { Fail("Wrong"); return; }
        if (host.MultiMode) { Fail("Multi"); return; }
        if (Stage == Stage.Running) { Monitor(now); return; }
        if (!host.Safe || host.Busy) { stableSince = -1; return; }
        if (stableSince < 0) stableSince = now;
        if (now - stableSince < Settlement) return;
        if (host.Running) { Fail("Busy"); return; }
        var id = Quest!.Id;
        if (!host.Active(festival, id)) { Fail("Unavailable"); return; }
        if (cid != target.Cid)
        {
            if (!host.CanSwitch) { Fail("Missing"); return; }
            switchedOut = false;
            Set(Stage.Switching, now + SwitchTimeout);
            if (!host.Switch(target)) Fail("SwitchError");
            return;
        }

        if (host.Complete(id)) { Target!.Already++; Advance(now); return; }
        if (!host.HasPath(id)) { Fail("NoPath"); return; }
        if (!host.CanRun(id))
        {
            if (!skipLocked) { Fail("Locked"); return; }
            Target!.Skipped++;
            Advance(now);
            return;
        }
        if (!host.StartSingle(id)) { Fail("Rejected"); return; }
        owned = id;
        observed = false;
        startedAt = now;
        idleSince = -1;
        Set(Stage.Running, now + minutes * 60_000L);
    }

    private void Monitor(long now)
    {
        var safe = host.Safe;
        if (safe && !host.Active(festival, owned!))
        {
            Fail("Unavailable");
            return;
        }
        if (host.Running)
        {
            idleSince = -1;
            var current = host.Current;
            if (current == owned) observed = true;
            else if (current != null && (observed || now - startedAt >= 5000))
                Fail("Interrupted");
            return;
        }
        if (idleSince < 0) idleSince = now;
        // Never count "stopped" as "completed". Wait for both the quest bit and a quiet client.
        if (now - idleSince < 2000 || !safe) return;
        if (host.Complete(owned!))
        {
            owned = null;
            Target!.Done++;
            Advance(now);
        }
        else if (now - idleSince >= 12_000) Fail("Interrupted");
    }

    private void Advance(long now)
    {
        if (Target!.Count == quests.Length) Index++;
        if (Index == Entries.Length)
            Set(Entries.Any(e => e.Skipped != 0) ? Stage.Partial : Stage.Finished);
        else Wait(now);
    }

    public void Logout()
    {
        if (Stage == Stage.Switching) switchedOut = true;
        else if (Active) { owned = null; Fail("Wrong"); }
    }

    public void Cancel()
    {
        if (Active) End(Stage.Cancelled, "Cancelled");
    }

    public void Fail(string reason) => End(Stage.Error, reason);

    private void End(Stage end, string reason)
    {
        var id = owned;
        owned = null;
        Set(end);
        Status = reason;
        if (id == null) return;
        try
        {
            if (host.Cid == expected) host.Stop(id);
        }
        catch { Status = "Missing"; }
    }

    private void Wait(long now)
    {
        stableSince = -1;
        Set(Stage.Waiting, now + WaitTimeout);
    }

    private void Set(Stage stage, long until = 0)
    {
        Stage = stage;
        Status = stage.ToString();
        deadline = until;
    }
}
