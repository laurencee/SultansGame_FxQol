namespace SultansGameFxQol.EventCharacters;

internal enum IdentityTag
{
    None,
    Player,
    Wife,
    Faraj,
}

internal enum Match
{
    No,
    Maybe,
    Yes,
}

internal readonly record struct CardIdentity(int Id, string Type, IdentityTag Role, string Name)
{
    public int? LiveRarity { get; init; } = null;
    public bool IsPlayer => Role == IdentityTag.Player;
    public bool IsCharacter => Type == "char";
    public (IdentityTag Role, int Id) CharacterKey => (Role, Role == IdentityTag.None ? Id : 0);
}

internal abstract record SlotCondition
{
    public abstract Match Evaluate(CardIdentity card);

    public virtual void CollectIdentities(HashSet<int> ids, HashSet<IdentityTag> roles) { }

    public sealed record Unknown : SlotCondition
    {
        public override Match Evaluate(CardIdentity card) => Match.Maybe;
    }

    public sealed record Ids(int[] Values) : SlotCondition
    {
        public override Match Evaluate(CardIdentity card) => Array.IndexOf(Values, card.Id) >= 0 ? Match.Yes : Match.No;

        public override void CollectIdentities(HashSet<int> ids, HashSet<IdentityTag> roles) => ids.UnionWith(Values);
    }

    public sealed record Role(IdentityTag Value) : SlotCondition
    {
        public override Match Evaluate(CardIdentity card) => card.Role == Value ? Match.Yes : Match.No;

        public override void CollectIdentities(HashSet<int> ids, HashSet<IdentityTag> roles) => roles.Add(Value);
    }

    public sealed record Types(string[] Values) : SlotCondition
    {
        public override Match Evaluate(CardIdentity card) => Array.IndexOf(Values, card.Type) >= 0 ? Match.Yes : Match.No;
    }

    public sealed record Negated(SlotCondition Operand) : SlotCondition
    {
        public override Match Evaluate(CardIdentity card) => Operand.Evaluate(card) switch
        {
            Match.No => Match.Yes,
            Match.Yes => Match.No,
            _ => Match.Maybe,
        };

        public override void CollectIdentities(HashSet<int> ids, HashSet<IdentityTag> roles) => Operand.CollectIdentities(ids, roles);
    }

    public sealed record Group(bool Any, SlotCondition[] Children) : SlotCondition
    {
        public override Match Evaluate(CardIdentity card)
        {
            var certain = Any ? Match.Yes : Match.No;
            var result = Any ? Match.No : Match.Yes;
            foreach (var child in Children)
            {
                var match = child.Evaluate(card);
                if (match == certain) return certain;
                if (match == Match.Maybe) result = Match.Maybe;
            }

            return result;
        }

        public override void CollectIdentities(HashSet<int> ids, HashSet<IdentityTag> roles)
        {
            foreach (var child in Children) child.CollectIdentities(ids, roles);
        }
    }
}

internal readonly record struct CharacterSlot(SlotCondition Condition, bool Optional, bool Automatic, bool Occupied);

internal static class CharacterRequirements
{
    public const int LadyBeckyId = 2000461;

    private const int EncyclopediaId = 5006718;
    private const int GoldRarity = 4;

    // Stable rite IDs for repeatable services and activities in Steam build 25901963.
    private static readonly HashSet<int> RoutineEvents = new()
    {
        5000001, 5000002, 5000062, 5000109, 5001008, 5001501, 5002001, 5002006,
        5002003, 5002004, 5002005, 5002035,
        5002010, 5002011, 5002012, 5002013, 5002014, 5002015, 5002016,
        5004001, 5004503, 5004504, 5004505, 5004506, 5004515,
    };

    private static readonly string[] OtherCardTypes = { "item", "sudan", "" };

    public static bool IsRoutine(int riteId) => RoutineEvents.Contains(riteId);

    public static string[] Describe(
        int riteId,
        ReadOnlySpan<CharacterSlot> slots,
        Dictionary<int, CardIdentity> cards,
        HashSet<int> placed)
    {
        var entries = new List<(bool Required, List<CardIdentity> Cards)>();
        var placedCharacters = new HashSet<(IdentityTag Role, int Id)>();
        foreach (var id in placed)
        {
            if (cards.TryGetValue(id, out var card) && card.IsCharacter) placedCharacters.Add(card.CharacterKey);
        }

        foreach (var slot in slots)
        {
            if (slot.Automatic || slot.Occupied) continue;

            var condition = slot.Condition;
            var generic = new CardIdentity(0, "char", IdentityTag.None, "");
            if (condition.Evaluate(generic) != Match.No) continue;

            var ids = new HashSet<int>();
            var roles = new HashSet<IdentityTag>();
            condition.CollectIdentities(ids, roles);
            var candidates = new List<CardIdentity>();
            var candidateKeys = new HashSet<(IdentityTag Role, int Id)>();
            var otherCardsAccepted = OtherCardTypes.Any(CanUseGenericCard);
            var unresolved = false;
            foreach (var id in ids)
            {
                if (!cards.ContainsKey(id)) unresolved = true;
            }

            foreach (var role in roles)
            {
                if (!ContainsRole(cards.Values, role)) unresolved = true;
            }

            if (unresolved) continue;

            foreach (var card in cards.Values)
            {
                if (!ids.Contains(card.Id) && !roles.Contains(card.Role)) continue;
                if (condition.Evaluate(card) == Match.No) continue;
                if (riteId == EncyclopediaId && card.Id == LadyBeckyId && card.LiveRarity != GoldRarity) continue;

                if (!card.IsCharacter) otherCardsAccepted = true;
                else if (!placedCharacters.Contains(card.CharacterKey) && card.Name.Length != 0 && candidateKeys.Add(card.CharacterKey))
                    candidates.Add(card);
            }

            if (candidates.Count == 0) continue;

            candidates.Sort(static (left, right) =>
            {
                var player = right.IsPlayer.CompareTo(left.IsPlayer);
                return player != 0 ? player : left.Id.CompareTo(right.Id);
            });

            entries.Add((!slot.Optional && !otherCardsAccepted, candidates));

            bool CanUseGenericCard(string type)
            {
                var card = new CardIdentity(0, type, IdentityTag.None, "");
                return condition.Evaluate(card) != Match.No;
            }
        }

        var required = entries.Where(entry => entry.Required && entry.Cards.Count == 1).Select(entry => entry.Cards[0].CharacterKey).ToHashSet();
        var labels = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries.OrderByDescending(entry => entry.Cards[0].IsPlayer))
        {
            if (!entry.Required && entry.Cards.Count == 1 && required.Contains(entry.Cards[0].CharacterKey)) continue;

            var names = string.Join(" or ", entry.Cards.Select(card => card.IsPlayer ? "You" : card.Name));
            var label = (entry.Required ? "Requires " : "Optional ") + names;
            if (seen.Add(label)) labels.Add(label);
        }

        return labels.ToArray();
    }

    private static bool ContainsRole(Dictionary<int, CardIdentity>.ValueCollection cards, IdentityTag role)
    {
        foreach (var card in cards)
            if (card.Role == role) return true;

        return false;
    }
}
