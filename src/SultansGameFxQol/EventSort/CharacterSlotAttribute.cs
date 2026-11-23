namespace SultansGameFxQol.EventSort;

internal struct CharacterSlotAttribute
{
    private string? code;

    public bool RequiresCharacter { get; set; }

    public bool TryRequire(string attribute, bool unconditional)
    {
        if (!unconditional || code != null && code != attribute) return false;

        code = attribute;

        return true;
    }

    public readonly bool TryContributeTo(ref string? eventAttribute)
    {
        if (code == null) return true;
        if (!RequiresCharacter || eventAttribute != null && eventAttribute != code) return false;

        eventAttribute = code;

        return true;
    }
}
