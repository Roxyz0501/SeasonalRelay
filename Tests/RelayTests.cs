using SeasonalRelay;
using Slot = FFXIVClientStructs.FFXIV.Client.Game.GameMain.Festival;

internal static class RelayTests
{
    private static readonly Character First = new(1, "One Test", "WorldA");
    private static readonly Character Second = new(2, "One Test", "WorldB");
    private static readonly EventQuest A = new("5377", "Beginning", 15, 0, 4);
    private static readonly EventQuest B = new("102", "Ending", 15, 1, 3);
    private const ushort Festival = 167;

    // Account transitions, IPC acknowledgement, progress flags and time advance independently.
    private sealed class Scenario : IRelayHost
    {
        public Scenario() => Relay = new Relay(this);
        public Relay Relay { get; }
        public ulong Cid { get; set; } = First.Cid;
        public bool Safe { get; set; } = true;
        public bool MultiMode { get; set; }
        public bool Busy { get; set; }
        public bool CanSwitch { get; set; } = true;
        public bool Running { get; set; }
        public string? Current { get; set; }
        public bool SwitchAccepted = true, StartAccepted = true;
        public string? MissingPath, Locked;
        public int CompletionChecks;
        public Slot[] Slots = [new() { Id = 257 }, new() { Id = 256, Phase = 3 }, new() { Id = 120 },
            new() { Id = Festival, Phase = 1 }, default, default, default, default];
        public readonly HashSet<(ulong, string)> Completed = [];
        public readonly List<(ulong, string)> Starts = [];
        public readonly List<Character> Switches = [];
        public readonly List<string> Stops = [];
        private long now;

        public FestivalReading ReadFestival(uint festival) => FestivalReading.Read(Slots, festival);
        public bool HasPath(string id) => id != MissingPath;
        public bool Complete(string id) { CompletionChecks++; return Completed.Contains((Cid, id)); }
        public bool CanRun(string id) => id != Locked;
        public bool Switch(Character target, string id) { Switches.Add(target); return SwitchAccepted; }
        public bool StartSingle(string id) { Starts.Add((Cid, id)); return StartAccepted; }
        public bool Stop(string id)
        {
            if (!Running || Current != id) return false;
            Stops.Add(id);
            Running = false;
            return true;
        }

        public void Begin(Character[]? roster = null, EventQuest[]? plan = null, bool confirmed = true,
            bool skip = false, int minutes = 5) =>
            Relay.Begin(roster ?? [First], Festival, plan ?? [A],
                new Configuration { SkipLocked = skip, QuestMinutes = minutes }, confirmed, now);
        public void Tick(long elapsed = 0) => Relay.Tick(now += elapsed);
        public void Settle() { Tick(); Tick(3500); }
        public void Observe(string id) { Current = id; Running = true; Tick(100); }
        public void Finish(string id)
        {
            Completed.Add((Cid, id));
            Running = false;
            Current = null;
            Tick();
            Tick(2000);
        }
    }

    public static int Run()
    {
        int checks = 0;
        void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException("Relay test failed: " + message);
            checks++;
        }
        void Failed(Scenario s, string status)
        {
            Check(s.Relay.Stage == Stage.Error && s.Relay.Status == status && !s.Relay.Active,
                $"expected {status}, got {s.Relay.Stage}/{s.Relay.Status}");
        }
        void Blocked(Scenario s, string expected, Character[]? roster = null, EventQuest[]? plan = null,
            bool confirmed = true)
        {
            s.Begin(roster, plan, confirmed);
            s.Settle();
            Failed(s, expected);
            Check(s.Starts.Count + s.Switches.Count + s.Stops.Count == 0, "preflight issued a command");
        }

        Check(SeasonCatalog.InPhase(3, 3, 4) && !SeasonCatalog.InPhase(2, 3, 4) &&
              !SeasonCatalog.InPhase(4, 3, 4) && SeasonCatalog.InPhase(5, 3, 0), "festival boundaries");
        Check(SeasonCatalog.Order([(3, [7]), (7, [5]), (5, [999])]).SequenceEqual(new ushort[] { 5, 7, 3 }),
            "order prerequisites without external quests");
        Check(SeasonCatalog.Order([(2, [3]), (3, [2])]).Length == 0, "cyclic prerequisites");
        Check(RetainerClient.FilterRoster([1, 2], [Second, First, new(3, "Hidden", "WorldC")])
            .SequenceEqual([Second, First]), "registered characters, home world and offline order");
        Check(RetainerClient.FilterRoster([1], [First, First with { Name = "Duplicate" }]).Length == 0,
            "ambiguous CID");
        Check(RetainerClient.FilterRoster([1], [First, new(8, "ONE TEST", "worlda")]).Length == 0,
            "hidden duplicate address");
        Check(RetainerClient.FilterRoster([0, 1, 2, 3, 4, 5, 6, 7], [null!, new(0, "Zero", "A"),
            new(1, "", "A"), new(2, "Bad@Name", "B"), new(3, "Three", "UNKNOWN"),
            new(4, "Four", "B#"), new(5, "Five ", "B"), new(6, "Six", "/B"),
            new(7, "Sev\nen", "B")]).Length == 0, "invalid AutoRetainer entries");

