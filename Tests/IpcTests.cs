using System.Reflection;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Ipc.Exceptions;
using SeasonalRelay;

internal static class IpcTests
{
    public class Proxy : DispatchProxy
    {
        private Func<MethodInfo, object?[], object?> handler = null!;

        public static T For<T>(Func<MethodInfo, object?[], object?> invoke) where T : class
        {
            var instance = Create<T, Proxy>();
            ((Proxy)(object)instance).handler = invoke;
            return instance;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args) => handler(method!, args ?? []);
    }

    private sealed class Gate(string name, object? result, object?[] expected)
    {
        public bool Available = true;
        public int Calls;
        public object? Result = result;

        public object? Invoke(MethodInfo method, object?[] args)
        {
            if (method.Name == "get_HasFunction") return Available;
            if (!Available || method.Name != "InvokeFunc" || !args.SequenceEqual(expected))
                throw new InvalidOperationException($"Unexpected IPC invocation {name}.{method.Name}");
            Calls++;
            if (Result is Exception error) throw error;
            return Result;
        }
    }

    public static int Run()
    {
        var checks = 0;
        void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException("IPC test failed: " + message);
            checks++;
        }

        var gates = new Dictionary<string, (Type Type, object Subscriber, Gate Gate)>();
        Gate Add<T>(string name, object? result, params object?[] expected) where T : class
        {
            var gate = new Gate(name, result, expected);
            gates.Add(name, (typeof(T), Proxy.For<T>(gate.Invoke), gate));
            return gate;
        }

        var pi = Proxy.For<IDalamudPluginInterface>((method, args) =>
        {
            if (method.Name != "GetIpcSubscriber" || args is not [string name] ||
                !gates.TryGetValue(name, out var channel) || method.ReturnType != channel.Type)
                throw new InvalidOperationException($"Unknown IPC name or signature {method}, {args.FirstOrDefault()}");
            return channel.Subscriber;
        });

        var target = new Character(ulong.MaxValue, "Test Hero", "WorldB");
        var other = target with { Cid = 1, World = "WorldA" };
        var ids = Add<ICallGateSubscriber<List<ulong>>>("AutoRetainer.GetRegisteredCIDs", new List<ulong> { target.Cid });
        var rows = Add<ICallGateSubscriber<List<Character>>>("AutoRetainer.GetConfig.OfflineData",
            new List<Character> { other, target });
        var busy = Add<ICallGateSubscriber<bool>>("AutoRetainer.PluginState.IsBusy", false);
        var multi = Add<ICallGateSubscriber<bool>>("AutoRetainer.GetMultiModeEnabled", false);
        var change = Add<ICallGateSubscriber<string, string, int?>>("Lifestream.ChangeCharacter",
            0, target.Name, target.World);
        var ar = new RetainerClient(pi);
        Check(ar.ReadRoster().SequenceEqual([target]) && ids.Calls == 1 && rows.Calls == 1, "two roster calls");
        change.Available = false;
        Check(!ar.CanSwitch && !ar.Relog(target), "missing switch provider");
        change.Available = true;
        busy.Result = true;
        Check(ar.Busy && !ar.Relog(target), "busy provider");
        busy.Result = false;
        multi.Result = true;
        Check(ar.MultiMode && !ar.Relog(target), "active multi mode");
        multi.Result = false;
        Check(ids.Calls == 1 && rows.Calls == 1 && change.Calls == 0, "blocked without fetching or switching");
        ids.Result = new List<ulong> { other.Cid };
        Check(!ar.Relog(target), "registration removed after selection");
        ids.Result = new List<ulong> { target.Cid };
        rows.Result = new List<Character> { target with { Name = "Renamed Hero" } };
        Check(!ar.Relog(target) && change.Calls == 0, "stale name");
        rows.Result = new List<Character> { target };
        foreach (int? code in new int?[] { 1, 2, 3, null, 0 })
        {
            change.Result = code;
            int before = change.Calls;
            Check(ar.Relog(target) == (code == 0) && change.Calls == before + 1, $"switch result {code}");
        }

        const string quest = "5464";
        var running = Add<ICallGateSubscriber<bool>>("Questionable.IsRunning", false);
        var current = Add<ICallGateSubscriber<string?>>("Questionable.GetCurrentQuestId", null);
        var path = Add<ICallGateSubscriber<string, bool>>("Questionable.HasQuestPath", true, quest);
        var complete = Add<ICallGateSubscriber<string, bool>>("Questionable.IsQuestComplete", false, quest);
        var accepted = Add<ICallGateSubscriber<string, bool>>("Questionable.IsQuestAccepted", false, quest);
        var ready = Add<ICallGateSubscriber<string, bool>>("Questionable.IsReadyToAcceptQuest", true, quest);
        const string lockGate = "Questionable.IsQuestLocked";
        var locked = Add<ICallGateSubscriber<string, bool>>(lockGate, true, quest);
        var start = Add<ICallGateSubscriber<string, bool>>("Questionable.StartSingleQuest", true, quest);
        var stop = Add<ICallGateSubscriber<string, bool>>("Questionable.Stop", true, "Seasonal Relay");
        var q = new QuestClient(pi);
        foreach (var (name, channel) in gates.Where(x => x.Key.StartsWith("Questionable.", StringComparison.Ordinal)))
        {
            if (name == lockGate) continue;
            channel.Gate.Available = false;
            Check(!q.Available, "required provider " + name);
            channel.Gate.Available = true;
        }
        Check(q.Available, "required functions available");
        locked.Available = false;
        q.PrepareSwitch(quest);
        Check(q.Available && locked.Calls == 0, "missing optional seasonal lock provider");
        locked.Available = true;
        q.PrepareSwitch(quest);
        Check(locked.Calls == 1, "refresh the festival snapshot even when the outgoing character is locked");
        locked.Result = new IpcNotReadyError(lockGate);
        q.PrepareSwitch(quest);
        Check(locked.Calls == 2, "optional provider unregistered during preparation without a retry");
        locked.Result = false;
        q.PrepareSwitch(quest);
        Check(locked.Calls == 3 && ready.Calls == 0 && accepted.Calls == 0 && complete.Calls == 0 &&
            start.Calls == 0 && stop.Calls == 0, "preparation does not decide eligibility or control quest execution");
        Check(q.HasPath(quest) && !q.Complete(quest) && !q.Accepted(quest) && q.Ready(quest), "ready quest");
        path.Result = ready.Result = false;
        complete.Result = accepted.Result = true;
        Check(!q.HasPath(quest) && q.Complete(quest) && q.Accepted(quest) && !q.Ready(quest), "updated flags");
        Check(!q.Stop(quest) && stop.Calls == 0, "idle stop");
        start.Result = false;
        Check(!q.StartSingle(quest), "single quest rejected");
        start.Result = true;
        Check(q.StartSingle(quest) && start.Calls == 2, "single quest accepted");
        running.Result = true;
        Check(!q.StartSingle(quest) && start.Calls == 2, "no overlapping quest");
        Check(!q.Stop(quest), "unknown ownership");
        current.Result = "5465";
        Check(!q.Stop(quest) && !q.Stop("") && stop.Calls == 0, "foreign quest remains active");
        current.Result = quest;
        Check(q.Stop(quest) && stop.Calls == 1, "stop matching quest");
        return checks;
    }
}
