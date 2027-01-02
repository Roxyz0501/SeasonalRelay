using Dalamud.Game.Command;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Roxyz0501.Dalamud.CommonUi;

namespace SeasonalRelay;

public sealed partial class Plugin : IDalamudPlugin
{
    private const string Command = "/seasonalrelay";
    private const string StopCommand = "stop";
    private readonly IDalamudPluginInterface pi;
    private readonly ICommandManager commands;
    private readonly IFramework framework;
    private readonly IChatGui chat;
    private readonly IClientState client;
    private readonly IPluginLog log;
    private readonly ConfigurationStore settings;
    private readonly LocalizedFonts fonts;
    private readonly CommandInfo commandInfo;
    private readonly StandardPluginCommands commandsTab = new(
        new PluginCommand(Command, Purpose("CommandToggle")),
        new PluginCommand(Command, Purpose("CommandStop"), [StopCommand]));
    private readonly StandardPluginInfo info;
    private readonly CancellationTokenRegistration shutdown, unloading;
    private readonly RetainerClient retainer;
    private readonly QuestClient quest;
    private readonly SeasonCatalog catalog;
    private readonly LiveHost host;
    private readonly Relay relay;
    private readonly object lifecycle = new();
    private volatile bool stopping;
    private bool disposed, open, refresh = true, confirm, start, notify;
    private int drawErrors;
    private long nextTick;
    private string code = "en", issue = "", filter = "";
    private Season[] events = [];
    private Season? season;
    private Character[] roster = [];
    private readonly List<Character> selected = [];
    private readonly HashSet<string> paths = [], chosen = [];

    public Plugin(IDalamudPluginInterface pi, ICommandManager commands, IFramework framework,
        IClientState client, IPlayerState player, IObjectTable objects, ICondition conditions,
        IDataManager data, IChatGui chat, IGameLifecycle lifetime, IPluginLog log)
    {
        this.pi = pi;
        this.commands = commands;
        this.framework = framework;
        this.client = client;
        this.chat = chat;
        this.log = log;
        retainer = new(pi);
        quest = new(pi);
        catalog = new(data);
        host = new(client, player, objects, conditions, retainer, quest);
        relay = new(host);
        settings = new ConfigurationStore(pi.ConfigFile.FullName, (key, ex) => log.Warning(ex, "Seasonal Relay {Status}", key));
        ResolveSettings();
        fonts = new LocalizedFonts(pi.UiBuilder.FontAtlas, [Loc.InfoGlyphs, .. Loc.Codes.Select(commandsTab.GetFontText)]);
        commandInfo = new CommandInfo(OnCommand) { HelpMessage = T("Command") };
        info = new StandardPluginInfo(
            new PluginDependency("AutoRetainer", "AutoRetainer", true, Purpose("ArPurpose")),
            new PluginDependency("Questionable", "Questionable", true, Purpose("QPurpose"), Purpose("QNote")),
            new PluginDependency("Lifestream", "Lifestream", false, Purpose("LsPurpose")));
        if (!commands.AddHandler(Command, commandInfo))
        {
            fonts.Dispose();
            settings.Dispose();
            throw new InvalidOperationException("Seasonal Relay command already registered.");
        }
        framework.Update += Update;
        client.Logout += Logout;
        pi.UiBuilder.Draw += Draw;
        pi.UiBuilder.OpenMainUi += Open;
        pi.UiBuilder.OpenConfigUi += Open;
        shutdown = lifetime.GameShuttingDownToken.Register(Shutdown);
        unloading = lifetime.DalamudUnloadingToken.Register(Shutdown);
    }

    private string T(string key) => Loc.Get(code, key);
    private static InfoText Purpose(string key)
    {
        string L(string language) => Loc.Get(language, key);
        return new(L("en"), L("ja"), L("de"), L("fr"), L("ko"), L("zh-Hans"), L("zh-Hant"));
    }

    private void ResolveSettings()
    {
        code = Loc.Normalize(settings.Value.Language) ?? FirstLanguage();
        if (settings.Value.Language != code) settings.Edit(c => c.Language = code);
    }