        Blocked(new(), "SelectHint", []);
        Blocked(new(), "SelectHint", [First, First]);
        Blocked(new(), "SelectHint", [First with { Cid = 0 }]);
        Blocked(new(), "SelectHint", plan: [A, A]);
        Blocked(new(), "SelectHint", plan: []);
        Blocked(new() { Cid = 0 }, "Login");
        Blocked(new() { Safe = false }, "Login");
        Blocked(new() { MultiMode = true }, "Multi");
        Blocked(new() { Running = true }, "Busy");
        Blocked(new() { Busy = true }, "Busy");
        Blocked(new(), "Confirm", [First, Second], confirmed: false);
        Blocked(new() { CanSwitch = false }, "Missing", [Second]);
        Blocked(new() { Slots = [new() { Id = Festival, Phase = 0 }] }, "Unavailable", plan: [A, B]);
        Blocked(new() { Slots = new Slot[8] }, "UnknownFestival", [Second]);
        Blocked(new() { Slots = [] }, "UnknownFestival");
        Blocked(new() { Slots = [new() { Id = 257 }] }, "Unavailable");
        Blocked(new() { MissingPath = B.Id }, "NoPath", plan: [A, B]);

        var s = new Scenario();
        Character[] selected = [First, Second];
        EventQuest[] plan = [A, B];
        s.Completed.Add((First.Cid, A.Id));
        s.Begin(selected, plan);
        selected[1] = First;
        plan[1] = A;
        s.Settle();
        Check(s.Relay.Entries[0].Already == 1 && s.Relay.Quest == B && s.Starts.Count == 0,
            "skip completed and preserve original plan");
        s.Settle();
        s.Begin([Second]); // Repeated clicks must not restart or replace the plan.
        s.Tick(100);
        s.Tick(1000);
        s.Observe(B.Id);
        s.Completed.Add((First.Cid, B.Id));
        s.Tick(4000);
        Check(s.Relay.Stage == Stage.Running && s.Relay.Processed == 1 && s.Starts.Count == 1,
            "one start, wait for controller to stop even if completion is known");
        s.Running = false;
        s.Tick();
        s.Tick(1999);
        Check(s.Relay.Index == 0, "completion quiet period");
        s.Tick(1);
        Check(s.Relay.Index == 1 && s.Relay.Target?.Character == Second && s.Relay.Quest == A,
            "advance to second character and reset quest index");
        s.Settle();
        s.Tick(8000);
        s.Relay.Logout();
        s.Cid = 0;
        s.Tick(1000);
        Check(s.Relay.Stage == Stage.Switching && s.Switches.SequenceEqual([Second]), "switch only once");
        s.Cid = Second.Cid;
        s.Busy = true;
        s.Tick(5000);
        s.Busy = false;
        s.Tick();
        s.Tick(3499);
        Check(s.Starts.Count == 1 && s.Relay.Stage == Stage.Waiting, "wait for a stable login");
        s.Tick(1);
        s.Observe(A.Id);
        s.Finish(A.Id);
        s.Settle();
        s.Observe(B.Id);
        s.Finish(B.Id);
        s.Tick(900_000);
        Check(s.Relay.Stage == Stage.Finished && s.Relay.Processed == 4 && s.Relay.Total == 4 &&
              s.Relay.Target == null && s.Relay.Entries[0].Done == 1 && s.Relay.Entries[1].Done == 2,
            "all character totals");
        Check(s.Starts.SequenceEqual([(First.Cid, B.Id), (Second.Cid, A.Id), (Second.Cid, B.Id)]) &&
              s.Switches.Count == 1 && s.Stops.Count == 0, "command order and no final logout");

