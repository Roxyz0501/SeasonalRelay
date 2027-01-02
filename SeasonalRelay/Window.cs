using System.Numerics;
using Dalamud.Bindings.ImGui;
using Roxyz0501.Dalamud.CommonUi;

namespace SeasonalRelay;

public sealed partial class Plugin
{
    private static readonly Vector4 Green = new(.48f, .91f, .75f, 1);
    private static readonly Vector4 Amber = new(1, .78f, .39f, 1);
    private ImFontPtr gameFont;

    private void Draw()
    {
        if (stopping || !open) return;
        try
        {
            gameFont = ImGui.GetFont();
            using var font = fonts.Push(code);
            ImGui.SetNextWindowSize(new(860, 625), ImGuiCond.FirstUseEver);
            ImGui.SetNextWindowSizeConstraints(new(690, 495), new(float.MaxValue));
            var visible = ImGui.Begin("Seasonal Relay###SeasonalRelay", ref open);
            try { if (visible) DrawTabs(); }
            finally { ImGui.End(); }
            drawErrors = 0;
        }
        catch (Exception ex)
        {
            if (++drawErrors == 1) log.Warning("Seasonal Relay draw failed ({Kind})", ex.GetType().Name);
            if (drawErrors < 3) return;
            open = false;
            Cancel();
            chat.Print(T("DrawError"), "Seasonal Relay");
        }
    }

