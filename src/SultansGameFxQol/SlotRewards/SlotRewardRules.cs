using System.Globalization;
using System.Text.Json;

namespace SultansGameFxQol.SlotRewards;

internal readonly record struct SlotReward(string Tag, int? Amount, bool IsEquipmentSlot = false);

internal sealed record RewardCard(int Id, string Type, int Tier, Func<string, int> Tag, Func<string, bool> HasEquipmentSlot);

internal sealed class SlotRewardRules
{
    internal static readonly JsonDocumentOptions JsonOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    private readonly record struct RewardKey(string Tag, bool Equipment = false);

    private readonly JsonElement definition;
    private readonly Func<string, string?> findTag;
    private readonly Func<int, string, bool> advertisedByBook;
    private readonly Func<int, string, int> readItemTag;
    private readonly Func<int, int> readCounter;
    private readonly Func<string, int> readPlayerTag;
    private readonly int eventId;

    public SlotRewardRules(
        JsonElement definition,
        Func<string, string?> findTag,
        Func<int, string, bool> advertisedByBook,
        Func<int, string, int> readItemTag,
        Func<int, int> readCounter,
        Func<string, int> readPlayerTag)
    {
        this.definition = definition;
        this.findTag = findTag;
        this.advertisedByBook = advertisedByBook;
        this.readItemTag = readItemTag;
        this.readCounter = readCounter;
        this.readPlayerTag = readPlayerTag;
        eventId = Property(definition, "id").GetInt32();
    }

    public static bool IsCurated(int id) => Profile(id) != RewardProfile.None;

