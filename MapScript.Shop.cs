namespace Realm.Maps;

using System;
using System.Numerics;
using Realm.Ecs;
using Realm.MapAPI;

public partial class MapScript
{
    private const int SlotQ = 0;
    private const int SlotW = 1;
    private const int SlotE = 2;
    private const int SlotR = 3;
    private const int SlotOptionCount = 5;
    private const int MaxAbilityLevel = 3;

    private const int PassiveAshenVitality = 0;
    private const int PassiveCinderAura = 1;
    private const int PassiveMoltenSkin = 2;
    private const int PassiveSparkstride = 3;
    private const int PassiveLastEmber = 4;

    private const int ItemEmberEdge = 0;
    private const int ItemSlagplate = 1;
    private const int ItemBoots = 2;
    private const int ItemPactFocus = 3;
    private const int ItemAnvilGirdle = 4;
    private const int ItemWardRing = 5;
    private const int ItemCrucibleOrb = 6;
    private const int ItemPhoenixEmber = 7;

    private const string EmberShoveAbilityId = "ability/cinder_ember_shove";
    private const float EmberShoveManaCost = 14f;

    private static readonly string[][] SlotAbilityIds =
    {
        new[]
        {
            "ability/cinder_ash_lance",
            "ability/cinder_hook_of_slag",
            "ability/cinder_emberstep",
            "ability/cinder_quake_palm",
            "ability/cinder_slag_bloom"
        },
        new[]
        {
            "ability/cinder_anvil_fist",
            "ability/cinder_slag_rampart",
            "ability/cinder_cinder_chain",
            "ability/cinder_vent_ride",
            "ability/cinder_cinder_mend"
        },
        new[]
        {
            "ability/cinder_ash_veil",
            "ability/cinder_molten_plate",
            "ability/cinder_grave_anchor",
            "ability/cinder_searing_brand",
            "ability/cinder_ember_recall"
        },
        new[]
        {
            "ability/cinder_anvil_from_heaven",
            "ability/cinder_slag_tide",
            "ability/cinder_pit_answers",
            "ability/cinder_colossus_of_slag",
            "ability/cinder_caldera_break"
        }
    };

    private static readonly string[] SlotAbilityNames =
    {
        "Ash Lance",
        "Hook of Slag",
        "Emberstep",
        "Quake Palm",
        "Slag Bloom",
        "Anvil Fist",
        "Slag Rampart",
        "Cinder Chain",
        "Vent Ride",
        "Cinder Mend",
        "Ash Veil",
        "Molten Plate",
        "Grave Anchor",
        "Searing Brand",
        "Ember Recall",
        "Anvil From Heaven",
        "Slag Tide",
        "The Pit Answers",
        "Colossus of Slag",
        "Caldera Break"
    };

    private static readonly string[] PassiveNames =
    {
        "Ashen Vitality",
        "Cinder Aura",
        "Molten Skin",
        "Sparkstride",
        "Last Ember"
    };

    private static readonly int[] AbilityCosts = { 153, 160, 173, 200 };
    private const int PassiveCost = 180;

    private static readonly string[] ItemIdsInOrder =
    {
        "item/cinder_ember_edge",
        "item/cinder_slagplate",
        "item/cinder_boots",
        "item/cinder_pact_focus",
        "item/cinder_anvil_girdle",
        "item/cinder_ward_ring",
        "item/cinder_crucible_orb",
        "item/cinder_phoenix_ember"
    };

    private static readonly int[] ItemCosts = { 160, 170, 140, 150, 180, 160, 200, 220 };

    private static readonly string[] ItemNames =
    {
        "Ember Edge",
        "Slagplate",
        "Cinder Boots",
        "Pact Focus",
        "Anvil Girdle",
        "Ward Ring",
        "Crucible Orb",
        "Phoenix Ember"
    };

    private readonly int[] _reconciledLevels = new int[SlotOptionCount];

    private static char SlotKey(int slot) => "qwer"[slot];

    private static string UpgradeIdForAbility(int slot, int option) =>
        $"upgrade/warlock_{SlotKey(slot)}{option + 1}";

