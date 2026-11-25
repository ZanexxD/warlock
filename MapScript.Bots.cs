namespace Realm.Maps;

using System.Numerics;
using Realm.Ecs;
using Realm.MapAPI;

public partial class MapScript
{
    private static readonly int[] BotPurchaseOrder = { SlotW, SlotE, SlotQ, SlotR };

    private float _botCombatClock;

    private void TickBots(float delta)
    {
        _botClock += delta;
        if (_botClock < 1f) return;
        _botClock = 0f;

        foreach (WarlockPlayerState state in _playerStates.Values)
        {
            PlayerId player = _api.GetPlayer(state.Slot);
            if (!player.IsComputer || state.Eliminated) continue;

            if (!state.Ready)
            {
                BotSpend(state);
                if (_forgeClock <= 4f || state.Gold < 110) state.Ready = true;
            }
        }
    }

    private void BotSpend(WarlockPlayerState state)
    {
        foreach (int slot in BotPurchaseOrder)
        {
            if (state.AbilityChoice[slot] >= 0 || state.Gold < AbilityCosts[slot]) continue;
            TryBuyAbility(state, slot, _api.RandomInt(0, 4));
            return;
        }

        for (int slot = 0; slot < 4; slot++)
        {
            if (state.AbilityChoice[slot] < 0) continue;
            if (state.AbilityLevel[slot] >= 3) continue;
            int cost = UpgradeCost(state.AbilityLevel[slot]);
            if (!Spend(state, cost)) continue;
            state.AbilityLevel[slot]++;
            state.AbilitySpent[slot] += cost;
            ApplyAbilityLoadout(state);
            return;
        }

        if (state.ItemCount < 2)
        {
            for (int item = 0; item < ItemCosts.Length; item++)
            {
                if (state.Items[item] || state.Gold < ItemCosts[item]) continue;
                BuyItem(state, item);
                return;
            }
        }

        if (state.PassiveChoice < 0 && state.Gold >= PassiveCost)
        {
            BuyPassive(state, (state.Slot % PassiveNames.Length));
            return;
        }
    }

    private void TickBotCombat(float delta)
    {
        _botCombatClock += delta;
        if (_botCombatClock < 1.5f) return;
        _botCombatClock = 0f;

        foreach (WarlockPlayerState state in _playerStates.Values)
        {
            PlayerId player = _api.GetPlayer(state.Slot);
            if (!player.IsComputer || state.Eliminated) continue;
            if (!state.Hero.IsValid || state.Hero.IsDead) continue;

            UnitId enemy = NearestEnemy(state, 14f);
            if (!enemy.IsValid)
            {
                _api.IssueAttackMoveOrder(state.Hero, _arenaCenter);
                continue;
            }

            int first = _api.RandomInt(0, 3);
            int slot = -1;
            for (int offset = 0; offset < 4; offset++)
            {
                int candidate = (first + offset) % 4;
                if (state.AbilityChoice[candidate] < 0) continue;
                slot = candidate;
                break;
            }

            if (slot < 0)
            {
                _api.IssueAttackMoveOrder(state.Hero, enemy.Position);
                continue;
            }

            string abilityId = SlotAbilityIds[slot][state.AbilityChoice[slot]];
            float manaCost = ManaCostFor(slot, state.AbilityLevel[slot]);

            if (state.Hero.Mana >= manaCost && _api.GetAbilityCooldown(state.Hero, abilityId) <= 0f)
            {
                _api.CastAbility(state.Hero, abilityId, enemy.Position);
                _api.SetUnitMana(state.Hero, state.Hero.Mana - manaCost);
                _api.SetAbilityCooldown(state.Hero, abilityId, 9f);
            }

            _api.IssueAttackMoveOrder(state.Hero, enemy.Position);
        }
    }
}
