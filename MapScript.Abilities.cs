namespace Realm.Maps;

using System;
using System.Collections.Generic;
using System.Numerics;
using Realm.Ecs;
using Realm.MapAPI;

public partial class MapScript
{
    private void HandleSpellCast(UnitId caster, string spellId, Vector3 target)
    {
        if (_phase != WarlockPhase.Combat) return;
        if (!_heroSlots.TryGetValue(caster.UniqueId, out int slot)) return;

        WarlockPlayerState? state = StateOf(slot);
        if (state == null || state.Eliminated) return;
        if (!state.Hero.IsValid || state.Hero.IsDead) return;

        string id = spellId;
        int slash = id.LastIndexOf('/');
        if (slash >= 0) id = id[(slash + 1)..];

        int abilitySlot = SlotOfAbility(state, spellId);
        if (abilitySlot < 0) return;
        int level = state.AbilityLevel[abilitySlot];

        switch (id)
        {
            case "cinder_ash_lance":
                CastAshLance(state, target, level);
                break;
            case "cinder_hook_of_slag":
                CastHookOfSlag(state, target, level);
                break;
            case "cinder_emberstep":
                CastEmberstep(state, target, level);
                break;
            case "cinder_quake_palm":
                CastQuakePalm(state, target, level);
                break;
            case "cinder_slag_bloom":
                CastSlagBloom(state, target, level);
                break;
            case "cinder_anvil_fist":
                CastAnvilFist(state, level);
                break;
            case "cinder_slag_rampart":
                CastSlagRampart(state, target, level);
                break;
            case "cinder_cinder_chain":
                CastCinderChain(state, level);
                break;
            case "cinder_vent_ride":
                CastVentRide(state, target, level);
                break;
            case "cinder_cinder_mend":
                CastCinderMend(state, level);
                break;
            case "cinder_ash_veil":
                CastAshVeil(state);
                break;
            case "cinder_molten_plate":
                CastMoltenPlate(state, level);
                break;
            case "cinder_grave_anchor":
                CastGraveAnchor(state);
                break;
            case "cinder_searing_brand":
                CastSearingBrand(state, target, level);
                break;
            case "cinder_ember_recall":
                CastEmberRecall(state);
                break;
            case "cinder_anvil_from_heaven":
                CastAnvilFromHeaven(state, target, level);
                break;
            case "cinder_slag_tide":
                CastSlagTide(state, target, level);
                break;
            case "cinder_pit_answers":
                CastPitAnswers(state, level);
                break;
            case "cinder_colossus_of_slag":
                CastColossus(state);
                break;
            case "cinder_caldera_break":
                CastCalderaBreak(state, level);
                break;
        }
    }

    private static int SlotOfAbility(WarlockPlayerState state, string spellId)
    {
        for (int slot = 0; slot < SlotAbilityIds.Length; slot++)
        {
            if (state.AbilityChoice[slot] < 0 || state.AbilityChoice[slot] >= SlotAbilityIds[slot].Length) continue;
            if (string.Equals(SlotAbilityIds[slot][state.AbilityChoice[slot]], spellId, StringComparison.OrdinalIgnoreCase))
                return slot;
        }
        return -1;
    }

    private void Schedule(float delay, Action action) =>
        _pending.Add(new PendingEffect { At = _matchSeconds + delay, Action = action });

    private List<UnitId> EnemiesInRadius(Vector3 center, float radius, int casterSlot)
    {
        List<UnitId> result = new();
        foreach (UnitId unit in _api.GetUnitsInRadius(center, radius))
        {
            if (!unit.IsValid || unit.IsDead) continue;
            WarlockPlayerState? state = StateOfUnit(unit.UniqueId);
            if (state == null || state.Eliminated || state.Slot == casterSlot) continue;
            if (unit.Player == casterSlot) continue;
            result.Add(unit);
        }
        return result;
    }

    private UnitId NearestEnemy(WarlockPlayerState state, float range)
    {
        UnitId best = UnitId.Invalid;
        float bestDistance = range;
        foreach (UnitId unit in _api.GetUnitsInRadius(state.Hero.Position, range))
        {
            if (!unit.IsValid || unit.IsDead) continue;
            WarlockPlayerState? other = StateOfUnit(unit.UniqueId);
            if (other == null || other.Eliminated || other.Slot == state.Slot) continue;
            float distance = Vector3.Distance(state.Hero.Position, unit.Position);
            if (distance >= bestDistance) continue;
            bestDistance = distance;
            best = unit;
        }
        return best;
    }

