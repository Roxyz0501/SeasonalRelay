using System.Text.Json;
using SeasonalRelay;

internal static class StorageTests
{
    public static int Run()
    {
        var checks = 0;
        void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException("Storage test failed: " + name);
            checks++;
        }

        DirectoryInfo? project = new(AppContext.BaseDirectory);
        while (project != null && !File.Exists(Path.Combine(project.FullName, "SeasonalRelay", "ConfigurationStore.cs")))
            project = project.Parent;
        if (project == null) throw new DirectoryNotFoundException("Missing Seasonal Relay source directory.");
        var root = Path.Combine(project.FullName, "test-output", "storage-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "config.json");
        string[] Backups() => Directory.GetFiles(root, "config.json.bak.*").OrderDescending(StringComparer.Ordinal).ToArray();
        static Configuration Read(string file) => JsonSerializer.Deserialize<Configuration>(File.ReadAllBytes(file))!;

        long now = 0;
        Action? duringWrite = null;
        using var store = new ConfigurationStore(path, clock: () => now, beforeCommit: () => duringWrite?.Invoke());
        Check(store.Value is { Version: 1, Language: null, SkipLocked: false, NotifyOnFinish: true, QuestMinutes: 30 }, "defaults");
        for (var i = 0; i < 3; i++) { now += 60_000; store.Tick(); }
        Check(store.Attempts == 0 && !File.Exists(path), "no writes in three idle periods");
        store.Edit(c => c.Language = "ja");
        for (var i = 0; i < 100; i++) store.Edit(c => c.QuestMinutes = 12 + i % 21);
        store.Edit(c => { c.QuestMinutes = 17; c.SkipLocked = false; c.NotifyOnFinish = true; });
        now += 59_999;
        store.Tick();
        Check(store.Attempts == 0 && store.Value.QuestMinutes == 17, "immediate edit without eager writes");
        now++;
        store.Tick();
        Check(store.Writes == 1 && Read(path) is { QuestMinutes: 17, SkipLocked: false, NotifyOnFinish: true, Language: "ja" },
            "102 edits coalesced after 60 seconds");
        var initialBytes = new FileInfo(path).Length;
        Check(store.LogicalBytes == initialBytes, "logical bytes for first commit");
        store.Edit(c => c.QuestMinutes = 99);
        Check(store.Value.QuestMinutes == 90, "upper time bound");
        store.Edit(c => c.QuestMinutes = 0);
        Check(store.Value.QuestMinutes == 5, "lower time bound");
        store.Edit(c => c.QuestMinutes = 17);
        for (var i = 0; i < 3; i++) { now += 60_000; store.Tick(); }
        Check(store.Attempts == 1 && Backups().Length == 0, "reverted edits and idle periods");

        store.Edit(c => c.QuestMinutes = 18);
        store.Flush();
        store.Flush();
        Check(store.Writes == 2 && Read(path).QuestMinutes == 18, "logout flush coalescing");
        duringWrite = () =>
        {
            store.Edit(c => c.QuestMinutes = 20);
            store.Flush();
        };
        store.Edit(c => c.QuestMinutes = 19);
        store.Flush();
        duringWrite = null;
        Check(store.Writes == 3 && Read(path).QuestMinutes == 19 && store.Value.QuestMinutes == 20, "edit during commit");
        Parallel.For(0, 16, _ => store.Flush());
        Check(store.Writes == 4 && Read(path).QuestMinutes == 20, "single writer and pending edit preserved");
        store.Edit(c => c.QuestMinutes = 21);
        store.Flush();
        store.Edit(c => c.QuestMinutes = 22);
        store.Dispose();
        Check(store.Writes == 6 && Read(path).QuestMinutes == 22, "shutdown flush");
        store.Edit(c => c.QuestMinutes = 23);
        now += 60_000;
        store.Tick();
        store.Retry();
        store.Flush();
        store.Dispose();
        Check(store.Writes == 6 && store.Value.QuestMinutes == 22, "nothing accepted after shutdown");
        Check(Backups().Select(file => Read(file).QuestMinutes).SequenceEqual([21, 20, 19]), "three prior commits");
        Check(store.LogicalBytes == initialBytes * 6, "logical bytes for equal-size commits");
        using (var restart = new ConfigurationStore(path))
            Check(restart.Writes == 0 && restart.Value is { QuestMinutes: 22, Language: "ja" }, "valid primary takes priority");

        File.WriteAllText(path, "{");
        File.WriteAllText(Backups()[0], JsonSerializer.Serialize(new Configuration { QuestMinutes = 97 }));
        using var recovered = new ConfigurationStore(path);
        Check(recovered.Notice == "ConfigRecovered" && recovered.Writes == 1 && Read(path).QuestMinutes == 20,
            "restore newest valid generation");
        Check(File.ReadAllText(Directory.GetFiles(root, "config.json.corrupt.*").Single()) == "{" &&
            Backups().Length == 3, "damaged primary quarantined, no rotation on recovery");
        var notices = new List<string>();
        bool fault = true;
        using var blocked = new ConfigurationStore(path, (key, _) => notices.Add(key), () => now, () =>
        {
            if (fault) File.WriteAllText(Directory.GetFiles(root, "config.json.tmp.*").Single(), "broken");
        });
        var prior = Backups();
        blocked.Edit(c => c.Language = "ko");
        for (var i = 0; i < 10; i++) { now += 60_000; blocked.Tick(); }
        Check(blocked.Attempts == 3 && blocked.Writes == 0 && blocked.Notice == "ConfigSaveStopped", "bounded failures");
        Check(notices.SequenceEqual(["ConfigSaveFailed", "ConfigSaveStopped"]), "deduplicated notices");
        Check(Read(path).Language == "ja" && prior.SequenceEqual(Backups()) &&
            !Directory.EnumerateFiles(root, "*.tmp.*").Any(), "no generation rotation on invalid staging");
        fault = false;
        blocked.Retry();
        Check(blocked.Writes == 1 && blocked.Notice == "" && Read(path).Language == "ko", "manual retry");

        const string newer = """{"Version":2}""";
        File.WriteAllText(path, newer);
        using var future = new ConfigurationStore(path);
        future.Edit(c => c.Language = "fr");
        future.Retry();
        future.Dispose();
        Check(future.Notice == "ConfigUnsupported" && future.Writes == 0 && File.ReadAllText(path) == newer,
            "future version protected even with valid older backups");
        var other = Path.Combine(root, "other.json");
        File.WriteAllText(other, """{"Version":1,"Language":7,"SkipLocked":false,"NotifyOnFinish":true,"QuestMinutes":24}""");
        using (var language = new ConfigurationStore(other))
            Check(language.Value is { Language: null, SkipLocked: false, NotifyOnFinish: true, QuestMinutes: 24 },
                "bad language does not erase settings");
        File.WriteAllText(other, "[]");
        using var damaged = new ConfigurationStore(other);
        Check(damaged.Notice == "ConfigDamaged" && damaged.Value.QuestMinutes == 30, "no usable backup");
        Console.WriteLine($"Configuration: {checks} checks. Idle 0 writes, 102 edits -> 1 commit / {initialBytes} bytes. " +
            $"Normal sequence {store.Writes} commits / {store.LogicalBytes} logical bytes. " +
            $"Recovery {recovered.Writes} / {recovered.LogicalBytes}. Faults and retry {blocked.Attempts} attempts / " +
            $"{blocked.Writes} commits / {blocked.LogicalBytes} logical staged bytes.");
        return checks;
    }
}