    public IEnumerable<SlotReward> Read(int recipient, IReadOnlyDictionary<int, RewardCard?> slots)
    {
        var profile = Profile(eventId);
        var definitions = Property(definition, "cards_slot");
        var slot = Property(definitions, $"s{recipient}");
        if (slot.ValueKind != JsonValueKind.Object || !slots.TryGetValue(recipient, out var occupant)) yield break;
        if (occupant is not null && occupant.Type != "char") yield break;

        var source = profile == RewardProfile.None ? FindBookSource(definitions, recipient, slots) : 0;
        if (profile == RewardProfile.None && source == 0) yield break;
        if (profile == RewardProfile.Tailor && occupant is null) yield break;

        var context = new ConditionContext(
            recipient: recipient,
            cards: slots,
            findTag: findTag,
            readCounter: readCounter,
            readPlayerTag: readPlayerTag,
            bookReader: source != 0);
        var eligibility = Property(slot, "condition");
        if (occupant is not null && context.Match(eligibility, local: recipient) == MatchResult.No) yield break;

        var prior = Property(definition, "settlement_prior");
        // Little Moon takes an earlier settlement that ends training for the whole event.
        if (profile == RewardProfile.Gang && HasTrainingOverride(prior, context)) yield break;

        var totals = new Dictionary<RewardKey, int?>();
        ReadExtras(prior);
        ReadFirst(Property(definition, "settlement"));
        var extras = Property(definition, "settlement_extre");
        // The Free Feast branches divide the guests into mutually exclusive groups.
        if (profile == RewardProfile.FreeFeast) ReadFirst(extras);
        else if (profile != RewardProfile.Tailor) ReadExtras(extras);

        foreach (var (tag, amount) in totals)
            if (amount is null or > 0)
                yield return new SlotReward(tag.Tag, amount, tag.Equipment);

        void ReadFirst(JsonElement settlements)
        {
            if (settlements.ValueKind != JsonValueKind.Array) return;

            var possible = new Dictionary<RewardKey, int?>();
            foreach (var settlement in settlements.EnumerateArray())
            {
                var match = context.Match(Property(settlement, "condition"));
                if (match == MatchResult.No) continue;
                if (match == MatchResult.Unsupported) break;

                foreach (var (tag, amount) in ReadResult(settlement))
                    possible[tag] = possible.TryGetValue(tag, out var previous) && previous != amount ? null : amount;

                if (match == MatchResult.Yes) break;
            }

            foreach (var (tag, amount) in possible) Add(tag, amount);
        }

        void ReadExtras(JsonElement settlements)
        {
            if (settlements.ValueKind != JsonValueKind.Array) return;

            var pending = new Dictionary<RewardKey, int?>();
            foreach (var settlement in settlements.EnumerateArray())
            {
                var match = context.Match(Property(settlement, "condition"));
                if (match is MatchResult.No or MatchResult.Unsupported) continue;

                foreach (var (tag, amount) in ReadResult(settlement))
                {
                    if (match == MatchResult.Yes) Add(tag, amount);
                    else pending[tag] = pending.ContainsKey(tag) || totals.ContainsKey(tag) ? null : amount;
                }
            }

            foreach (var (tag, amount) in pending) Add(tag, totals.ContainsKey(tag) ? null : amount);
        }

        Dictionary<RewardKey, int?> ReadResult(JsonElement settlement)
        {
            var gains = new Dictionary<RewardKey, int?>();
            ReadOperations(Property(settlement, "result"));
            return gains;

            void ReadOperations(JsonElement operations)
            {
                if (operations.ValueKind != JsonValueKind.Object) return;

                foreach (var operation in operations.EnumerateObject())
                {
                    if (operation.Name is "all" or "no_show")
                    {
                        ReadOperations(operation.Value);
                        continue;
                    }

                    var name = operation.Name.AsSpan();
                    var opIndex = name.IndexOfAny('+', '-');
                    if (opIndex < 0 || ReadSlot(name[..opIndex]) != recipient) continue;

                    var key = name[(opIndex + 1)..].ToString();
                    var equipmentSource = ReadSlot(key);
                    if (name[opIndex] == '+' && equipmentSource > 0 && TryInteger(operation.Value, out var equip) && equip == 1
                        && (profile, recipient, equipmentSource) is (RewardProfile.RodOfLife or RewardProfile.BeforeDeparture, 1, 2)
                            or (RewardProfile.Monarch, 2, 1) or (RewardProfile.ArmedBeauty, 1, 3))
                    {
                        ReadTransferredItem(equipmentSource, Property(Property(definitions, key), "condition"));
                        continue;
                    }

                    const int fireproofRobe = 2000666;
                    if (profile == RewardProfile.FinalPreparations && recipient == 1 && key == "equip" && name[opIndex] == '+'
                        && TryInteger(operation.Value, out var equipmentId) && equipmentId == fireproofRobe)
                    {
                        AddItemAttributes(equipmentId, null);
                        continue;
                    }

                    if (key == "equip_slot" && name[opIndex] == '+' && operation.Value.ValueKind == JsonValueKind.String)
                    {
                        var tag = operation.Value.GetString()!;
                        if (!Allows(profile, recipient, tag, equipment: true, source)) continue;

                        var reward = new RewardKey(tag, Equipment: true);
                        gains[reward] = gains.GetValueOrDefault(reward, 0) + 1;
                    }
                    else if (operation.Value.ValueKind == JsonValueKind.Number && operation.Value.TryGetInt32(out var value)
                        && findTag(key) is { } tag && Allows(profile, recipient, tag, equipment: false, source))
                    {
                        var reward = new RewardKey(tag);
                        gains[reward] = gains.GetValueOrDefault(reward, 0) + (name[opIndex] == '+' ? value : -value);
                    }
                }
            }

            void ReadTransferredItem(int itemSlot, JsonElement condition)
            {
                var item = slots.GetValueOrDefault(itemSlot);
                if (item is not null)
                {
                    if (item.Type == "item" && context.Match(condition, local: itemSlot) == MatchResult.Yes)
                        AddItemAttributes(item.Id, item);
                }
                else if (profile == RewardProfile.ArmedBeauty)
                {
                    gains[new RewardKey("charm")] = null;
                }
                else if (profile != RewardProfile.BeforeDeparture && TryInteger(Property(condition, "is"), out var id))
                {
                    AddItemAttributes(id, null);
                }
            }

            void AddItemAttributes(int id, RewardCard? item)
            {
                foreach (var code in CharacterAttributes.Codes)
                {
                    var amount = item is null ? readItemTag(id, code) : item.Tag(code);
                    if (amount > 0) gains[new RewardKey(code)] = amount;
                }
            }
        }

        void Add(RewardKey tag, int? amount)
        {
            totals[tag] = totals.TryGetValue(tag, out var previous) ? previous + amount : amount;
        }
    }