    private UnitId FirstEnemyInLine(WarlockPlayerState state, Vector3 origin, Vector3 direction, float length, float width)
    {
        UnitId best = UnitId.Invalid;
        float bestDistance = length;
        Vector3 forward = Normalize(direction);

        foreach (UnitId unit in _api.GetUnitsInRadius(origin, length))
        {
            if (!unit.IsValid || unit.IsDead) continue;
            WarlockPlayerState? other = StateOfUnit(unit.UniqueId);
            if (other == null || other.Eliminated || other.Slot == state.Slot) continue;

            Vector3 offset = unit.Position - origin;
            float along = Vector3.Dot(offset, forward);
            if (along < 0f || along > length) continue;

            Vector3 lateral = offset - forward * along;
            if (lateral.Length() > width) continue;
            if (along >= bestDistance) continue;

            bestDistance = along;
            best = unit;
        }

        return best;
    }

    private static Vector3 Normalize(Vector3 value) =>
        value.LengthSquared() < 0.0001f ? new Vector3(0f, 0f, 1f) : Vector3.Normalize(value);

    private float AbilityPower(WarlockPlayerState state)
    {
        float power = 1f;
        if (state.Items[ItemEmberEdge]) power += 0.1f;
        if (state.Items[ItemCrucibleOrb]) power += 0.2f;
        return power;
    }

    private void DealAbilityDamage(WarlockPlayerState state, UnitId target, float damage)
    {
        if (!target.IsValid || target.IsDead) return;
        _api.DealTypedDamage(state.Hero, target, damage * AbilityPower(state), "fire");
    }

    private float KnockbackResist(WarlockPlayerState state)
    {
        float resist = 0f;
        if (state.Items[ItemAnvilGirdle]) resist += 0.18f;
        if (state.PassiveChoice == PassiveMoltenSkin) resist += 0.18f;
        if (_matchSeconds <= state.VeilUntil) resist += 0.25f;
        if (_matchSeconds <= state.ColossusUntil) resist += 0.35f;
        return Math.Clamp(resist, 0f, 0.7f);
    }

    private void ApplyKnockback(UnitId target, Vector3 from, float basePush, int level)
    {
        WarlockPlayerState? state = StateOfUnit(target.UniqueId);
        if (state == null || state.Eliminated) return;
        if (!target.IsValid || target.IsDead) return;

        Vector3 direction = target.Position - from;
        if (direction.LengthSquared() < 0.0001f)
        {
            float angle = _api.RandomFloat(0f, MathF.PI * 2f);
            direction = new Vector3(MathF.Cos(angle), 0f, MathF.Sin(angle));
        }

        direction = Normalize(direction);
        float heatFactor = 1f + state.Heat / 100f * 1.6f;
        float levelFactor = 1f + 0.04f * (Math.Max(level, 1) - 1);
        float distance = basePush * heatFactor * (1f - KnockbackResist(state)) * levelFactor;

        state.Heat = MathF.Min(200f, state.Heat + 10f);
        Vector3 destination = target.Position + direction * distance;
        _api.TeleportUnit(target, destination);
        _api.SetUnitFacing(target, target.Position - direction);
    }

    private void ApplySlow(UnitId target, float percent, float duration)
    {
        WarlockPlayerState? state = StateOfUnit(target.UniqueId);
        if (state == null) return;
        state.SlowPercent = MathF.Max(state.SlowPercent, percent);
        state.SlowUntil = _matchSeconds + duration;
    }

    private void CastAshLance(WarlockPlayerState state, Vector3 target, int level)
    {
        UnitId enemy = FirstEnemyInLine(state, state.Hero.Position, target - state.Hero.Position, 12f, 1.6f);
        if (!enemy.IsValid) return;
        float[] damage = { 45f, 65f, 85f };
        float[] push = { 4f, 5f, 6f };
        DealAbilityDamage(state, enemy, damage[level - 1]);
        ApplyKnockback(enemy, state.Hero.Position, push[level - 1], level);
        _api.SpawnVisualEffect("fire_spear.rtex", enemy.Position, 1.5f);
    }

    private void CastHookOfSlag(WarlockPlayerState state, Vector3 target, int level)
    {
        UnitId enemy = FirstEnemyInLine(state, state.Hero.Position, target - state.Hero.Position, 12f, 1.4f);
        if (!enemy.IsValid) return;
        float[] damage = { 30f, 45f, 60f };
        float[] pull = { 6f, 7f, 8f };
        DealAbilityDamage(state, enemy, damage[level - 1]);
        PullToward(state, enemy, state.Hero.Position, pull[level - 1]);
        _api.SpawnVisualEffect("flame_trident_1.rtex", enemy.Position, 1.5f);
    }

