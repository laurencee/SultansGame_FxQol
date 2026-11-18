using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using SultansGameFxQol.EventCharacters;
using SultansGameFxQol.EventSort;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SultansGameFxQol;

[BepInPlugin(PluginId, "Sultan's Game Fx QoL", "0.1.0")]
public sealed class FxQolPlugin : BasePlugin
{
    // Keep the original ID so BepInEx continues to load existing Event Sort settings.
    private const string PluginId = "local.sultansgame.eventsort";

    private static FxQolPlugin? instance;
    private EventSortFeature? eventSort;
    private EventCharacterLabels? characters;
    private FxQolFramePump? framePump;
    private GameController? game;
    private Harmony? lifecycle;

    public override void Load()
    {
        try
        {
            Initialize();
        }
        catch (Exception ex)
        {
            Log.LogError($"Could not load Sultan's Game Fx QoL: {ex}");
            Unload();
        }
    }

    private void Initialize()
    {
        instance = this;
        framePump = AddComponent<FxQolFramePump>();

        InitializeFeature(LoadEventSort, ReleaseEventSort, "Event Sort");
        InitializeFeature(LoadCharacterLabels, ReleaseCharacterLabels, "event character labels");

        try
        {
            lifecycle = new Harmony("local.sultansgame.fxqol.lifecycle");
            lifecycle.Patch(AccessTools.DeclaredMethod(typeof(GameController), nameof(GameController.Start)),
                postfix: new HarmonyMethod(typeof(FxQolPlugin), nameof(OnGameStart)));
            lifecycle.Patch(AccessTools.DeclaredMethod(typeof(GameController), nameof(GameController.OnDestroy)),
                prefix: new HarmonyMethod(typeof(FxQolPlugin), nameof(OnGameDestroy)));
        }
        catch (Exception ex)
        {
            Log.LogWarning($"Could not bind character labels to the game controller: {ex}");
            if (lifecycle is { } patches && TryRelease(patches.UnpatchSelf, Log, "character-label lifecycle hooks")) lifecycle = null;
        }
    }

    private void InitializeFeature(Action load, Action release, string feature)
    {
        try
        {
            load();
        }
        catch (Exception ex)
        {
            Log.LogError($"Could not initialize {feature}: {ex}");
            TryRelease(release, Log, feature);
        }
    }

    private void LoadEventSort()
    {
        eventSort = new EventSortFeature(this);
        eventSort.Load();
    }

    private void LoadCharacterLabels()
    {
        var labelsEnabled = Config.Bind("EventCharacters", "Enabled", true, "Show unplaced named characters under map events.");
        characters = new EventCharacterLabels(labelsEnabled, Log);
        characters.Load();
    }

    private void ReleaseEventSort()
    {
        var feature = eventSort;
        eventSort = null;
        feature?.Unload();
    }

    private void ReleaseCharacterLabels()
    {
        var feature = characters;
        characters = null;
        feature?.Unload();
    }

    public override bool Unload()
    {
        instance = null;
        if (framePump != null)
        {
            TryRelease(StopFramePump, Log, "QoL frame pump");
        }

        if (lifecycle is { } patches && TryRelease(patches.UnpatchSelf, Log, "character-label lifecycle hooks")) lifecycle = null;
        TryRelease(ReleaseCharacterLabels, Log, "event character labels");
        TryRelease(ReleaseEventSort, Log, "Event Sort");

        return true;

        void StopFramePump()
        {
            framePump!.enabled = false;
            Object.Destroy(framePump);
            framePump = null;
        }
    }

    internal static void Tick() => instance?.characters?.Tick();

    internal static bool TryRelease(Action release, ManualLogSource log, string resource)
    {
        try
        {
            release();
            return true;
        }
        catch (Exception ex)
        {
            log.LogError($"Could not release {resource}: {ex}");
            return false;
        }
    }

    private static void OnGameStart(GameController __instance)
    {
        if (instance is { } plugin) plugin.game = __instance;
    }

    private static void OnGameDestroy(GameController __instance)
    {
        if (instance is not { game: { } game } plugin || game.Pointer != __instance.Pointer) return;

        plugin.game = null;
        if (plugin.characters is { } labels) TryRelease(labels.Reset, plugin.Log, "event character label display state");
    }
}

public sealed class FxQolFramePump : MonoBehaviour
{
    public FxQolFramePump(IntPtr pointer) : base(pointer) { }

    public void LateUpdate() => FxQolPlugin.Tick();
}