        s = new() { CanSwitch = false, Locked = A.Id };
        s.Begin(confirmed: false);
        s.Settle();
        Failed(s, "Locked");
        s = new() { Locked = A.Id };
        s.Begin(plan: [A, B], skip: true);
        s.Settle();
        s.Settle();
        s.Finish(B.Id);
        Check(s.Relay.Stage == Stage.Partial && s.Relay.Entries[0].Skipped == 1 &&
              s.Starts.SequenceEqual([(First.Cid, B.Id)]), "skip locked without reporting full success");

        s = new();
        s.Begin();
        s.Tick();
        s.Safe = false;
        s.Tick(3500);
        s.Safe = true;
        s.Tick();
        s.Tick(3499);
        Check(s.Starts.Count == 0, "safety interruption resets settlement");
        s.Slots[3].Phase = 4;
        s.Tick(1);
        Failed(s, "Unavailable");
        Check(s.Starts.Count == 0, "event expired before command");
        s = new(); s.Begin(); s.MissingPath = A.Id; s.Settle(); Failed(s, "NoPath");
        s = new(); s.Begin(); s.Running = true; s.Settle(); Failed(s, "Busy");
        s = new(); s.Begin(); s.MultiMode = true; s.Tick(); Failed(s, "Multi");
        s = new(); s.Begin([Second]); s.CanSwitch = false; s.Settle(); Failed(s, "Missing");
        s = new() { SwitchAccepted = false };
        s.Begin([Second]); s.Settle(); s.Settle(); Failed(s, "SwitchError");
        Check(s.Switches.Count == 1 && s.Starts.Count == 0, "rejected switch never retried");
        s = new() { StartAccepted = false };
        s.Begin(); s.Settle(); s.Settle(); Failed(s, "Rejected");
        Check(s.Starts.Count == 1 && s.Stops.Count == 0, "rejected start never retried");

        s = new(); s.Begin([Second]); s.Settle(); s.Cid = 3; s.Tick(); Failed(s, "Wrong");
        s = new(); s.Begin([Second]); s.Settle(); s.Cid = 0; s.Tick();
        s.Cid = First.Cid; s.Tick(); Failed(s, "Wrong");
        s = new(); s.Begin([Second]); s.Settle(); s.Tick(180_000); Failed(s, "Timeout");
        Check(s.Switches.Count == 1 && s.Starts.Count == 0, "unconfirmed login never triggers a quest");
        s = new(); s.Begin(); s.Busy = true; s.Tick(120_000); Failed(s, "Timeout");
        s = new(); s.Begin(minutes: 0); s.Settle(); s.Observe(A.Id); s.Tick(299_899);
        Check(s.Relay.Active, "minimum timeout enforced");
        s.Tick(1); Failed(s, "Timeout");
        Check(s.Stops.SequenceEqual([A.Id]), "timeout stops owned quest");

        s = new(); s.Begin(); s.Settle(); s.Observe(A.Id); s.Slots[3] = default;
        s.Tick(); Failed(s, "Unavailable");
        Check(s.Stops.SequenceEqual([A.Id]), "expired event stops its own quest");

        // Town -> logout -> inn (eight empty slots) -> town. The target may stay in
        // the inn until Questionable starts moving it, so waiting for slots would deadlock.
        s = new(); s.Begin([First, Second]); s.Settle(); s.Observe(A.Id); s.Finish(A.Id);
        s.Settle(); s.Relay.Logout(); s.Cid = 0; s.Tick(45_000);
        var town = s.Slots;
        s.Cid = Second.Cid; s.Slots = new Slot[8]; s.Settle(); s.Observe(A.Id); s.Tick(6000);
        Check(s.Relay.Stage == Stage.Running && s.Switches.SequenceEqual([Second]) &&
            s.Starts.SequenceEqual([(First.Cid, A.Id), (Second.Cid, A.Id)]) && s.Stops.Count == 0,
            "inn login after completed quest starts exactly once on the next character");
        s.Slots = town; s.Finish(A.Id);
        Check(s.Relay.Stage == Stage.Finished && s.Relay.Processed == 2, "town slots recover after inn");
        s.Slots = new Slot[8]; s.Begin(); s.Settle(); Failed(s, "UnknownFestival");
        Check(s.Starts.Count == 2 && s.Switches.Count == 1, "a fresh run never reuses previous data");

