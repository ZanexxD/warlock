namespace Realm.Maps;

using System;
using System.Collections.Generic;
using System.Numerics;
using Realm.Ecs;
using Realm.MapAPI;

public partial class MapScript
{
    private const int SlotQ = 0;
    private const int SlotW = 1;
    private const int SlotE = 2;
    private const int SlotR = 3;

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

    private static readonly int[] AbilityCosts = { 120, 140, 160, 200 };
    private const int TakenAbilityCost = 110;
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

    private void RegisterAbilities()
    {
        for (int slot = 0; slot < SlotAbilityIds.Length; slot++)
            for (int index = 0; index < SlotAbilityIds[slot].Length; index++)
                _api.AddUnitTypeAbility(UnitIds.ArcaneScholar, SlotAbilityIds[slot][index]);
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

        foreach (string abilityId in _api.GetUnitTypeAbilities(UnitIds.ArcaneScholar))
        {
            if (string.IsNullOrEmpty(abilityId)) continue;
            if (IsWarlockAbility(abilityId)) continue;
            _api.SetAbilityState(state.Hero, abilityId, true, true);
        }
    }

    private static bool IsWarlockAbility(string abilityId)
    {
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

    private static char SlotKey(int slot) => "qwer"[slot];

    private int UpgradeCost(int level) => level switch
    {
        1 => 140,
        2 => 200,
        _ => 0
    };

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

        if (slot < 0 || option < 0 || option >= 5)
        {
            _api.SendMessageToPlayer(state.Slot, "Usage: -buy q1..q5, w1..w5, e1..e5, r1..r5, p1..p5.");
            return;
        }

        TryBuyAbility(state, slot, option);
    }

    private bool TryBuyAbility(WarlockPlayerState state, int slot, int option)
    {
        if (slot < 0 || slot > SlotR || option < 0 || option >= 5) return false;

        if (state.AbilitySpent[slot] > 0 && state.AbilityChoice[slot] == option)
        {
            UpgradeAbility(state, slot);
            return true;
        }

        int cost = state.AbilityLevel[slot] > 1 ? TakenAbilityCost : AbilityCosts[slot];
        if (!Spend(state, cost))
        {
            _api.SendMessageToPlayer(state.Slot, $"Not enough gold: {SlotAbilityNames[slot * 5 + option]} costs {cost}.");
            return false;
        }

        state.AbilityChoice[slot] = option;
        state.AbilityLevel[slot] = 1;
        state.AbilitySpent[slot] += cost;
        ApplyAbilityLoadout(state);
        _api.SendMessageToPlayer(state.Slot, $"Bought {SlotAbilityNames[slot * 5 + option]} for {SlotKey(slot)}{option + 1}. Use -up {SlotKey(slot)} to level it.");
        RefreshGold(state);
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
        if (state.AbilityChoice[slot] < 0)
        {
            _api.SendMessageToPlayer(state.Slot, $"Nothing in slot {SlotKey(slot)} to upgrade. Buy one first.");
            return;
        }

        int level = state.AbilityLevel[slot];
        if (level >= 3)
        {
            _api.SendMessageToPlayer(state.Slot, $"{SlotAbilityNames[slot * 5 + state.AbilityChoice[slot]]} is already level 3.");
            return;
        }

        int cost = UpgradeCost(level);
        if (!Spend(state, cost))
        {
            _api.SendMessageToPlayer(state.Slot, $"Not enough gold: the upgrade costs {cost}.");
            return;
        }

        state.AbilityLevel[slot] = level + 1;
        state.AbilitySpent[slot] += cost;
        ApplyAbilityLoadout(state);
        _api.SendMessageToPlayer(state.Slot, $"{SlotAbilityNames[slot * 5 + state.AbilityChoice[slot]]} is now level {level + 1}.");
        RefreshGold(state);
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

        if (!Spend(state, PassiveCost))
        {
            _api.SendMessageToPlayer(state.Slot, $"Not enough gold: {PassiveNames[option]} costs {PassiveCost}.");
            return;
        }

        state.PassiveChoice = option;
        state.PassiveSpent += PassiveCost;
        ApplyHeroStats(state.Slot, true);
        _api.SendMessageToPlayer(state.Slot, $"Passive: {PassiveNames[option]}.");
        RefreshGold(state);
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
        if (!Spend(state, cost))
        {
            _api.SendMessageToPlayer(state.Slot, $"Not enough gold: {ItemNames[index]} costs {cost}.");
            return;
        }

        state.Items[index] = true;
        state.ItemSpent[index] += cost;
        if (state.Hero.IsValid && !state.Hero.IsDead)
            state.Hero.AddItem(ItemIdsInOrder[index], 1);

        ApplyHeroStats(state.Slot, true);
        _api.SendMessageToPlayer(state.Slot, $"Equipped {ItemNames[index]}.");
        RefreshGold(state);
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

            int refund = state.PassiveSpent / 2;
            state.Gold += refund;
            state.PassiveSpent = 0;
            state.PassiveChoice = -1;
            ApplyHeroStats(state.Slot, true);
            _api.SendMessageToPlayer(state.Slot, $"Sold your passive for {refund} gold.");
            RefreshGold(state);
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

        if (state.AbilitySpent[slot] == 0)
        {
            _api.SendMessageToPlayer(state.Slot, "That slot has nothing bought to sell.");
            return;
        }

        int refundGold = state.AbilitySpent[slot] / 2;
        state.Gold += refundGold;
        state.AbilitySpent[slot] = 0;
        state.AbilityChoice[slot] = -1;
        state.AbilityLevel[slot] = 1;
        ApplyAbilityLoadout(state);
        _api.SendMessageToPlayer(state.Slot, $"Sold slot {SlotKey(slot)} for {refundGold} gold.");
        RefreshGold(state);
    }

    private bool Spend(WarlockPlayerState state, int cost)
    {
        if (state.Gold < cost) return false;
        state.Gold -= cost;
        RefreshGold(state);
        return true;
    }

    private void RefreshGold(WarlockPlayerState state) =>
        _api.SetPlayerGold(state.Slot, state.Gold);
}