    private int FindBookSource(JsonElement definitions, int recipient, IReadOnlyDictionary<int, RewardCard?> slots)
    {
        if (definitions.ValueKind != JsonValueKind.Object || definitions.EnumerateObject().Count() != 2) return 0;

        foreach (var slot in definitions.EnumerateObject())
        {
            var index = ReadSlot(slot.Name);
            if (index <= 0 || index == recipient) continue;

            var condition = Property(slot.Value, "condition");
            if (!TryInteger(Property(condition, "is"), out var id)) continue;
            if (!TryInteger(Property(condition, "正在阅读"), out var reading) || reading < 1)
            {
                var reader = Property(Property(definitions, $"s{recipient}"), "condition");
                if (!TryInteger(Property(slot.Value, "open_adsorb"), out var autoPlace) || autoPlace != 1
                    || Property(reader, "type").ToString() != "char") continue;
            }
            if (slots.TryGetValue(index, out var card) && card is not null && (card.Id != id || card.Type != "item")) continue;

            return id;
        }

        return 0;
    }

    private static bool HasTrainingOverride(JsonElement prior, ConditionContext context)
    {
        if (prior.ValueKind != JsonValueKind.Array) return false;

        foreach (var settlement in prior.EnumerateArray())
        {
            var condition = Property(settlement, "condition");
            var alternatives = Property(condition, "any");
            if (alternatives.ValueKind != JsonValueKind.Object) continue;

            // A selected special trainee replaces the ordinary preview even before the fee is placed.
            if (context.Match(alternatives, any: true) == MatchResult.Yes) return true;
        }

        return false;
    }

    private bool Allows(RewardProfile profile, int slot, string tag, bool equipment, int source)
    {
        if (equipment)
        {
            return profile switch
            {
                RewardProfile.Mount => slot == 2 && tag == "animal_handling",
                RewardProfile.AccessorySlot => slot == 2 && tag == "accessory",
                RewardProfile.AttireSlot => slot == 2 && tag == "cloth",
                RewardProfile.Gang => slot == 10 && tag == "animal_handling",
                RewardProfile.Tailor => slot == 2 && tag is "cloth" or "weapon" or "accessory",
                _ => false,
            };
        }

        return profile switch
        {
            RewardProfile.None => (IsAttribute(tag) || tag == "reroll") && advertisedByBook(source, tag),
            RewardProfile.Gang => (slot, tag) is (7, "survival") or (8, "physique") or (9, "charm") or (11, "battle") or (12, "conceal"),
            RewardProfile.Tavern => slot == 1 && tag == "battle",
            RewardProfile.MagicGrowth => slot == 2 && tag == "magic",
            RewardProfile.DarkCrucible => (slot, tag) is (2, "wisdom") or (3, "charm") or (4 or 5, "physique"),
            RewardProfile.Ointment => slot == 1 && tag == "charm",
            RewardProfile.DelicateGift => slot == 2 && tag == "charm",
            RewardProfile.InnerChambers => slot is 2 or 3 && tag == "charm",
            RewardProfile.Recital => slot == 2 && tag == "magic",
            RewardProfile.CandiedFruits => slot is >= 2 and <= 5 && tag == "conceal",
            RewardProfile.Tailor => slot == 2 && IsAttribute(tag),
            RewardProfile.Meal or RewardProfile.FreeFeast => IsMealReward(eventId, tag),
            _ => false,
        };
    }

    private static bool IsAttribute(string tag) => Array.IndexOf(CharacterAttributes.Codes, tag) >= 0;

    private static bool IsMealReward(int id, string tag) => id switch
    {
        5006626 => tag is "physique" or "social",
        5006627 or >= 5008141 and <= 5008144 => tag == "social",
        5008133 or 5008134 => tag is "physique" or "battle",
        5008135 => tag is "physique" or "charm",
        5008136 => tag is "survival" or "conceal",
        5008137 or 5008138 or 5008140 or 5008152 or 5008159 => tag == "survival",
        5008139 => tag == "charm",
        5008158 => tag is "charm" or "conceal",
        _ => tag == "physique",
    };