    private static string UpgradeIdForPassive(int option) => $"upgrade/warlock_p{option + 1}";

    private static string UpgradeIdForItem(int index) => $"upgrade/warlock_item_{index + 1}";

    private float GoldOf(WarlockPlayerState state) => _api.GetPlayer(state.Slot).Gold;

    private void AddGold(WarlockPlayerState state, int amount)
    {
        if (amount == 0) return;
        _api.AdjustPlayerGold(state.Slot, amount);
    }

    private void RegisterAbilities()
    {
        for (int slot = 0; slot < SlotAbilityIds.Length; slot++)
            for (int index = 0; index < SlotAbilityIds[slot].Length; index++)
                _api.AddUnitTypeAbility(UnitIds.ArcaneScholar, SlotAbilityIds[slot][index]);

        _api.AddUnitTypeAbility(UnitIds.ArcaneScholar, EmberShoveAbilityId);
    }

    private void ApplyAbilityLoadout(WarlockPlayerState state)
    {
        if (!state.Hero.IsValid || state.Hero.IsDead) return;

        for (int slot = 0; slot < SlotAbilityIds.Length; slot++)
        {
            for (int index = 0; index < SlotAbilityIds[slot].Length; index++)
            {
                string abilityId = SlotAbilityIds[slot][index];
                bool equipped = state.AbilityChoice[slot] == index;
                _api.SetAbilityState(state.Hero, abilityId, !equipped, !equipped);
                if (equipped)
                    _api.SetAbilityManaCost(state.Hero, abilityId, ManaCostFor(slot, state.AbilityLevel[slot]));
            }
        }

        _api.SetAbilityState(state.Hero, EmberShoveAbilityId, false, false);
        _api.SetAbilityManaCost(state.Hero, EmberShoveAbilityId, EmberShoveManaCost);

        foreach (string abilityId in _api.GetUnitTypeAbilities(UnitIds.ArcaneScholar))
        {
            if (string.IsNullOrEmpty(abilityId)) continue;
            if (IsWarlockAbility(abilityId)) continue;
            _api.SetAbilityState(state.Hero, abilityId, true, true);
        }
    }