        s = new(); s.Begin([Second]); s.Settle(); s.Cid = Second.Cid; s.Slots = new Slot[8];
        s.Completed.Add((Second.Cid, A.Id)); s.Settle();
        Check(s.Relay.Stage == Stage.Finished && s.Relay.Entries[0].Already == 1 && s.Starts.Count == 0,
            "completed quest skipped after inn login");
        s = new(); s.Begin([Second]); s.Settle(); s.Cid = Second.Cid; s.Slots = new Slot[8];
        s.Locked = A.Id; s.Settle(); Failed(s, "Locked");
        Check(s.Starts.Count == 0, "cached phase does not bypass character requirements");
        s = new(); s.Begin([Second]); s.Settle(); s.Cid = Second.Cid; s.Slots = new Slot[8];
        s.Settle(); s.Observe(A.Id); s.Slots = town; s.Slots[3].Phase = 4; s.Tick();
        Failed(s, "Unavailable");
        Check(s.Stops.SequenceEqual([A.Id]), "new live phase supersedes an earlier observation immediately");

        s = new(); s.Begin(plan: [A, B], minutes: 10); s.Settle(); s.Observe(A.Id);
        s.Slots = new Slot[8]; s.Tick(290_000); s.Tick(10_000); s.Finish(A.Id); s.Settle();
        Check(s.Relay.Status == "AwaitFestival" && s.Relay.Processed == 1 && s.Stops.Count == 0 &&
            s.Starts.Count == 1, "empty readings cannot renew a snapshot or interrupt completion");
        var checksBeforeWait = s.CompletionChecks;
        for (var i = 0; i < 10; i++) s.Tick(500);
        Check(s.Relay.Active && s.CompletionChecks == checksBeforeWait, "no repeated completion checks while waiting");
        s.Slots[3] = new() { Id = Festival, Phase = 1 }; s.Tick(500);
        Check(s.Relay.Stage == Stage.Running && s.Starts.Count == 2, "resume when live data returns");
        s = new(); s.Begin(plan: [A, B], minutes: 10); s.Settle(); s.Observe(A.Id);
        s.Slots = new Slot[8]; s.Tick(300_000); s.Finish(A.Id); s.Settle(); s.Tick(116_500);
        Failed(s, "UnknownFestival");
        Check(s.Starts.Count == 1 && s.Stops.Count == 0, "missing data has its own bounded wait");
        s = new(); s.Begin([First, Second], minutes: 10); s.Settle(); s.Observe(A.Id);
        s.Slots = new Slot[8]; s.Tick(300_000); s.Finish(A.Id); s.Settle(); s.Relay.Cancel();
        Check(s.Switches.Count == 0 && s.Relay.Stage == Stage.Cancelled, "no stale switch and cancel while waiting");

        s = new(); s.Begin(plan: [A, B]); s.Settle(); s.Observe(A.Id);
        s.Slots[3].Phase = 3; s.Tick(500); s.Slots = new Slot[8]; s.Finish(A.Id); s.Settle();
        Failed(s, "Unavailable");
        Check(s.Starts.Count == 1, "use the latest phase even when the next quest has narrower limits");
        s = new(); s.Begin(); s.Settle(); s.Observe(A.Id); s.Cid = 0; s.Tick(5000);
        Check(s.Relay.Stage == Stage.Running && s.Starts.Count == 1, "player unavailable during a zone transfer");
        s.Cid = First.Cid; s.Finish(A.Id);
        Check(s.Relay.Stage == Stage.Finished && s.Starts.Count == 1, "same player returns from zone transfer");
        s = new(); s.Begin(); s.Settle(); s.Tick(); s.Tick(12_000); Failed(s, "Interrupted");
        Check(s.Relay.Processed == 0 && s.Starts.Count == 1, "idle without completion never succeeds");
        s = new(); s.Begin(); s.Settle(); s.Observe(A.Id); s.Observe(B.Id); Failed(s, "Interrupted");
        Check(s.Stops.Count == 0 && s.Running, "do not stop a different quest");
        s = new(); s.Begin(); s.Settle(); s.Observe(A.Id); s.Cid = Second.Cid; s.Tick(); Failed(s, "Wrong");
        Check(s.Stops.Count == 0, "do not issue a stop on a different character");
        s = new(); s.Begin(); s.Settle(); s.Observe(A.Id); s.Relay.Logout(); Failed(s, "Wrong");
        s = new(); s.Begin(); s.Settle(); s.Observe(A.Id); s.Relay.Cancel(); s.Relay.Cancel(); s.Settle();
        Check(s.Relay.Stage == Stage.Cancelled && s.Stops.SequenceEqual([A.Id]) && s.Starts.Count == 1,
            "cancel is idempotent");
        s = new(); s.Begin([Second]); s.Settle(); s.Relay.Cancel(); s.Cid = Second.Cid; s.Settle();
        Check(s.Relay.Stage == Stage.Cancelled && s.Switches.Count == 1 && s.Starts.Count == 0,
            "cancel during a switch prevents all following actions");
        return checks;
    }
}