    private static RewardProfile Profile(int id) => id switch
    {
        5000812 => RewardProfile.Gang,
        5008123 => RewardProfile.Tavern,
        5000742 => RewardProfile.MagicGrowth,
        5000743 => RewardProfile.DarkCrucible,
        5006043 => RewardProfile.Ointment,
        5000785 => RewardProfile.DelicateGift,
        5008025 => RewardProfile.InnerChambers,
        5000066 => RewardProfile.Recital,
        5008096 => RewardProfile.FreeFeast,
        5006020 => RewardProfile.RodOfLife,
        5000160 => RewardProfile.Monarch,
        5006036 or 5006037 => RewardProfile.FinalPreparations,
        5006049 => RewardProfile.BeforeDeparture,
        5008242 => RewardProfile.ArmedBeauty,
        5000201 or 5000826 or 5008147 or 5008162 => RewardProfile.Mount,
        5006159 => RewardProfile.AccessorySlot,
        5008261 => RewardProfile.AttireSlot,
        5000101 => RewardProfile.Tailor,
        5008095 => RewardProfile.CandiedFruits,
        // Consumable dishes and meals whose participants receive the direct food benefit.
        5000011 or 5000756 or 5006626 or 5006627 or 5006807 or 5008077 or 5008090 or 5008093 or 5008106 or 5008152 or 5008158 or 5008159
            or >= 5008133 and <= 5008144 => RewardProfile.Meal,
        _ => RewardProfile.None,
    };

    private enum RewardProfile
    {
        None, Gang, Tavern, MagicGrowth, DarkCrucible, Ointment, DelicateGift, InnerChambers, Recital,
        RodOfLife, Monarch, FinalPreparations, BeforeDeparture, ArmedBeauty, Mount, AccessorySlot, AttireSlot, Tailor, CandiedFruits, Meal, FreeFeast,
    }

    private enum MatchResult { No, Yes, Pending, Unsupported }

    private sealed class ConditionContext
    {
        private static readonly char[] ComparisonCharacters = { '<', '>', '=' };

        private readonly int recipient;
        private readonly IReadOnlyDictionary<int, RewardCard?> cards;
        private readonly Func<string, string?> findTag;
        private readonly Func<int, int> readCounter;
        private readonly Func<string, int> readPlayerTag;
        private readonly bool bookReader;

        public ConditionContext(
            int recipient,
            IReadOnlyDictionary<int, RewardCard?> cards,
            Func<string, string?> findTag,
            Func<int, int> readCounter,
            Func<string, int> readPlayerTag,
            bool bookReader)
        {
            this.recipient = recipient;
            this.cards = cards;
            this.findTag = findTag;
            this.readCounter = readCounter;
            this.readPlayerTag = readPlayerTag;
            this.bookReader = bookReader;
        }

        public MatchResult Match(JsonElement conditions, int local = 0, bool any = false)
        {
            if (conditions.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) return MatchResult.Yes;
            if (conditions.ValueKind != JsonValueKind.Object) return MatchResult.Unsupported;

            var result = any ? MatchResult.No : MatchResult.Yes;
            foreach (var condition in conditions.EnumerateObject())
            {
                var match = MatchCondition(condition, local);
                if (match == (any ? MatchResult.Yes : MatchResult.No)) return match;
                if (match == MatchResult.Unsupported || match == MatchResult.Pending && result != MatchResult.Unsupported) result = match;
            }

            return result;
        }

