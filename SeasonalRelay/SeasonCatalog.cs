using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;

namespace SeasonalRelay;

internal sealed record EventQuest(string Id, string Name, int Level, byte Begin = 0, byte End = 0);
internal sealed record Season(uint Festival, string Name, EventQuest[] Quests);

// All eight slots can be empty in an inn, even while a festival is running in town.
internal readonly record struct FestivalReading(bool Known, ushort? Phase)
{
    public bool Allows(EventQuest quest) =>
        Phase is { } phase && SeasonCatalog.InPhase(phase, quest.Begin, quest.End);

    public static FestivalReading Read(ReadOnlySpan<GameMain.Festival> slots, uint festival)
    {
        var known = false;
        foreach (var slot in slots)
        {
            if (slot.Id == 0) continue;
            known = true;
            if (slot.Id == festival) return new(true, slot.Phase);
        }
        return new(known, null);
    }
}

internal sealed class SeasonCatalog(IDataManager data)
{
    private const uint SeasonalCategory = 97;
    private Dictionary<uint, Quest[]>? index;

    // Keep only sheet rows. The active festival slots can change between logins.
    private Dictionary<uint, Quest[]> Index => index ??= data.GetExcelSheet<Quest>()
        .Where(IsSeasonal)
        .GroupBy(q => q.Festival.RowId)
        .ToDictionary(group => group.Key, group => group.ToArray());

    public Season[]? ReadActive()
    {
        var seasons = new List<Season>();
        var known = false;
        foreach (var slot in CurrentFestivals())
        {
            if (slot.Id == 0) continue;
            known = true;
            if (Index.TryGetValue(slot.Id, out var rows) &&
                Build(rows, slot.Id, slot.Phase) is { } season)
                seasons.Add(season);
        }

        return known ? seasons.ToArray() : null;
    }

    public static FestivalReading ReadFestival(uint festival) => FestivalReading.Read(CurrentFestivals(), festival);

    private static unsafe ReadOnlySpan<GameMain.Festival> CurrentFestivals()
    {
        var player = PlayerState.Instance();
        var game = GameMain.Instance();
        return player == null || !player->IsLoaded || game == null ? [] : game->ActiveFestivals;
    }

    private static bool IsSeasonal(Quest row) =>
        row.Festival.RowId != 0 && !row.IsRepeatable && row.JournalGenre.IsValid &&
        row.JournalGenre.Value.JournalCategory.RowId == SeasonalCategory &&
        !string.IsNullOrWhiteSpace(row.Name.ToString());

    private static ushort ShortId(uint rowId) => (ushort)(rowId & 0xFFFF);

    internal static bool InPhase(ushort phase, byte begin, byte end) =>
        phase >= begin && (end == 0 || phase < end);

    internal static Season? Build(IEnumerable<Quest> rows, uint festival, ushort phase)
    {
        var active = rows.Where(q => q.Festival.RowId == festival && IsSeasonal(q) &&
                                     InPhase(phase, q.FestivalBegin, q.FestivalEnd))
            .ToDictionary(q => ShortId(q.RowId));
        var order = Order(active.Select(pair => (pair.Key, pair.Value.PreviousQuest
            .Where(p => p.RowId != 0).Select(p => ShortId(p.RowId)).ToArray())));
        if (order.Length == 0)
            return null;

        var name = active[order[0]].JournalGenre.Value.Name.ToString();
        var quests = order.Select(id => new EventQuest(id.ToString(CultureInfo.InvariantCulture),
            active[id].Name.ToString(), active[id].ClassJobLevel[0],
            active[id].FestivalBegin, active[id].FestivalEnd)).ToArray();
        return new Season(festival, name, quests);
    }

    // Only order prerequisites in this event. Never enqueue an external unlock quest.
    internal static ushort[] Order(IEnumerable<(ushort Id, ushort[] Previous)> quests)
    {
        var pending = quests.OrderBy(q => q.Id).ToList();
        var result = new ushort[pending.Count];
        for (var i = 0; i < result.Length; i++)
        {
            var next = pending.FindIndex(q => !pending.Exists(p => q.Previous.Contains(p.Id)));
            if (next < 0)
                return []; // Circular prerequisites cannot be safely scheduled.
            result[i] = pending[next].Id;
            pending.RemoveAt(next);
        }

        return result;
    }
}