    private string FirstLanguage()
    {
        Dalamud.Game.ClientLanguage? language;
        string? ui;
        try { language = client.ClientLanguage; } catch { language = null; }
        try { ui = pi.UiLanguage; } catch { ui = null; }
        return Loc.Resolve(null, language, ui);
    }

    private void Open() { drawErrors = 0; open = true; }

    private void OnCommand(string command, string args)
    {
        if (args.Trim().Equals(StopCommand, StringComparison.OrdinalIgnoreCase)) Cancel();
        else if (open) open = false;
        else Open();
    }

    private void Cancel()
    {
        start = confirm = false;
        if (!relay.Active) return;
        relay.Cancel();
        notify = true;
    }

    private void Logout(int _, int __)
    {
        settings.Flush();
        start = confirm = false;
        if (relay.Active)
        {
            relay.Logout();
            if (!relay.Active) notify = refresh = true;
        }
        else refresh = true;
    }

    // Keep IPC reads and actions on the framework thread. No background polling when idle.
    private void Update(IFramework _)
    {
        if (stopping) return;
        settings.Tick();
        var now = Environment.TickCount64;
        if (!relay.Active && !start && !notify && !(refresh && open)) return;
        if (now < nextTick && !start && !notify) return;
        nextTick = now + 500;
        try
        {
            if (!relay.Active && refresh && open)
            {
                start = confirm = refresh = false;
                Reload();
            }
            if (start && !relay.Active && season != null)
            {
                start = false;
                var registered = retainer.ReadRoster().ToHashSet();
                if (!quest.Available || selected.Any(c => !registered.Contains(c)))
                {
                    confirm = false;
                    issue = "Missing";
                    return;
                }
                var run = season.Quests.Where(q => chosen.Contains(q.Id)).ToArray();
                issue = "";
                relay.Begin(selected, season.Festival, run, settings.Value, confirm, now);
                confirm = false;
                notify = !relay.Active;
            }
            if (relay.Active)
            {
                relay.Tick(now);
                if (!relay.Active) notify = true;
            }
        }
        catch (Exception ex)
        {
            log.Warning("Seasonal Relay integration unavailable ({Kind})", ex.GetType().Name);
            start = confirm = false;
            issue = "Missing";
            if (relay.Active)
            {
                relay.Fail(issue);
                notify = true;
            }
        }
        if (notify)
        {
            notify = false;
            if (settings.Value.NotifyOnFinish)
                chat.Print($"{T(relay.Status)}   {relay.Processed} / {relay.Total}", "Seasonal Relay");
        }
    }

    private void Reload()
    {
        issue = "";
        if (host.Cid == 0) { issue = "Login"; return; }
        var people = retainer.ReadRoster();
        if (!quest.Available) { issue = "Missing"; return; }
        var available = catalog.ReadActive();
        if (available == null) { issue = "UnknownFestival"; return; }
        var known = available.SelectMany(s => s.Quests).Select(q => q.Id).Distinct().Where(quest.HasPath).ToHashSet();
        roster = people;
        selected.RemoveAll(c => !roster.Contains(c));
        paths.Clear();
        paths.UnionWith(known);
        events = available;
        var current = events.FirstOrDefault(s => s.Festival == season?.Festival);
        if (current == null) SelectSeason(events.FirstOrDefault());
        else
        {
            season = current;
            chosen.RemoveWhere(id => !known.Contains(id) || !current.Quests.Any(q => q.Id == id));
        }
    }

    private void SelectSeason(Season? next)
    {
        confirm = false;
        season = next;
        chosen.Clear();
        if (next != null)
            foreach (var q in next.Quests)
                if (paths.Contains(q.Id)) chosen.Add(q.Id);
    }

    private void Shutdown()
    {
        lock (lifecycle)
        {
            if (stopping) return;
            stopping = true;
            framework.Update -= Update;
            client.Logout -= Logout;
            pi.UiBuilder.Draw -= Draw;
            pi.UiBuilder.OpenMainUi -= Open;
            pi.UiBuilder.OpenConfigUi -= Open;
            commands.RemoveHandler(Command);
            if (framework.IsInFrameworkUpdateThread) relay.Cancel();
            settings.Dispose();
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        shutdown.Dispose();
        unloading.Dispose();
        Shutdown();
        fonts.Dispose();
        disposed = true;
    }
}