    private void DrawTabs()
    {
        if (relay.Active)
        {
            ImGui.TextColored(Green, T(relay.Status));
            ImGui.SameLine();
            ImGui.TextUnformatted(relay.Target!.Character.Address);
            ImGui.SameLine();
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(.66f, .22f, .19f, 1));
            var stop = ImGui.Button(T("Stop") + "###Stop", new(120, 29));
            ImGui.PopStyleColor();
            if (stop) Cancel();
        }
        if (!ImGui.BeginTabBar("###SeasonalRelayTabs")) return;
        try
        {
            if (ImGui.BeginTabItem(T("Relay") + "###Relay"))
            {
                try { DrawPlan(); }
                finally { ImGui.EndTabItem(); }
            }
            StandardPluginTabs.DrawStandardTrailingTabs(T("Settings"), "Settings", DrawSettings,
                T("Language"), DrawLanguage, T("Support"), DrawSupport,
                infoLabel: StandardPluginInfo.Title(code), drawInfo: DrawInfo,
                commandsLabel: StandardPluginCommands.Title(code), drawCommands: DrawCommands);
        }
        finally { ImGui.EndTabBar(); }
    }

    private void DrawPlan()
    {
        ImGui.Spacing();
        if (relay.Active)
        {
            ImGui.ProgressBar((float)relay.Processed / relay.Total, new(-1, 24), $"{relay.Processed} / {relay.Total}");
            if (relay.Quest != null) GameLabel(relay.Quest.Name);
            ImGui.TextWrapped(T("CancelHint"));
            ImGui.Separator();
            DrawResults();
            return;
        }

        if (ImGui.Button(T("Refresh") + "###Refresh")) refresh = true;
        if (!refresh && issue == "" && season != null)
        {
            ImGui.SameLine(0, 20);
            ImGui.TextUnformatted(T("Event"));
            ImGui.SameLine();
            ImGui.SetNextItemWidth(-1);
            ImGui.PushFont(gameFont);
            try
            {
                if (ImGui.BeginCombo("###Event", season.Name))
                {
                    try
                    {
                        foreach (var item in events)
                            if (ImGui.Selectable($"{item.Name}###{item.Festival}", item == season)) SelectSeason(item);
                    }
                    finally { ImGui.EndCombo(); }
                }
            }
            finally { ImGui.PopFont(); }
        }
        if (refresh) { ImGui.TextDisabled(T("Waiting")); return; }
        if (issue != "") { ImGui.TextWrapped(T(issue)); return; }
        if (season == null) ImGui.TextWrapped(T("NoSeason"));
        else
        {
            foreach (var q in season.Quests)
            {
                var enabled = paths.Contains(q.Id);
                var marked = chosen.Contains(q.Id);
                ImGui.BeginDisabled(!enabled);
                if (ImGui.Checkbox($"Lv. {q.Level}###Quest{q.Id}", ref marked))
                {
                    if (marked) chosen.Add(q.Id);
                    else chosen.Remove(q.Id);
                    confirm = false;
                }
                ImGui.SameLine();
                GameLabel(q.Name);
                ImGui.EndDisabled();
                if (!enabled) { ImGui.SameLine(); ImGui.TextColored(Amber, T("NoPath")); }
            }
        }
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        if (roster.Length == 0) { ImGui.TextWrapped(T("NoRoster")); return; }
        var height = Math.Max(190, ImGui.GetContentRegionAvail().Y - (relay.Stage == Stage.Idle ? 128 : 175));
        if (ImGui.BeginTable("###Lists", 2, ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.SizingStretchSame))
        {
            try
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                DrawRoster(height);
                ImGui.TableNextColumn();
                DrawOrder(height);
            }
            finally { ImGui.EndTable(); }
        }
        ImGui.Separator();
        ImGui.Spacing();
        ImGui.TextWrapped(T("Hint"));
        var switching = selected.Count > 1 || selected.Count == 1 && selected[0].Cid != host.Cid;
        var ready = selected.Count > 0 && chosen.Count > 0 && season != null;
        if (switching)
        {
            ImGui.Checkbox(T("Confirm") + "###Confirm", ref confirm);
            if (!host.CanSwitch) ImGui.TextColored(Amber, $"Lifestream  /  {T("Missing")}");
        }
        else if (!ready) ImGui.TextDisabled(T("SelectHint"));
        ImGui.BeginDisabled(!ready || start || (switching && (!confirm || !host.CanSwitch)));
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(.07f, .44f, .35f, 1));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(.11f, .55f, .43f, 1));
        if (ImGui.Button(T("Start") + "###Start", new(180, 34))) start = true;
        ImGui.PopStyleColor(2);
        ImGui.EndDisabled();
        if (relay.Stage != Stage.Idle)
        {
            ImGui.SameLine(0, 18);
            var success = relay.Stage == Stage.Finished;
            ImGui.PushTextWrapPos();
            try { ImGui.TextColored(success ? Green : Amber, T(relay.Status)); }
            finally { ImGui.PopTextWrapPos(); }
            if (relay.Target != null) ImGui.TextUnformatted(relay.Target.Character.Address + "  /  " + relay.Quest?.Id);
            if (relay.Entries.Length != 0 && ImGui.CollapsingHeader($"{T("Order")}   {relay.Processed} / {relay.Total}###Results"))
                DrawResults();
        }
    }

    private static void GameLabel(string text, ImFontPtr font)
    {
        ImGui.PushFont(font);
        try { ImGui.TextUnformatted(text); }
        finally { ImGui.PopFont(); }
    }

    private void GameLabel(string text) => GameLabel(text, gameFont);

    private void DrawRoster(float height)
    {
        ImGui.TextColored(Green, $"{T("Available")}   {roster.Length}");
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("###Filter", T("Search"), ref filter, 80);
        if (ImGui.SmallButton(T("All") + "###All"))
        {
            foreach (var c in roster)
                if (Visible(c) && !selected.Contains(c)) selected.Add(c);
            confirm = false;
        }
        ImGui.SameLine();
        if (ImGui.SmallButton(T("Clear") + "###Clear")) { selected.Clear(); confirm = false; }
        var draw = ImGui.BeginChild("###Roster", new(0, height - 76), true);
        try
        {
            if (!draw) return;
            foreach (var person in roster)
            {
                if (!Visible(person)) continue;
                var value = selected.Contains(person);
                if (!ImGui.Checkbox($"{person.Address}###{person.Cid}", ref value)) continue;
                if (value) selected.Add(person);
                else selected.Remove(person);
                confirm = false;
            }
        }
        finally { ImGui.EndChild(); }
    }

    private bool Visible(Character person) => filter.Length == 0 || person.Address.Contains(filter, StringComparison.OrdinalIgnoreCase);

    private void DrawOrder(float height)
    {
        ImGui.TextColored(Green, $"{T("Order")}   {selected.Count}");
        var draw = ImGui.BeginChild("###Ordered", new(0, height - 23), true);
        try
        {
            if (!draw) return;
            for (int i = 0; i < selected.Count; i++)
            {
                ImGui.PushID(i);
                ImGui.BeginDisabled(i == 0);
                var up = ImGui.ArrowButton("###Up", ImGuiDir.Up);
                ImGui.EndDisabled();
                ImGui.SameLine();
                ImGui.BeginDisabled(i + 1 == selected.Count);
                var down = ImGui.ArrowButton("###Down", ImGuiDir.Down);
                ImGui.EndDisabled();
                ImGui.SameLine();
                var remove = ImGui.SmallButton("x###Remove");
                ImGui.SameLine();
                ImGui.TextUnformatted($"{i + 1,2}   {selected[i].Address}");
                ImGui.PopID();
                if (!remove && !up && !down) continue;
                confirm = false;
                if (remove) selected.RemoveAt(i);
                else
                {
                    var next = up ? i - 1 : i + 1;
                    (selected[i], selected[next]) = (selected[next], selected[i]);
                }
                break;
            }
        }
        finally { ImGui.EndChild(); }
    }

    private void DrawResults()
    {
        if (!ImGui.BeginTable("###ResultsTable", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH)) return;
        try
        {
            ImGui.TableSetupColumn(T("Order"), ImGuiTableColumnFlags.WidthStretch, 2.5f);
            ImGui.TableSetupColumn(T("Finished"));
            ImGui.TableSetupColumn(T("Already"));
            ImGui.TableSetupColumn(T("Skipped"));
            ImGui.TableHeadersRow();
            foreach (var row in relay.Entries)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                if (row == relay.Target) ImGui.TextColored(Amber, row.Character.Address);
                else ImGui.TextUnformatted(row.Character.Address);
                ImGui.TableNextColumn(); ImGui.TextUnformatted(row.Done.ToString());
                ImGui.TableNextColumn(); ImGui.TextUnformatted(row.Already.ToString());
                ImGui.TableNextColumn(); ImGui.TextUnformatted(row.Skipped.ToString());
            }
        }
        finally { ImGui.EndTable(); }
    }

    private void DrawSettings()
    {
        ImGui.Spacing();
        ImGui.TextWrapped(T("Safety"));
        ImGui.TextWrapped(T("CancelHint"));
        ImGui.Spacing();
        ImGui.Separator();
        var cfg = settings.Value;
        var skip = cfg.SkipLocked;
        var notifyResult = cfg.NotifyOnFinish;
        var time = cfg.QuestMinutes;
        ImGui.BeginDisabled(settings.IsReadOnly || relay.Active);
        if (ImGui.Checkbox(T("SkipLocked") + "###Skip", ref skip)) settings.Edit(c => c.SkipLocked = skip);
        if (ImGui.Checkbox(T("NotifyOnFinish") + "###Notify", ref notifyResult)) settings.Edit(c => c.NotifyOnFinish = notifyResult);
        ImGui.SetNextItemWidth(200);
        if (ImGui.SliderInt(T("QuestMinutes") + "###Minutes", ref time, 5, 90)) settings.Edit(c => c.QuestMinutes = time);
        ImGui.EndDisabled();
        if (settings.Notice.Length == 0) return;
        ImGui.TextWrapped(T(settings.Notice));
        if (settings.Notice is "ConfigSaveStopped" or "ConfigSaveFailed" && ImGui.Button(T("Retry") + "###Retry"))
        {
            settings.Retry();
            ResolveSettings();
            commandInfo.HelpMessage = T("Command");
        }
    }

    private void DrawLanguage()
    {
        var selectedCode = StandardPluginTabs.DrawLanguageSelector(T("Language"), T("LanguageHelp"), code);
        if (selectedCode == null) return;
        code = selectedCode;
        settings.Edit(c => c.Language = selectedCode);
        commandInfo.HelpMessage = T("Command");
    }

    private void DrawCommands() => commandsTab.Draw(code);
    private void DrawInfo() => info.Draw(pi, code);
    private void DrawSupport() => StandardPluginTabs.DrawSupportContent(
        T("SupportHeading"), T("SupportBody"), T("Recipient"), T("SupportButton"));
}
