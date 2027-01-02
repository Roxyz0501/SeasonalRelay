using System;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Ipc.Exceptions;

namespace SeasonalRelay;

internal sealed class QuestClient(IDalamudPluginInterface pi)
{
    private readonly ICallGateSubscriber<bool> running = pi.GetIpcSubscriber<bool>("Questionable.IsRunning");
    private readonly ICallGateSubscriber<string?> current = pi.GetIpcSubscriber<string?>("Questionable.GetCurrentQuestId");
    private readonly ICallGateSubscriber<string, bool> path = pi.GetIpcSubscriber<string, bool>("Questionable.HasQuestPath");
    private readonly ICallGateSubscriber<string, bool> complete = pi.GetIpcSubscriber<string, bool>("Questionable.IsQuestComplete");
    private readonly ICallGateSubscriber<string, bool> accepted = pi.GetIpcSubscriber<string, bool>("Questionable.IsQuestAccepted");
    private readonly ICallGateSubscriber<string, bool> ready = pi.GetIpcSubscriber<string, bool>("Questionable.IsReadyToAcceptQuest");
    private readonly ICallGateSubscriber<string, bool> locked = pi.GetIpcSubscriber<string, bool>("Questionable.IsQuestLocked");
    private readonly ICallGateSubscriber<string, bool> start = pi.GetIpcSubscriber<string, bool>("Questionable.StartSingleQuest");
    private readonly ICallGateSubscriber<string, bool> stop = pi.GetIpcSubscriber<string, bool>("Questionable.Stop");

    public bool Available => running.HasFunction && current.HasFunction &&
        path.HasFunction && complete.HasFunction && accepted.HasFunction && ready.HasFunction &&
        start.HasFunction && stop.HasFunction;

    public bool Running => running.InvokeFunc();
    public string? Current => current.InvokeFunc();

    public bool HasPath(string id) => path.InvokeFunc(id);
    public bool Complete(string id) => complete.InvokeFunc(id);
    public bool Accepted(string id) => accepted.InvokeFunc(id);
    public bool Ready(string id) => ready.InvokeFunc(id);

    // Reading the seasonal lock refreshes Questionable's festival snapshot before
    // entering a territory with empty festival slots. Eligibility belongs to the next character.
    public void PrepareSwitch(string id)
    {
        if (!locked.HasFunction) return;
        try { _ = locked.InvokeFunc(id); }
        catch (IpcNotReadyError) { /* The optional provider was unregistered between calls. */ }
    }

    public bool StartSingle(string id) => !Running && start.InvokeFunc(id);

    // Stop is global. The caller supplies the ID of its own outstanding request.
    public bool Stop(string id) => !string.IsNullOrEmpty(id) && Running &&
        string.Equals(Current, id, StringComparison.Ordinal) && stop.InvokeFunc("Seasonal Relay");
}
