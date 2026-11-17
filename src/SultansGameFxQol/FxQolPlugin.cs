using BepInEx;
using BepInEx.Unity.IL2CPP;
using SultansGameFxQol.EventSort;

namespace SultansGameFxQol;

[BepInPlugin(PluginId, "Sultan's Game Fx QoL", "0.1.0")]
public sealed class FxQolPlugin : BasePlugin
{
    // Keep the original ID so BepInEx continues to load existing Event Sort settings.
    private const string PluginId = "local.sultansgame.eventsort";

    private EventSortFeature? eventSort;

    public override void Load()
    {
        eventSort = new EventSortFeature(this);
        eventSort.Load();
    }

    public override bool Unload()
    {
        eventSort?.Unload();
        eventSort = null;

        return true;
    }
}
