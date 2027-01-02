using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;

namespace SeasonalRelay;

internal sealed class LiveHost(IClientState client, IPlayerState player, IObjectTable objects, ICondition conditions,
    RetainerClient retainer, QuestClient quest) : IRelayHost
{
    private static readonly ConditionFlag[] Allowed = [ConditionFlag.NormalConditions, ConditionFlag.Mounted,
        ConditionFlag.UsingFashionAccessory];

    public ulong Cid => client.IsLoggedIn && player.IsLoaded ? player.ContentId : 0;
    public bool Safe => Cid != 0 && objects.LocalPlayer != null && !client.IsGPosing && !client.IsPvP &&
        conditions.Any() && conditions.OnlyAny(Allowed);
    public bool MultiMode => retainer.MultiMode;
    public bool Busy => retainer.Busy;
    public bool CanSwitch => retainer.CanSwitch;
    public bool Switch(Character target, string id)
    {
        quest.PrepareSwitch(id);
        return retainer.Relog(target);
    }
    public FestivalReading ReadFestival(uint festival) => SeasonCatalog.ReadFestival(festival);
    public bool Running => quest.Running;
    public string? Current => quest.Current;
    public bool HasPath(string id) => quest.HasPath(id);
    public bool Complete(string id) => quest.Complete(id);
    public bool CanRun(string id) => quest.Accepted(id) || quest.Ready(id);
    public bool StartSingle(string id) => quest.StartSingle(id);
    public bool Stop(string id) => quest.Stop(id);
}
