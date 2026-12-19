using Fm27YouthTracker.Core;

namespace Fm27YouthTracker.Plugin;

public sealed record YouthSquadReading(DateOnly GameDate, string Season, IReadOnlyList<PlayerRecord> Players);

/// <summary>
/// Read-only gateway to the running save (manager club -> youth squads -> players).
/// The only module allowed to touch game internals; never calls setters or writes game data.
/// </summary>
public sealed class GameBridge
{
    private bool _unavailableLogged;

    public YouthSquadReading? TryRead(int maxAge, bool includeLoanedOut)
    {
        // FM27 runs the simulation world in native code (fm_Data/Plugins/x86_64/game_plugin.dll).
        // The IL2CPP metadata only describes UI/binding glue (FM.GamePlugin, SI.Bindable, FM.UI);
        // there is no managed Player/Person/Club type to reflect over. See docs/04-数据接口勘查.md.
        if (!_unavailableLogged)
        {
            _unavailableLogged = true;
            PluginLog.Warn("GameBridge: FM27 的球员/俱乐部数据位于原生模拟层，托管元数据中没有可读取的球员类型，本次无法取数（详见 docs/04-数据接口勘查.md）。");
        }
        return null;
    }
}