    private void PullToward(WarlockPlayerState state, UnitId enemy, Vector3 destination, float distance)
    {
        Vector3 direction = Normalize(destination - enemy.Position);
        Vector3 step = direction * distance;
        Vector3 point = enemy.Position;
        for (int sample = 1; sample <= 6; sample++)
        {
            Vector3 candidate = enemy.Position + step * (sample / 6f);
            if (!_api.IsPointPassable(candidate.X, candidate.Z, PathingFlags.Ground)) break;
            point = candidate;
        }

        _api.TeleportUnit(enemy, point);
    }

    private void CastEmberstep(WarlockPlayerState state, Vector3 target, int level)
    {
        Vector3 direction = Normalize(target - state.Hero.Position);
        Vector3 origin = state.Hero.Position;
        Vector3 destination = origin + direction * 6.5f;
        Vector3 point = origin;
        for (int sample = 1; sample <= 8; sample++)
        {
            Vector3 candidate = origin + direction * (6.5f * sample / 8f);
            if (!_api.IsPointPassable(candidate.X, candidate.Z, PathingFlags.Ground)) break;
            point = candidate;
        }

        _api.TeleportUnit(state.Hero, point);
        float[] damage = { 12f, 18f, 24f };
        foreach (UnitId enemy in EnemiesInRadius(origin, 4f, state.Slot))
            DealAbilityDamage(state, enemy, damage[level - 1]);
        _api.SpawnVisualEffect("magic_boots.rtex", point, 1.5f);
    }

    private void CastQuakePalm(WarlockPlayerState state, Vector3 target, int level)
    {
        Vector3 direction = Normalize(target - state.Hero.Position);
        float[] damage = { 35f, 50f, 65f };
        float[] push = { 7f, 9f, 11f };

        foreach (UnitId enemy in EnemiesInRadius(state.Hero.Position, 5f, state.Slot))
        {
            Vector3 offset = Normalize(enemy.Position - state.Hero.Position);
            if (Vector3.Dot(offset, direction) < 0.35f) continue;
            DealAbilityDamage(state, enemy, damage[level - 1]);
            ApplyKnockback(enemy, state.Hero.Position, push[level - 1], level);
        }

        _api.SpawnGroundShockwave(state.Hero.Position, state.Hero.Position + direction * 5f, 2f, 1f, 0.5f, null);
    }

    private void CastSlagBloom(WarlockPlayerState state, Vector3 target, int level)
    {
        int slot = state.Slot;
        float[] damage = { 50f, 70f, 90f };
        float[] push = { 6f, 7f, 8f };
        Schedule(0.8f, () =>
        {
            WarlockPlayerState? caster = StateOf(slot);
            if (caster == null) return;
            _api.SpawnExpandingBurstSphere(target, 1f, 3.2f, 0.5f, null);
            foreach (UnitId enemy in EnemiesInRadius(target, 3.2f, slot))
            {
                DealAbilityDamage(caster, enemy, damage[level - 1]);
                ApplyKnockback(enemy, target, push[level - 1], level);
            }
        });
    }

    private void CastAnvilFist(WarlockPlayerState state, int level)
    {
        float[] damage = { 55f, 80f, 105f };
        float[] push = { 9f, 11f, 13f };

        foreach (UnitId enemy in EnemiesInRadius(state.Hero.Position, 3.4f, state.Slot))
        {
            DealAbilityDamage(state, enemy, damage[level - 1]);
            ApplyKnockback(enemy, state.Hero.Position, push[level - 1], level);
        }

        _api.SpawnGroundShockwave(state.Hero.Position, state.Hero.Position, 3.4f, 1.5f, 0.4f, null);
    }

