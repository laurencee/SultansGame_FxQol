using Il2CppInterop.Runtime;
using TMPro;
using UnityEngine;

namespace SultansGameFxQol;

/// <summary>Finds the game's fonts and attribute icons that QoL overlays reuse, and applies fonts to overlay text.</summary>
/// <remarks>
/// The game localizes text by text style: a style such as <see cref="EventTitleStyle"/> names a font in the current
/// language's <c>textstyle.json</c>. A TMP text first renders its prefab font and only gets the localized font once its
/// translation component starts, so a font copied from live text can be the unlocalized one. Resolve a role through
/// <see cref="FindStyleFont"/> on each refresh instead of caching it; the game caches the loaded assets and clears them
/// when the language changes.
/// </remarks>
internal static class GameAssets
{
    /// <summary>The text style of map event titles, which the event character labels match.</summary>
    public const string EventTitleStyle = "@RITE_TITLE";

    private static CardEquipSlotController? equipmentSlot;

    public static Sprite? FindEquipmentSlotIcon(string code)
    {
        if (equipmentSlot == null)
        {
            // The desktop game ships this prefab in its Resources archive.
            // ReSharper disable once Unity.UnknownResource
            var prefab = Resources.Load("prefab/cardequipslot", Il2CppType.Of<GameObject>())?.TryCast<GameObject>();
            equipmentSlot = prefab?.GetComponent<CardEquipSlotController>();
        }

        const int emptySlot = 0;
        var types = equipmentSlot?.Types;

        return types != null && types.TryGetValue(code, out var states) && states is { Length: > emptySlot } ? states[emptySlot] : null;
    }

    public static Sprite? FindIcon(TagNode? tag)
    {
        // Tag sprites are keyed by the tag's resource name. Look the key up directly: the game's own lookup returns the unknown-tag
        // placeholder for a missing key.
        var resource = tag?.resource;
        var sprites = GameApplication.datapool?.tag_sprites;
        if (string.IsNullOrEmpty(resource) || sprites == null) return null;

        return sprites.TryGetValue(resource, out var icon) && icon != null ? icon : null;
    }

    /// <summary>Finds the current language's font for a text style, or null if the style or its font is unavailable.</summary>
    public static TMP_FontAsset? FindStyleFont(string style)
    {
        var pool = GameApplication.datapool;
        var id = pool?.GetTextStyleNode(style)?.font;

        return string.IsNullOrEmpty(id) ? null : pool!.GetFontAsset(id);
    }

    /// <summary>Finds the font of attribute values in the game's tag views, which are instances of the tag prefab.</summary>
    public static TMP_FontAsset? FindValueFont(GameController game)
    {
        var prefab = game.TagPrefab;
        var view = prefab == null ? null : prefab.GetComponent<CardTagController>();
        var value = view == null ? null : view.textValue;

        return value == null ? null : value.font;
    }

    /// <summary>Switches the font together with its base material, which the font's own atlas material defines.</summary>
    /// <remarks>Another font's material can draw with that font's atlas and effects, such as the default font's underlay.</remarks>
    public static void SetFont(TMP_Text text, TMP_FontAsset font)
    {
        if (text.font != font) text.font = font;
        if (text.fontSharedMaterial != font.material) text.fontSharedMaterial = font.material;
    }
}
