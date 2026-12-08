using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime;
using SultansGameFxQol.BookStats;
using SultansGameFxQol.EventCharacters;
using SultansGameFxQol.EventSort;
using SultansGameFxQol.SlotRewards;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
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
    private BookStatsFeature? books;
    private SlotRewardFeature? slotRewards;
    private OverlayPresets overlays = null!;
    private AttributeTooltip tooltip = null!;
    private FxQolFramePump? framePump;
    private EventSortSettings? settings;
    private GameController? game;
    private Harmony? lifecycle;
    private ConfigEntry<Key> settingsKey = null!;
    private bool legacyInput = true;
    private bool settingsFailed;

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
        settingsKey = Config.Bind("Display", "SettingsKey", Key.F8, "Key that opens the QoL settings panel.");
        framePump = AddComponent<FxQolFramePump>();
        tooltip = new AttributeTooltip(Log);
        overlays = new OverlayPresets(Config);

        InitializeFeature(LoadEventSort, ReleaseEventSort, "Event Sort");
        InitializeFeature(LoadCharacterLabels, ReleaseCharacterLabels, "event character labels");
        InitializeFeature(LoadBookStats, ReleaseBookStats, "book stats");
        InitializeFeature(LoadSlotRewards, ReleaseSlotRewards, "slot reward preview");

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
            Log.LogWarning($"Could not bind QoL settings to the game controller: {ex}");
            if (lifecycle is { } patches && TryRelease(patches.UnpatchSelf, Log, "QoL settings hooks")) lifecycle = null;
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
        eventSort = new EventSortFeature(this, tooltip, overlays);
        eventSort.Load();
    }

    private void LoadCharacterLabels()
    {
        var labelsEnabled = Config.Bind("EventCharacters", "Enabled", true, "Show unplaced named characters under map events.");
        characters = new EventCharacterLabels(labelsEnabled, Log);
        characters.Load();
    }

    private void LoadBookStats()
    {
        var booksEnabled = Config.Bind("BookStats", "Enabled", true, "Show attribute gains and reading requirements on book cards.");
        books = new BookStatsFeature(booksEnabled, Log, overlays);
        books.Load();
    }

    private void ReleaseEventSort()
    {
        var feature = eventSort;
        eventSort = null;
        feature?.Unload();
    }

    private void LoadSlotRewards()
    {
        var enabled = Config.Bind("SlotRewards", "Enabled", true, "Show personal gains on event slots.");
        slotRewards = new SlotRewardFeature(preference: enabled, log: Log, tooltip: tooltip, presets: overlays);
        slotRewards.Load();
    }

    private void ReleaseSlotRewards()
    {
        var feature = slotRewards;
        slotRewards = null;
        feature?.Unload();
    }

    private void ReleaseCharacterLabels()
    {
        var feature = characters;
        characters = null;
        feature?.Unload();
    }

    private void ReleaseBookStats()
    {
        var feature = books;
        books = null;
        feature?.Unload();
    }

    public override bool Unload()
    {
        instance = null;
        if (framePump != null)
        {
            TryRelease(StopFramePump, Log, "QoL frame pump");
        }

        if (lifecycle is { } patches && TryRelease(patches.UnpatchSelf, Log, "QoL settings hooks")) lifecycle = null;
        if (settings is { } view && TryRelease(view.Destroy, Log, "QoL settings panel")) settings = null;
        TryRelease(ReleaseSlotRewards, Log, "slot reward preview");
        TryRelease(ReleaseBookStats, Log, "book stats");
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

    internal static void Tick()
    {
        if (instance is not { } plugin) return;

        plugin.tooltip.BeginFrame();
        plugin.UpdateSettings();
        var settingsOpen = plugin.settings is { IsOpen: true };
        if (plugin.eventSort is { } sort)
        {
            sort.SettingsOpen = settingsOpen;
            sort.Tick();
        }

        plugin.characters?.Tick();
        plugin.books?.Tick();
        plugin.slotRewards?.Tick(plugin.game, plugin.eventSort, plugin.books, settingsOpen);
        plugin.tooltip.FinishFrame();
    }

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
        if (plugin.settings is { } view) TryRelease(view.Destroy, plugin.Log, "QoL settings panel");
        plugin.settings = null;
        if (plugin.characters is { } labels) TryRelease(labels.Reset, plugin.Log, "event character label display state");
        if (plugin.books is { } bookStats) TryRelease(bookStats.Reset, plugin.Log, "book stats display state");
        if (plugin.slotRewards is { } rewards) TryRelease(rewards.Reset, plugin.Log, "slot reward display state");
    }

    private void UpdateSettings()
    {
        if (settingsFailed) return;

        try
        {
            if (settings is { Exists: false })
            {
                settings.Destroy();
                settings = null;
            }

            if (SettingsPressed()) ToggleSettings();
            if (settings is { IsOpen: true }) RefreshSettings();
        }
        catch (Exception ex)
        {
            settingsFailed = true;
            if (settings is { } view) TryRelease(view.Destroy, Log, "QoL settings panel");
            settings = null;
            Log.LogError($"Could not update QoL settings: {ex}");
        }
    }

    private bool SettingsPressed()
    {
        var key = settingsKey.Value;
        if (key == Key.None) return false;

        if (legacyInput && Enum.TryParse<KeyCode>(key.ToString(), out var legacyKey))
        {
            try
            {
                if (Input.GetKeyDown(legacyKey)) return true;
            }
            catch (Il2CppInterop.Runtime.Il2CppException)
            {
                legacyInput = false;
            }
        }

        var keyboard = Keyboard.current;
        return keyboard != null && keyboard[key].wasPressedThisFrame;
    }

    private void ToggleSettings()
    {
        if (settings is { IsOpen: true })
        {
            settings.Close();
            return;
        }

        if (settings is null)
        {
            if (game == null) game = Object.FindObjectOfType<GameController>();
            if (game == null) return;

            var hand = game.hand;
            var canvas = hand == null ? null : hand.GetComponentInParent<Canvas>()?.rootCanvas;
            var nativeControl = FindOptionalStyle(FindNativeSettingsStyle, "settings control font");
            var font = nativeControl?.Font;
            if (font == null && hand != null) font = FindSettingsText(hand.transform)?.font;
            var titleFont = FindOptionalStyle(() => GameAssets.FindStyleFont(GameAssets.EventTitleStyle), "event title font");
            if (font == null) font = titleFont;
            if (canvas == null || font == null)
            {
                foreach (var candidate in Object.FindObjectsOfType<Canvas>())
                {
                    if (!candidate.isRootCanvas || candidate.renderMode == RenderMode.WorldSpace) continue;

                    var candidateText = FindSettingsText(candidate);
                    if (candidateText == null || candidateText.font == null) continue;

                    canvas = candidate;
                    if (font == null) font = candidateText.font;
                    break;
                }
            }

            if (canvas == null || font == null) return;

            var settingsCanvas = canvas.transform;
            var heading = titleFont == null ? font : titleFont;
            var copiedControl = nativeControl is null
                ? null
                : FindOptionalStyle(() => CopyNativeStyle(nativeControl), "settings control material");

            settings = new EventSortSettings(
                canvas: settingsCanvas,
                font: font,
                titleFont: heading,
                nativeControl: copiedControl,
                setPlacement: ChangePlacement,
                adjustScale: AdjustScale,
                setSort: value => eventSort?.SetEnabled(value, game),
                setCharacters: value => characters?.SetEnabled(value),
                setBooks: value => books?.SetEnabled(value),
                setSlotRewards: value => slotRewards?.SetEnabled(value));
        }

        settings.Open();
        RefreshSettings();
    }

    private void ChangePlacement(OverlayPlacement value)
    {
        overlays.Placement = value;
        InvalidateOverlays();
    }

    private void AdjustScale(float direction)
    {
        overlays.AdjustScale(direction);
        InvalidateOverlays();
    }

    private void InvalidateOverlays()
    {
        eventSort?.Invalidate();
        books?.Invalidate();
        slotRewards?.Invalidate();
    }

    private static EventSortSettings.ControlStyle CopyNativeStyle(EventSortSettings.ControlStyle style)
    {
        var material = new Material(style.Material);

        return style with { Material = material };
    }

    private T? FindOptionalStyle<T>(Func<T?> find, string style) where T : class
    {
        try
        {
            return find();
        }
        catch (Exception ex)
        {
            Log.LogWarning($"Could not use the native {style}: {ex.Message}");
            return null;
        }
    }

    private static EventSortSettings.ControlStyle? FindNativeSettingsStyle()
    {
        var dropdownType = Il2CppType.Of<SettingDropDownController>();
        foreach (var item in Resources.FindObjectsOfTypeAll(dropdownType))
        {
            var dropdown = item.TryCast<SettingDropDownController>()?.fullScreen_dropDown;
            if (dropdown == null) continue;

            var caption = dropdown.captionText;
            if (caption == null) continue;

            var font = caption.font;
            var sourceMaterial = caption.fontSharedMaterial;
            if (font == null || sourceMaterial == null) continue;

            var style = caption.fontStyle;
            var weight = caption.fontWeight;
            var spacing = caption.characterSpacing;
            return new EventSortSettings.ControlStyle(Font: font, Material: sourceMaterial, Style: style, Weight: weight, Spacing: spacing);
        }

        return null;
    }

    private static TMP_Text? FindSettingsText(Component parent)
    {
        // The generated generic overload with includeInactive fails verification in this game's interop.
        var component = parent.GetComponentInChildren(Il2CppType.Of<TMP_Text>(), true);
        return component?.TryCast<TMP_Text>();
    }

    private void RefreshSettings()
    {
        var placement = overlays.Placement;
        var scale = overlays.Scale;
        var sort = new EventSortSettings.FeatureState(eventSort?.Enabled ?? false, eventSort?.Available ?? false);
        var labels = new EventSortSettings.FeatureState(characters?.Enabled ?? false, characters?.Available ?? false);
        var bookStats = new EventSortSettings.FeatureState(books?.Enabled ?? false, books?.Available ?? false);
        var rewards = new EventSortSettings.FeatureState(slotRewards?.Enabled ?? false, slotRewards?.Available ?? false);

        settings!.Refresh(
            placement: placement,
            scale: scale,
            sort: sort,
            characters: labels,
            books: bookStats,
            slotRewards: rewards);
    }
}

public sealed class FxQolFramePump : MonoBehaviour
{
    public FxQolFramePump(IntPtr pointer) : base(pointer) { }

    public void LateUpdate() => FxQolPlugin.Tick();
}