    private void CastSlagRampart(WarlockPlayerState state, Vector3 target, int level)
    {
        Vector3 direction = Normalize(target - state.Hero.Position);
        float distance = MathF.Min(Vector3.Distance(state.Hero.Position, target), 8f);
        Vector3 center = state.Hero.Position + direction * MathF.Max(2f, distance);
        Vector3 perpendicular = new(-direction.Z, 0f, direction.X);

        Vector3[] samples =
        {
            center - perpendicular * 3f,
            center + perpendicular * 3f,
            center - perpendicular * 3f - direction * 0.8f,
            center + perpendicular * 3f + direction * 0.8f,
            center
        };

        foreach (Vector3 sample in samples)
            if (!_api.IsPointPassable(sample.X, sample.Z, PathingFlags.Ground))
            {
                _api.SendMessageToPlayer(state.Slot, "Slag Rampart needs open ground.");
                return;
            }

        int playerWalls = 0;
        foreach (WallState wall in _walls)
            if (wall.Slot == state.Slot) playerWalls++;

        if (playerWalls >= MaxWallsPerPlayer || _walls.Count >= MaxWallsGlobal)
        {
            _api.SendMessageToPlayer(state.Slot, "Too many ramparts are standing.");
            return;
        }

        float halfLength = 3f;
        float halfWidth = 0.8f;
        float minX = center.X - MathF.Abs(perpendicular.X) * halfLength - MathF.Abs(direction.X) * halfWidth;
        float maxX = center.X + MathF.Abs(perpendicular.X) * halfLength + MathF.Abs(direction.X) * halfWidth;
        float minZ = center.Z - MathF.Abs(perpendicular.Z) * halfLength - MathF.Abs(direction.Z) * halfWidth;
        float maxZ = center.Z + MathF.Abs(perpendicular.Z) * halfLength + MathF.Abs(direction.Z) * halfWidth;

        _api.SetRegionPathing(minX, minZ, maxX, maxZ, PathingFlags.Ground, true);
        float[] duration = { 3.5f, 4f, 4.5f };
        _walls.Add(new WallState
        {
            MinX = minX,
            MinZ = minZ,
            MaxX = maxX,
            MaxZ = maxZ,
            ExpiresAt = _matchSeconds + duration[level - 1],
            Slot = state.Slot,
            Samples = samples
        });

        _api.SpawnVisualEffect("stone_forge.rtex", center, 2f);
        _api.SendMessageToPlayer(state.Slot, "Slag Rampart is up.");
    }

    private void CastCinderChain(WarlockPlayerState state, int level)
    {
        float[] damage = { 25f, 35f, 45f };
        foreach (UnitId enemy in EnemiesInRadius(state.Hero.Position, 5.5f, state.Slot))
        {
            DealAbilityDamage(state, enemy, damage[level - 1]);
            PullToward(state, enemy, state.Hero.Position, 3f);
            ApplySlow(enemy, 0.3f, 2f);
        }

        _api.SpawnVisualEffect("lightning_gem.rtex", state.Hero.Position, 2f);
    }

    private void CastVentRide(WarlockPlayerState state, Vector3 target, int level)
    {
        float[] damage = { 40f, 55f, 70f };
        Vector3 origin = state.Hero.Position;
        Vector3 nearest = origin;
        float best = 12f;

        foreach (Vector3 vent in _ventPositions)
        {
            float distance = Vector3.Distance(origin, vent);
            if (distance >= best) continue;
            best = distance;
            nearest = vent;
        }

        Vector3 exit = nearest == origin ? origin + Normalize(target - origin) * 8f : nearest + Normalize(nearest - origin) * 8f;
        if (!_api.IsPointPassable(exit.X, exit.Z, PathingFlags.Ground))
            exit = origin;

        _api.TeleportUnit(state.Hero, exit);
        foreach (UnitId enemy in EnemiesInRadius(origin, 3f, state.Slot))
            DealAbilityDamage(state, enemy, damage[level - 1]);
        _api.SpawnVisualEffect("fire_elemental_2.rtex", origin, 2f);
    }

    private void CastCinderMend(WarlockPlayerState state, int level)
    {
        float[] heal = { 0.12f, 0.16f, 0.2f };
        _api.HealUnit(state.Hero, state.Hero.MaxHealth * heal[level - 1]);

        float[] damage = { 25f, 40f, 55f };
        foreach (UnitId enemy in EnemiesInRadius(state.Hero.Position, 4f, state.Slot))
            DealAbilityDamage(state, enemy, damage[level - 1]);
        _api.SpawnVisualEffect("divine_flame.rtex", state.Hero.Position, 2f);
    }

    private void CastAshVeil(WarlockPlayerState state)
    {
        state.VeilUntil = _matchSeconds + 2.5f;
        ApplyHeroStats(state.Slot, true);
        _api.SpawnVisualEffect("magic_shield_3.rtex", state.Hero.Position, 2f);
    }

    private void CastMoltenPlate(WarlockPlayerState state, int level)
    {
        float[] shield = { 100f, 150f, 200f };
        state.ShieldAmount = shield[level - 1];
        state.ShieldReflect = 10f + (level - 1) * 5f;
        state.ShieldUntil = _matchSeconds + 5f;
        ApplyHeroStats(state.Slot, true);
        _api.SpawnVisualEffect("crystal_shield.rtex", state.Hero.Position, 2f);
    }

    private void CastGraveAnchor(WarlockPlayerState state)
    {
        state.AnchorActive = true;
        state.AnchorPosition = state.Hero.Position;
        state.AnchorUntil = _matchSeconds + 6f;
        _api.SpawnVisualEffect("ancient_pool.rtex", state.AnchorPosition, 2f);
        _api.SendMessageToPlayer(state.Slot, "Grave Anchor is set for 6 seconds.");
    }