    private static bool IsWarlockAbility(string abilityId)
    {
        if (string.Equals(abilityId, EmberShoveAbilityId, StringComparison.OrdinalIgnoreCase)) return true;

        foreach (string[] group in SlotAbilityIds)
            foreach (string candidate in group)
                if (string.Equals(candidate, abilityId, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static float ManaCostFor(int slot, int level) => slot switch
    {
        SlotQ => 22f + level * 3f,
        SlotW => 28f + level * 4f,
        SlotE => 26f + level * 4f,
        _ => 52f + level * 6f
    };

    private void ReconcileShop()
    {
        foreach (WarlockPlayerState state in _playerStates.Values)
        {
            if (state.Eliminated) continue;
            ReconcileAbilities(state);
            ReconcilePassive(state);
            ReconcileItems(state);
        }
    }

    private void ReconcileAbilities(WarlockPlayerState state)
    {
        for (int slot = 0; slot < SlotAbilityIds.Length; slot++)
        {
            for (int option = 0; option < SlotOptionCount; option++)
                _reconciledLevels[option] = _api.GetPlayerTechLevel(state.Slot, UpgradeIdForAbility(slot, option));

            int chosenOption = state.AbilityChoice[slot];
            int boughtOption = -1;
            for (int option = 0; option < SlotOptionCount; option++)
            {
                if (_reconciledLevels[option] <= 0) continue;
                if (option == chosenOption) continue;
                if (boughtOption < 0 || _reconciledLevels[option] > _reconciledLevels[boughtOption]) boughtOption = option;
            }

            if (chosenOption >= 0) ReconcileChosenAbility(state, slot, chosenOption);

            if (boughtOption < 0) continue;

            int extraRefund = 0;
            for (int option = 0; option < SlotOptionCount; option++)
            {
                if (option == boughtOption || option == state.AbilityChoice[slot]) continue;
                if (_reconciledLevels[option] <= 0) continue;
                extraRefund += _reconciledLevels[option] * AbilityCosts[slot];
                _api.SetPlayerTechLevel(state.Slot, UpgradeIdForAbility(slot, option), 0);
            }

            if (_phase != WarlockPhase.Forge)
            {
                int refund = (_reconciledLevels[boughtOption] * AbilityCosts[slot]) + extraRefund;
                _api.SetPlayerTechLevel(state.Slot, UpgradeIdForAbility(slot, boughtOption), 0);
                AddGold(state, refund);
                _api.SendMessageToPlayer(state.Slot, $"The forge is closed. Refunded {refund} gold.");
                continue;
            }

            if (extraRefund > 0)
            {
                AddGold(state, extraRefund);
                _api.SendMessageToPlayer(state.Slot, $"Refunded {extraRefund} gold for the extra options in slot {SlotKey(slot)}.");
            }

            if (state.AbilityChoice[slot] >= 0) ReleaseSlot(state, slot, true, true);

            state.AbilityChoice[slot] = boughtOption;
            state.AbilityLevel[slot] = Math.Min(_reconciledLevels[boughtOption], MaxAbilityLevel);
            state.AbilitySpent[slot] = AbilityCosts[slot] * state.AbilityLevel[slot];
            ApplyAbilityLoadout(state);
            _api.SendMessageToPlayer(
                state.Slot,
                $"Bought {SlotAbilityNames[slot * SlotOptionCount + boughtOption]} for {SlotKey(slot)}{boughtOption + 1}.");
        }
    }

    private void ReconcileChosenAbility(WarlockPlayerState state, int slot, int chosenOption)
    {
        int engineLevel = Math.Min(_reconciledLevels[chosenOption], MaxAbilityLevel);
        if (_reconciledLevels[chosenOption] > MaxAbilityLevel)
            _api.SetPlayerTechLevel(state.Slot, UpgradeIdForAbility(slot, chosenOption), MaxAbilityLevel);

        if (engineLevel == 0)
        {
            _api.SetPlayerTechLevel(state.Slot, UpgradeIdForAbility(slot, chosenOption), state.AbilityLevel[slot]);
            return;
        }

        if (engineLevel <= state.AbilityLevel[slot]) return;

        if (_phase == WarlockPhase.Forge)
        {
            state.AbilitySpent[slot] += AbilityCosts[slot] * (engineLevel - state.AbilityLevel[slot]);
            state.AbilityLevel[slot] = engineLevel;
            ApplyAbilityLoadout(state);
            _api.SendMessageToPlayer(
                state.Slot,
                $"{SlotAbilityNames[slot * SlotOptionCount + chosenOption]} is now level {engineLevel}.");
            return;
        }

        int refund = (engineLevel - state.AbilityLevel[slot]) * AbilityCosts[slot];
        _api.SetPlayerTechLevel(state.Slot, UpgradeIdForAbility(slot, chosenOption), state.AbilityLevel[slot]);
        AddGold(state, refund);
        _api.SendMessageToPlayer(state.Slot, $"The forge is closed. Refunded {refund} gold.");
    }

    private void ReconcilePassive(WarlockPlayerState state)
    {
        int chosenOption = state.PassiveChoice;
        int boughtOption = -1;
        int extraRefund = 0;
        for (int option = 0; option < PassiveNames.Length; option++)
        {
            if (_api.GetPlayerTechLevel(state.Slot, UpgradeIdForPassive(option)) <= 0) continue;
            if (option == chosenOption) continue;

            if (boughtOption < 0)
            {
                boughtOption = option;
                continue;
            }

            extraRefund += PassiveCost;
            _api.SetPlayerTechLevel(state.Slot, UpgradeIdForPassive(option), 0);
        }

        if (chosenOption >= 0 && _api.GetPlayerTechLevel(state.Slot, UpgradeIdForPassive(chosenOption)) == 0)
            _api.SetPlayerTechLevel(state.Slot, UpgradeIdForPassive(chosenOption), 1);

        if (boughtOption < 0) return;

        if (_phase != WarlockPhase.Forge)
        {
            int refund = PassiveCost + extraRefund;
            _api.SetPlayerTechLevel(state.Slot, UpgradeIdForPassive(boughtOption), 0);
            AddGold(state, refund);
            _api.SendMessageToPlayer(state.Slot, $"The forge is closed. Refunded {refund} gold.");
            return;
        }

        if (extraRefund > 0)
        {
            AddGold(state, extraRefund);
            _api.SendMessageToPlayer(state.Slot, $"Refunded {extraRefund} gold for the extra options in slot p.");
        }

        if (chosenOption >= 0)
        {
            _api.SetPlayerTechLevel(state.Slot, UpgradeIdForPassive(chosenOption), 0);
            int refund = state.PassiveSpent;
            AddGold(state, refund);
            state.PassiveSpent = 0;
            _api.SendMessageToPlayer(state.Slot, $"Sold your passive for {refund} gold.");
        }

        state.PassiveChoice = boughtOption;
        state.PassiveSpent = PassiveCost;
        ApplyHeroStats(state.Slot, true);
        _api.SendMessageToPlayer(state.Slot, $"Passive: {PassiveNames[boughtOption]}.");
    }

    private void ReconcileItems(WarlockPlayerState state)
    {
        for (int index = 0; index < ItemIdsInOrder.Length; index++)
        {
            int engineLevel = _api.GetPlayerTechLevel(state.Slot, UpgradeIdForItem(index));

            if (state.Items[index])
            {
                if (engineLevel == 0)
                    _api.SetPlayerTechLevel(state.Slot, UpgradeIdForItem(index), 1);
                continue;
            }

            if (engineLevel <= 0) continue;

            if (_phase != WarlockPhase.Forge)
            {
                _api.SetPlayerTechLevel(state.Slot, UpgradeIdForItem(index), 0);
                AddGold(state, ItemCosts[index]);
                _api.SendMessageToPlayer(state.Slot, $"The forge is closed. Refunded {ItemCosts[index]} gold.");
                continue;
            }

            state.Items[index] = true;
            state.ItemSpent[index] = ItemCosts[index];
            if (state.Hero.IsValid && !state.Hero.IsDead)
                state.Hero.AddItem(ItemIdsInOrder[index], 1);

            ApplyHeroStats(state.Slot, true);
            _api.SendMessageToPlayer(state.Slot, $"Equipped {ItemNames[index]}.");
        }
    }

    private void HandleBuyCommand(WarlockPlayerState state, string argument)
    {
        if (_phase != WarlockPhase.Forge)
        {
            _api.SendMessageToPlayer(state.Slot, "You can only buy during the forge phase.");
            return;
        }

        if (argument.Length != 2)
        {
            _api.SendMessageToPlayer(state.Slot, "Usage: -buy q1, -buy w3, -buy e2, -buy r4, -buy p5.");
            return;
        }

        char category = char.ToLowerInvariant(argument[0]);
        if (!char.IsDigit(argument[1]))
        {
            _api.SendMessageToPlayer(state.Slot, "Pick an option from 1 to 5.");
            return;
        }

        int option = argument[1] - '1';
        if (category == 'p')
        {
            BuyPassive(state, option);
            return;
        }

        int slot = category switch
        {
            'q' => SlotQ,
            'w' => SlotW,
            'e' => SlotE,
            'r' => SlotR,
            _ => -1
        };

        if (slot < 0 || option < 0 || option >= SlotOptionCount)
        {
            _api.SendMessageToPlayer(state.Slot, "Usage: -buy q1..q5, w1..w5, e1..e5, r1..r5, p1..p5.");
            return;
        }

        TryBuyAbility(state, slot, option);
    }

    private bool TryBuyAbility(WarlockPlayerState state, int slot, int option)
    {
        if (slot < 0 || slot > SlotR || option < 0 || option >= SlotOptionCount) return false;

        if (state.AbilityChoice[slot] == option)
        {
            UpgradeAbility(state, slot);
            return true;
        }

        int cost = AbilityCosts[slot];
        int heldAbilityGold = state.AbilityChoice[slot] >= 0 ? state.AbilitySpent[slot] : 0;
        if (GoldOf(state) + heldAbilityGold < cost)
        {
            _api.SendMessageToPlayer(state.Slot, $"Not enough gold: {SlotAbilityNames[slot * SlotOptionCount + option]} costs {cost}.");
            return false;
        }

        if (state.AbilityChoice[slot] >= 0) ReleaseSlot(state, slot, true, true);

        AddGold(state, -cost);
        _api.SetPlayerTechLevel(state.Slot, UpgradeIdForAbility(slot, option), 1);

        state.AbilityChoice[slot] = option;
        state.AbilityLevel[slot] = 1;
        state.AbilitySpent[slot] = cost;
        ApplyAbilityLoadout(state);
        _api.SendMessageToPlayer(
            state.Slot,
            $"Bought {SlotAbilityNames[slot * SlotOptionCount + option]} for {SlotKey(slot)}{option + 1}. Use -up {SlotKey(slot)} to level it.");
        return true;
    }

    private void HandleUpgradeCommand(WarlockPlayerState state, string argument)
    {
        if (_phase != WarlockPhase.Forge)
        {
            _api.SendMessageToPlayer(state.Slot, "You can only upgrade during the forge phase.");
            return;
        }

        int slot = argument.Length > 0 ? argument[0] switch
        {
            'q' => SlotQ,
            'w' => SlotW,
            'e' => SlotE,
            'r' => SlotR,
            _ => -1
        } : -1;

        if (slot < 0)
        {
            _api.SendMessageToPlayer(state.Slot, "Usage: -up q, -up w, -up e, -up r.");
            return;
        }

        UpgradeAbility(state, slot);
    }

    private void UpgradeAbility(WarlockPlayerState state, int slot)
    {
        int choice = state.AbilityChoice[slot];
        if (choice < 0)
        {
            _api.SendMessageToPlayer(state.Slot, $"Nothing in slot {SlotKey(slot)} to upgrade. Buy one first.");
            return;
        }

        int level = state.AbilityLevel[slot];
        if (level >= MaxAbilityLevel)
        {
            _api.SendMessageToPlayer(state.Slot, $"{SlotAbilityNames[slot * SlotOptionCount + choice]} is already level {MaxAbilityLevel}.");
            return;
        }

        int cost = AbilityCosts[slot];
        if (GoldOf(state) < cost)
        {
            _api.SendMessageToPlayer(state.Slot, $"Not enough gold: the upgrade costs {cost}.");
            return;
        }

        AddGold(state, -cost);
        _api.SetPlayerTechLevel(state.Slot, UpgradeIdForAbility(slot, choice), level + 1);

        state.AbilityLevel[slot] = level + 1;
        state.AbilitySpent[slot] += cost;
        ApplyAbilityLoadout(state);
        _api.SendMessageToPlayer(
            state.Slot,
            $"{SlotAbilityNames[slot * SlotOptionCount + choice]} is now level {level + 1}.");
    }

    private void BuyPassive(WarlockPlayerState state, int option)
    {
        if (option < 0 || option >= PassiveNames.Length)
        {
            _api.SendMessageToPlayer(state.Slot, "Usage: -buy p1..p5.");
            return;
        }

        if (state.PassiveChoice == option)
        {
            _api.SendMessageToPlayer(state.Slot, $"{PassiveNames[option]} is already active.");
            return;
        }

        int heldPassiveGold = state.PassiveChoice >= 0 ? state.PassiveSpent : 0;
        if (GoldOf(state) + heldPassiveGold < PassiveCost)
        {
            _api.SendMessageToPlayer(state.Slot, $"Not enough gold: {PassiveNames[option]} costs {PassiveCost}.");
            return;
        }

        if (state.PassiveChoice >= 0)
        {
            _api.SetPlayerTechLevel(state.Slot, UpgradeIdForPassive(state.PassiveChoice), 0);
            AddGold(state, state.PassiveSpent);
            state.PassiveSpent = 0;
        }

        AddGold(state, -PassiveCost);
        _api.SetPlayerTechLevel(state.Slot, UpgradeIdForPassive(option), 1);

        state.PassiveChoice = option;
        state.PassiveSpent = PassiveCost;
        ApplyHeroStats(state.Slot, true);
        _api.SendMessageToPlayer(state.Slot, $"Passive: {PassiveNames[option]}.");
    }

    private void HandleItemCommand(WarlockPlayerState state, string argument)
    {
        if (_phase != WarlockPhase.Forge)
        {
            _api.SendMessageToPlayer(state.Slot, "You can only buy items during the forge phase.");
            return;
        }

        if (!int.TryParse(argument, out int number))
        {
            _api.SendMessageToPlayer(state.Slot, "Usage: -item 1..8.");
            return;
        }

        BuyItem(state, number - 1);
    }

    private void BuyItem(WarlockPlayerState state, int index)
    {
        if (index < 0 || index >= ItemIdsInOrder.Length)
        {
            _api.SendMessageToPlayer(state.Slot, "Usage: -item 1..8.");
            return;
        }

        if (state.Items[index])
        {
            _api.SendMessageToPlayer(state.Slot, $"{ItemNames[index]} is already equipped.");
            return;
        }

        int cost = ItemCosts[index];
        if (GoldOf(state) < cost)
        {
            _api.SendMessageToPlayer(state.Slot, $"Not enough gold: {ItemNames[index]} costs {cost}.");
            return;
        }

        AddGold(state, -cost);
        _api.SetPlayerTechLevel(state.Slot, UpgradeIdForItem(index), 1);

        state.Items[index] = true;
        state.ItemSpent[index] = cost;
        if (state.Hero.IsValid && !state.Hero.IsDead)
            state.Hero.AddItem(ItemIdsInOrder[index], 1);

        ApplyHeroStats(state.Slot, true);
        _api.SendMessageToPlayer(state.Slot, $"Equipped {ItemNames[index]}.");
    }

    private void HandleSellCommand(WarlockPlayerState state, string argument)
    {
        if (_phase != WarlockPhase.Forge)
        {
            _api.SendMessageToPlayer(state.Slot, "You can only sell during the forge phase.");
            return;
        }

        if (argument.Length == 0)
        {
            _api.SendMessageToPlayer(state.Slot, "Usage: -sell q, -sell w, -sell e, -sell r, -sell p.");
            return;
        }

        char category = char.ToLowerInvariant(argument[0]);
        if (category == 'p')
        {
            if (state.PassiveChoice < 0)
            {
                _api.SendMessageToPlayer(state.Slot, "You have no passive to sell.");
                return;
            }

            _api.SetPlayerTechLevel(state.Slot, UpgradeIdForPassive(state.PassiveChoice), 0);
            int refund = state.PassiveSpent / 2;
            AddGold(state, refund);
            state.PassiveSpent = 0;
            state.PassiveChoice = -1;
            ApplyHeroStats(state.Slot, true);
            _api.SendMessageToPlayer(state.Slot, $"Sold your passive for {refund} gold.");
            return;
        }

        int slot = category switch
        {
            'q' => SlotQ,
            'w' => SlotW,
            'e' => SlotE,
            'r' => SlotR,
            _ => -1
        };

        if (slot < 0)
        {
            _api.SendMessageToPlayer(state.Slot, "Usage: -sell q, -sell w, -sell e, -sell r, -sell p.");
            return;
        }

        if (state.AbilityChoice[slot] < 0)
        {
            _api.SendMessageToPlayer(state.Slot, "That slot has nothing bought to sell.");
            return;
        }

        ReleaseSlot(state, slot, true);
        ApplyAbilityLoadout(state);
    }

    private void ReleaseSlot(WarlockPlayerState state, int slot, bool refund, bool fullRefund = false)
    {
        int choice = state.AbilityChoice[slot];

        if (choice >= 0)
            _api.SetPlayerTechLevel(state.Slot, UpgradeIdForAbility(slot, choice), 0);

        if (refund && state.AbilitySpent[slot] > 0)
        {
            int refundGold = fullRefund ? state.AbilitySpent[slot] : state.AbilitySpent[slot] / 2;
            AddGold(state, refundGold);
            _api.SendMessageToPlayer(state.Slot, $"Sold slot {SlotKey(slot)} for {refundGold} gold.");
        }

        state.AbilityChoice[slot] = -1;
        state.AbilityLevel[slot] = 1;
        state.AbilitySpent[slot] = 0;
    }
}