        private MatchResult MatchCondition(JsonProperty condition, int local)
        {
            var key = condition.Name;
            if (key.Length == 0) return MatchResult.Unsupported;
            var invert = key[0] == '!';
            if (invert) key = key[1..];

            if (key is "all" or "any") return Invert(Match(condition.Value, local, any: key is "any"), invert);

            var opIndex = key.IndexOfAny(ComparisonCharacters);
            var op = opIndex < 0 ? "" : key[opIndex..];
            if (opIndex >= 0) key = key[..opIndex];
            if (key.StartsWith("f:", StringComparison.Ordinal)) return MatchThreshold(key, op, condition.Value, invert);

            var dot = key.IndexOf('.');
            var slot = ReadSlot(dot < 0 ? key : key[..dot]);
            if (slot > 0 && dot < 0 && op.Length == 0 && TryInteger(condition.Value, out var presence) && presence == 1)
            {
                if (slot == recipient || cards.GetValueOrDefault(slot) is not null) return Invert(MatchResult.Yes, invert);
                return cards.ContainsKey(slot) ? MatchResult.Pending : Invert(MatchResult.No, invert);
            }

            if (slot > 0) key = key[(dot + 1)..];
            else slot = local == 0 && bookReader && key == "is" ? recipient : local;

            var card = cards.GetValueOrDefault(slot);
            if (key is "type" && condition.Value.ValueKind == JsonValueKind.String)
                return card is null ? MatchResult.Pending : Invert(Truth(card.Type == condition.Value.GetString()), invert);
            if (!TryInteger(condition.Value, out var value)) return MatchResult.Unsupported;

            if (key == "is")
            {
                if (slot == 0) return MatchResult.Unsupported;
                return card is null ? MatchResult.Pending : Invert(Truth(card.Id == value), invert);
            }

            if (key.StartsWith("counter.", StringComparison.Ordinal) && int.TryParse(key["counter.".Length..], out var counter))
            {
                var count = readCounter(counter);

                return Compare(count, op, value, invert);
            }

            var equipment = key.StartsWith("equip_slot:", StringComparison.Ordinal);
            if (equipment) key = key["equip_slot:".Length..];
            var tag = key is "rare" ? null : findTag(key);
            if (key is not "rare" && tag is null) return MatchResult.Unsupported;
            if (slot == 0)
            {
                if (tag is null) return MatchResult.Unsupported;

                var count = readPlayerTag(tag);

                return Compare(count, op, value, invert);
            }

            if (card is null) return MatchResult.Pending;

            var actual = tag is null ? card.Tier : equipment ? Convert.ToInt32(card.HasEquipmentSlot(tag)) : card.Tag(tag);
            return Compare(actual, op, value, invert);
        }

        private MatchResult MatchThreshold(string key, string op, JsonElement value, bool invert)
        {
            // Some books express their reading requirement as a numeric threshold minus a reader attribute.
            const int formulaPrefixLength = 2;
            var minus = key.IndexOf('-', formulaPrefixLength);
            var dot = key.IndexOf('.');
            if (minus < 0 || dot <= minus || !int.TryParse(key.AsSpan(formulaPrefixLength, minus - formulaPrefixLength), out var threshold))
                return MatchResult.Unsupported;

            var slot = ReadSlot(key.AsSpan(minus + 1, dot - minus - 1));
            var tag = findTag(key[(dot + 1)..]);
            if (slot == 0 || tag is null || !TryInteger(value, out var target)) return MatchResult.Unsupported;

            var card = cards.GetValueOrDefault(slot);
            if (card is null) return MatchResult.Pending;

            var difference = threshold - card.Tag(tag);

            return Compare(difference, op, target, invert);
        }

        private static MatchResult Compare(
            int actual,
            string op,
            int value,
            bool invert)
        {
            var matches = op switch
            {
                ">" => actual > value,
                "<" => actual < value,
                "<=" => actual <= value,
                ">=" or "" => actual >= value,
                "=" => actual == value,
                _ => false,
            };
            return Invert(Truth(matches), invert);
        }

        private static MatchResult Truth(bool value) => value ? MatchResult.Yes : MatchResult.No;

        private static MatchResult Invert(MatchResult result, bool invert) => !invert ? result : result switch
        {
            MatchResult.Yes => MatchResult.No,
            MatchResult.No => MatchResult.Yes,
            _ => result,
        };

    }

    private static int ReadSlot(ReadOnlySpan<char> value) => value.Length > 1 && value[0] == 's'
        && int.TryParse(value[1..], NumberStyles.None, CultureInfo.InvariantCulture, out var slot) ? slot : 0;

    private static JsonElement Property(JsonElement value, string key) => value.ValueKind == JsonValueKind.Object
        && value.TryGetProperty(key, out var property) ? property : default;

    private static bool TryInteger(JsonElement value, out int number)
    {
        number = 0;
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out number);
    }
}