    private void CastSearingBrand(WarlockPlayerState state, Vector3 target, int level)
    {
        UnitId enemy = FirstEnemyInLine(state, state.Hero.Position, target - state.Hero.Position, 10f, 3.5f);
        if (!enemy.IsValid) return;
        float[] damage = { 35f, 50f, 65f };
        DealAbilityDamage(state, enemy, damage[level - 1]);
        ApplySlow(enemy, 0.4f, 2.5f);
        _api.SpawnVisualEffect("flaming_skull_1.rtex", enemy.Position, 2f);
    }

    private void CastEmberRecall(WarlockPlayerState state)
    {
        if (state.BeaconActive && _matchSeconds <= state.BeaconUntil)
        {
            state.BeaconActive = false;
            _api.TeleportUnit(state.Hero, state.Beacon);
            _api.SpawnVisualEffect("clock.rtex", state.Beacon, 2f);
            return;
        }

        state.Beacon = state.Hero.Position;
        state.BeaconUntil = _matchSeconds + 6f;
        state.BeaconActive = true;
        _api.SendMessageToPlayer(state.Slot, "Ember Recall beacon set. Cast again to return.");
    }

    private void CastAnvilFromHeaven(WarlockPlayerState state, Vector3 target, int level)
    {
        int slot = state.Slot;
        float[] damage = { 90f, 130f, 170f };
        float[] push = { 12f, 15f, 18f };
        _api.SpawnTargetIndicator(target, new Vector3(5f, 0f, 5f));
        Schedule(1.2f, () =>
        {
            WarlockPlayerState? caster = StateOf(slot);
            if (caster == null) return;
            _api.SpawnExpandingBurstSphere(target, 1.5f, 5f, 0.7f, null);
            foreach (UnitId enemy in EnemiesInRadius(target, 5f, slot))
            {
                DealAbilityDamage(caster, enemy, damage[level - 1]);
                ApplyKnockback(enemy, target, push[level - 1], level);
            }
        });
    }

    private void CastSlagTide(WarlockPlayerState state, Vector3 target, int level)
    {
        float[] damage = { 70f, 100f, 130f };
        float[] push = { 7f, 9f, 11f };

        foreach (UnitId enemy in EnemiesInRadius(target, 9f, state.Slot))
        {
            DealAbilityDamage(state, enemy, damage[level - 1]);
            ApplyKnockback(enemy, target, push[level - 1], level);
        }

        _api.SpawnExpandingGroundRing(target, 9f, 1.5f, 1f, null);
    }

    private void CastPitAnswers(WarlockPlayerState state, int level)
    {
        UnitId enemy = NearestEnemy(state, 12f);
        if (!enemy.IsValid) return;

        Vector3 self = state.Hero.Position;
        _api.SwapUnitPositions(state.Hero, enemy);
        _api.StunUnit(enemy, 0.3f);
        float[] damage = { 40f, 60f, 80f };
        DealAbilityDamage(state, enemy, damage[level - 1]);
        _api.SpawnVisualEffect("cosmic_orb.rtex", self, 2f);
    }

    private void CastColossus(WarlockPlayerState state)
    {
        state.ColossusUntil = _matchSeconds + 8f;
        ApplyHeroStats(state.Slot, true);
        _api.SpawnVisualEffect("stone_lich.rtex", state.Hero.Position, 2.5f);
        _api.SendMessageToPlayer(state.Slot, "Colossus of Slag: bigger, heavier, harder to move.");
    }

    private void CastCalderaBreak(WarlockPlayerState state, int level)
    {
        int slot = state.Slot;
        state.RootUntil = _matchSeconds + 1.5f;
        _api.SetUnitCommandsFrozen(state.Hero, true);
        float[] damage = { 100f, 140f, 180f };
        float[] push = { 11f, 13f, 15f };
        Vector3 center = state.Hero.Position;

        Schedule(1.5f, () =>
        {
            WarlockPlayerState? caster = StateOf(slot);
            if (caster == null) return;
            if (caster.Hero.IsValid && !caster.Hero.IsDead)
                _api.SetUnitCommandsFrozen(caster.Hero, false);
            _api.SpawnExpandingGroundRing(center, 8f, 2f, 1f, null);
            foreach (UnitId enemy in EnemiesInRadius(center, 8f, slot))
            {
                DealAbilityDamage(caster, enemy, damage[level - 1]);
                ApplyKnockback(enemy, center, push[level - 1], level);
            }
        });
    }
}
