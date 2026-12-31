using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Drawing.Imaging;
using Roxyz0501.Dalamud.CommonUi;
using SeasonalRelay;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

internal static unsafe class UiTests
{
    // Route ImGui's clipboard writes to the test process only.
    private static string? copied;
    private static int copies;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Capture(void* user, byte* text)
    {
        copied = Marshal.PtrToStringUTF8((nint)text);
        copies++;
    }

    private static T Stub<T>() where T : class => DispatchProxy.Create<T, Dummy>();

    public static int Run(string output)
    {
        int checks = 0;
        void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException(label);
            checks++;
        }
        Dummy.CacheDirectory = Directory.CreateDirectory(Path.Combine(output, "ui-" + Guid.NewGuid().ToString("N"))).FullName;
        ImGui.CreateContext();
        var io = ImGui.GetIO();
        io.SetClipboardTextFn = (delegate* unmanaged[Cdecl]<void*, byte*, void>)&Capture;
        io.IniFilename = null;
        io.DisplaySize = new(1440, 900);
        io.DeltaTime = 1f / 60;
        io.ConfigInputTrickleEventQueue = false;
        var sample = new Season(1, "星芒祭", [new("101", "シーズナルクエスト 1", 15), new("102", "シーズナルクエスト 2", 15)]);
        var glyphs = (Loc.FontText + sample.Name + string.Concat(sample.Quests.Select(q => q.Name)) +
            new string(Enumerable.Range(32, 95).Select(c => (char)c).ToArray())).ToGlyphRange();
        var asset = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "XIVLauncher/dalamudAssets/dev/UIRes/NotoSansCJK-Regular.ttc");
        var fontPin = System.Runtime.InteropServices.GCHandle.Alloc(glyphs, System.Runtime.InteropServices.GCHandleType.Pinned);
        io.Fonts.AddFontFromFileTTF(asset, 17, default, (ushort*)fontPin.AddrOfPinnedObject());
        var framework = Stub<IFramework>();
        using (var plugin = new Plugin(Stub<IDalamudPluginInterface>(), Stub<ICommandManager>(), framework,
            Stub<IClientState>(), Stub<IPlayerState>(), Stub<IObjectTable>(), Stub<ICondition>(), Stub<IDataManager>(),
            Stub<IChatGui>(), Stub<IGameLifecycle>(), Stub<IPluginLog>()))
        {
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            T Field<T>(string name) => (T)typeof(Plugin).GetField(name, flags)!.GetValue(plugin)!;
            void Set(string name, object value) => typeof(Plugin).GetField(name, flags)!.SetValue(plugin, value);
            var settings = Field<ConfigurationStore>("settings");
            var commandsTab = Field<StandardPluginCommands>("commandsTab");
            var commandText = string.Concat(Loc.Codes.Select(commandsTab.GetFontText));
            var draw = (Action)Dummy.Events["Draw"]!;
            var update = (IFramework.OnUpdateDelegate)Dummy.Events["Update"]!;
            void Frame() { ImGui.NewFrame(); draw(); ImGui.Render(); }
            void Click(float x, float y)
            {
                io.AddMousePosEvent(x, y); Frame(); Frame(); Frame(); io.AddMouseButtonEvent(0, true); Frame();
                io.AddMouseButtonEvent(0, false); Frame(); Frame();
            }
            void Command(string args) => Dummy.Commands["/seasonalrelay"].Handler("/seasonalrelay", args);
            Check(settings.Value.Language == "ja" && !Field<bool>("open"), "Closed on load");
            io.Fonts.Build();
            foreach (var font in Dummy.Fonts)
                foreach (var c in (Loc.FontText + Loc.InfoGlyphs + commandText).Distinct().Where(c => !char.IsControl(c)))
                    Check(font.FindGlyphNoFallback(c) != null, "Missing glyph " + c);
            var textures = new Dictionary<ulong, (nint, int, int)>();
            for (int i = 0; i < io.Fonts.Textures.Size; i++)
            {
                byte* pixels; int w = 0, h = 0, bpp = 0;
                io.Fonts.GetTexDataAsRGBA32(i, &pixels, &w, &h, &bpp);
                io.Fonts.SetTexID(i, new ImTextureID((ulong)i + 1));
                textures[(ulong)i + 1] = ((nint)pixels, w, h);
            }
            void Snapshot(string name)
            {
                var file = Path.Combine(output, name + ".bmp");
                Renderer.Render(ImGui.GetDrawData(), textures, file);
                using var bitmap = new Bitmap(file);
                using var area = bitmap.Clone(new Rectangle(50, 50, 880, 645), PixelFormat.Format24bppRgb);
                area.Save(Path.Combine(output, name + ".png"), ImageFormat.Png);
            }

            Command(""); update(framework); Frame(); Frame();
            Check(Field<string>("issue") == "Login", "Logged out");
            Set("issue", "");
            Set("events", new[] { sample });
            Set("season", sample);
            Field<HashSet<string>>("paths").UnionWith(["101", "102"]);
            Field<HashSet<string>>("chosen").UnionWith(["101", "102"]);
            Character[] roster =
            [
                new(1, "Aster Vale", "Chocobo"), new(2, "Estelle Gray", "Anima"),
                new(3, "Lumi Bell", "Masamune"), new(4, "Aster Vale", "Gungnir"),
                new(5, "Alba Moon", "Anima"), new(6, "Sora Green", "Titan"),
            ];
            Set("roster", roster);
            var selected = Field<List<Character>>("selected");
            selected.AddRange([roster[1], roster[3], roster[0]]);
            foreach (var language in Loc.Codes)
            {
                Set("code", language);
                Frame(); Frame();
                Check(ImGui.GetDrawData().TotalVtxCount > 0 && Field<int>("drawErrors") == 0, "Native UI " + language);
                if (language is "ja" or "de" or "fr") Snapshot(language);
            }
            Set("code", "ja");
            Frame(); Frame();
            Click(78, 302);
            Check(selected.SequenceEqual([roster[1], roster[3]]), "Deselect");
            Click(78, 302);
            Check(selected.SequenceEqual([roster[1], roster[3], roster[0]]), "Reselect at the end");
            Click(510, 284);
            Check(selected.SequenceEqual([roster[3], roster[1], roster[0]]), "Move up");
            Click(81, 595);
            Check(Field<bool>("confirm"), "Explicit switch approval");
            Click(128, 625);
            Check(Field<bool>("start"), "Queue start requested");
            Command("stop");
            Check(!Field<bool>("start") && !Field<bool>("confirm"), "Stop clears pending start");
            Click(79, 161);
            Check(Field<HashSet<string>>("chosen").SetEquals(["102"]), "Exclude one quest");
            Click(79, 161);
            Click(145, 102);
            Snapshot("settings");
            Click(196, 102);
            Check(copies == 0 && Dummy.CatalogReads == 0, "Commands directly after Settings, no automatic copy");
            Set("start", true);
            foreach (var language in Loc.Codes)
            {
                Set("code", language);
                io.AddMousePosEvent(350, 300);
                Frame(); Frame();
                Snapshot("commands-" + language);
                var text = commandsTab.GetFontText(language);
                Check(text.Contains(Loc.Get(language, "CommandToggle")) && text.Contains(Loc.Get(language, "CommandStop")),
                    "Command descriptions " + language);
                int before = copies;
                Click(870, 153);
                Check(copies == before + 1 && copied == "/seasonalrelay", "Copy root " + language);
                // The first row wraps in some languages.
                Click(870, 174);
                if (copies == before + 1) Click(870, 191);
                Check(copies == before + 2 && copied == "/seasonalrelay stop", "Copy subcommand " + language);
                Check(Field<bool>("open") && Field<bool>("start") && Field<int>("drawErrors") == 0,
                    "Copy never dispatches a command " + language);
            }
            Command(" STOP ");
            Check(!Field<bool>("start") && Field<bool>("open"), "Registered stop handles whitespace and case");
            Set("code", "ja");
            Frame(); Frame();
            Click(240, 102);
            Snapshot("information");
            Check(Dummy.CatalogReads == 1, "One plugin status read on first display");
            Click(285, 102);
            Click(268, 133);
            Snapshot("language");
            Click(107, 180);
            Check(settings.Value.Language == "en" && Dummy.Commands["/seasonalrelay"].HelpMessage == Loc.Get("en", "Command"),
                "Language switch updates help");
            Command("");
            Check(!Field<bool>("open"), "Command closes");
            Dummy.Events["Logout"]!.DynamicInvoke(0, 0);
            Check(settings.Writes == 1, "Logout flush");
            for (int i = 0; i < 10000; i++) { update(framework); draw(); }
            long baseline = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100000; i++) { update(framework); draw(); }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - baseline;
            Console.WriteLine($"100000 hidden updates + draws: {allocated} allocated bytes.");
            Check(allocated == 0 && settings.Writes == 1, "Idle overhead");
            Dummy.Shutdown.Cancel();
            Dummy.Unloading.Cancel();
        }
        Check(Dummy.Commands.Count == 0, "Command cleanup");
        Check(Dummy.Events.Values.All(e => e is null), "Event cleanup");
        ImGui.DestroyContext();
        fontPin.Free();
        foreach (var pin in Dummy.Pins) pin.Free();
        return checks;
    }
}
