namespace Realm.Maps;

using System;
using System.Collections.Generic;
using System.Numerics;
using Realm.Ecs;
using Realm.MapAPI;

public partial class MapScript
{
    private const float AshLanceTelegraphSeconds = 0.4f;
    private const float HookTelegraphSeconds = 0.35f;
    private const float BrandTelegraphSeconds = 0.25f;
    private const float SlagTideTelegraphSeconds = 0.6f;
    private const float SlagTideRadius = 9f;
    private const float AnvilCrushSeconds = 1.2f;
    private const float AnvilCrushRadius = 5f;
    private const float PushBodyRadius = 0.4f;
    private const float WallEscapeClearance = 0.3f;
    private const float WallEscapeSlack = 2f;
    private const float WallEscapeStep = 0.5f;
    private const float WallEscapeSearchRadius = 4f;
    private const int WallEscapeHeadings = 8;
    private const int WallEscapePasses = 4;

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

        float castRange = CastRangeFor(id);
        if (castRange > 0f)
        {
            Vector3 aim = new(target.X, state.Hero.Position.Y, target.Z);
            if (FlatDistance(state.Hero.Position, aim) > castRange)
            {
                WalkIntoRange(state, spellId, id, aim, castRange);
                return;
            }
        }

        CastFor(state, spellId, id, target);
    }

    private void CastFor(WarlockPlayerState state, string spellId, string id, Vector3 target)
    {
        if (string.Equals(id, "cinder_ember_shove", StringComparison.OrdinalIgnoreCase))
        {
            CastEmberShove(state, target);
            return;
        }

        int abilitySlot = SlotOfAbility(state, spellId);
        if (abilitySlot < 0) return;
        int level = state.AbilityLevel[abilitySlot];

        _api.SpawnExpandingBurstSphere(state.Hero.Position, 2.2f, 14f, 0.35f, CollapseColor);
        _api.ShakePlayerCamera(state.Slot, 0.1f, 0.15f);
        _api.CreateFloatingText(AbilityNameOf(id), state.Hero.Position + new Vector3(0f, 2.6f, 0f), CastColor, 1f);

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

        float applied = damage * AbilityPower(state);
        _api.DealTypedDamage(state.Hero, target, applied, "magic");
        // The engine draws the hit that lands: a flash on the body, a spark where it struck and the number over it.
        // The map printing its own number as well is how every fight ended up with two of them, one of them stale.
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

    private void ApplyKnockback(WarlockPlayerState? caster, UnitId target, Vector3 from, float basePush, int level)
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

        // Only a rampart shortens a push. Nothing else does, so a knock into the lava ring still carries a body over the
        // edge, and a shove that ends against a wall is the one that lands harder.
        float travelled = DistanceBeforeWall(target.Position, direction, distance);
        bool slammed = travelled < distance - 0.05f;
        Vector3 destination = target.Position + direction * travelled;
        Vector3 pushColor = Vector3.Lerp(CollapseColor, CollapseHotColor, MathF.Min(1f, state.Heat / 200f));

        _api.PushUnit(target, from, travelled, 0.28f);
        _api.SetUnitFacing(target, target.Position - direction);

        if (travelled > 1.5f)
            _api.SpawnExpandingBurstSphere(destination, 0.9f, 8f, 0.25f, pushColor);

        if (!slammed) return;

        _api.SpawnExpandingBurstSphere(destination, 1.4f, 11f, 0.35f, CollapseHotColor);
        _api.CreateFloatingText("Slam", destination + new Vector3(0f, 2.4f, 0f), CollapseHotColor, 0.8f);
        if (caster != null) DealAbilityDamage(caster, target, SlamDamage(level));
    }

    private static float SlamDamage(int level) => 8f + 4f * (Math.Max(level, 1) - 1);

    private float DistanceBeforeWall(Vector3 origin, Vector3 direction, float distance)
    {
        float nearest = distance;
        foreach (WallState wall in _walls)
        {
            if (wall.ExpiresAt <= _matchSeconds) continue;

            WallFrame(wall, out Vector2 lengthAxis, out Vector2 widthAxis);
            Vector2 offset = new(origin.X - wall.Center.X, origin.Z - wall.Center.Z);
            Vector2 travel = new(direction.X * distance, direction.Z * distance);

            if (!TryClipToRectangle(Vector2.Dot(offset, lengthAxis), Vector2.Dot(travel, lengthAxis), wall.HalfLength, out float lengthEnter, out float lengthExit)) continue;
            if (!TryClipToRectangle(Vector2.Dot(offset, widthAxis), Vector2.Dot(travel, widthAxis), wall.HalfWidth, out float widthEnter, out float widthExit)) continue;

            float enter = MathF.Max(lengthEnter, widthEnter);
            float exit = MathF.Min(lengthExit, widthExit);
            if (enter > exit) continue;
            if (enter <= 0f) continue;

            float allowed = enter * distance - PushBodyRadius;
            if (allowed < nearest) nearest = allowed;
        }

        return MathF.Max(0f, nearest);
    }

    private static void WallFrame(WallState wall, out Vector2 lengthAxis, out Vector2 widthAxis)
    {
        float yawRadians = wall.YawDegrees * (MathF.PI / 180f);
        lengthAxis = new Vector2(MathF.Sin(yawRadians), MathF.Cos(yawRadians));
        widthAxis = new Vector2(MathF.Cos(yawRadians), -MathF.Sin(yawRadians));
    }

    private bool TryPlanWallEscape(WallState wall, Vector3 point, out Vector3 outward, out float travel)
    {
        WallFrame(wall, out Vector2 lengthAxis, out Vector2 widthAxis);
        Vector2 offset = new(point.X - wall.Center.X, point.Z - wall.Center.Z);
        float alongLength = Vector2.Dot(offset, lengthAxis);
        float alongWidth = Vector2.Dot(offset, widthAxis);

        outward = default;
        travel = 0f;
        if (MathF.Abs(alongLength) > wall.HalfLength + PushBodyRadius) return false;
        if (MathF.Abs(alongWidth) > wall.HalfWidth + PushBodyRadius) return false;

        float side = alongWidth >= 0f ? 1f : -1f;
        float reach = wall.HalfWidth + PushBodyRadius + WallEscapeClearance;
        outward = WallOutward(widthAxis, side);
        travel = FreeTravel(point, outward, reach - MathF.Abs(alongWidth));
        if (IsGroundPassable(point + outward * travel)) return true;

        Vector3 flippedOutward = WallOutward(widthAxis, -side);
        float flippedTravel = FreeTravel(point, flippedOutward, reach + MathF.Abs(alongWidth));
        if (IsGroundPassable(point + flippedOutward * flippedTravel))
        {
            outward = flippedOutward;
            travel = flippedTravel;
        }

        return true;
    }

    private static Vector3 WallOutward(Vector2 widthAxis, float side) =>
        new(widthAxis.X * side, 0f, widthAxis.Y * side);

    private bool IsGroundPassable(Vector3 point) =>
        _api.IsPointPassable(point.X, point.Z, PathingFlags.Ground);

    private void ShoveOutOfWall(UnitId unit, WallState wall)
    {
        if (!unit.IsValid || unit.IsDead) return;
        if (!TryPlanWallEscape(wall, unit.Position, out Vector3 outward, out float travel)) return;

        _api.PushUnit(unit, unit.Position - outward, travel, 0.22f);
        _api.SpawnExpandingBurstSphere(unit.Position, 0.9f, 9f, 0.25f, CollapseColor);
        _api.CreateFloatingText("Jolted", unit.Position + new Vector3(0f, 2.4f, 0f), CollapseColor, 0.9f);
    }

    private float FreeTravel(Vector3 origin, Vector3 outward, float travel)
    {
        for (float probe = travel; probe <= travel + WallEscapeSlack; probe += WallEscapeStep)
            if (IsGroundPassable(origin + outward * probe)) return probe;

        return travel;
    }

    private Vector3 StepOutOfWalls(Vector3 point)
    {
        bool escaped = false;
        for (int pass = 0; pass < WallEscapePasses; pass++)
        {
            bool moved = false;
            foreach (WallState wall in _walls)
            {
                if (wall.ExpiresAt <= _matchSeconds) continue;
                if (!TryPlanWallEscape(wall, point, out Vector3 outward, out float travel)) continue;

                point += outward * travel;
                moved = true;
            }

            if (!moved) break;
            escaped = true;
        }

        return escaped ? NearestOpenGround(point) : point;
    }

    private Vector3 NearestOpenGround(Vector3 point)
    {
        if (IsGroundPassable(point)) return point;

        for (float radius = WallEscapeStep; radius <= WallEscapeSearchRadius; radius += WallEscapeStep)
            for (int index = 0; index < WallEscapeHeadings; index++)
            {
                float angle = MathF.Tau * index / WallEscapeHeadings;
                Vector3 candidate = point + new Vector3(MathF.Cos(angle), 0f, MathF.Sin(angle)) * radius;
                if (IsGroundPassable(candidate)) return candidate;
            }

        return point;
    }

    private static bool TryClipToRectangle(float start, float travel, float halfExtent, out float enter, out float exit)
    {
        if (MathF.Abs(travel) < 0.0001f)
        {
            bool inside = MathF.Abs(start) <= halfExtent;
            enter = inside ? float.NegativeInfinity : float.PositiveInfinity;
            exit = inside ? float.PositiveInfinity : float.NegativeInfinity;
            return inside;
        }

        float first = (-halfExtent - start) / travel;
        float second = (halfExtent - start) / travel;
        enter = MathF.Min(first, second);
        exit = MathF.Max(first, second);
        return true;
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
        int slot = state.Slot;
        float[] damage = { 45f, 65f, 85f };
        float[] push = { 4f, 5f, 6f };
        Vector3 origin = state.Hero.Position;
        // The band shows where the lance will go before it goes, and the lance itself is seen to fly: a player who can
        // read both can step out of the way.
        _api.DrawCastTelegraph(CastTelegraphShape.Line, origin, enemy.Position, 1.8f, AshLanceTelegraphSeconds, CollapseColor);
        float flight = Vector3.Distance(origin, enemy.Position);
        _api.SpawnProjectile("fire_lance", origin + new Vector3(0f, 1.2f, 0f), enemy.Position + new Vector3(0f, 1.2f, 0f), MathF.Max(6f, flight / AshLanceTelegraphSeconds));
        Schedule(AshLanceTelegraphSeconds, () =>
        {
            WarlockPlayerState? caster = StateOf(slot);
            if (caster == null) return;
            if (!enemy.IsValid || enemy.IsDead) return;
            DealAbilityDamage(caster, enemy, damage[level - 1]);
            ApplyKnockback(caster, enemy, origin, push[level - 1], level);
            _api.SpawnGroundShockwave(origin, Normalize(enemy.Position - origin), 12f, 18f, 0.45f, CollapseColor);
            _api.SpawnTargetIndicator(enemy.Position, CollapseColor);
        });
    }

    private void CastHookOfSlag(WarlockPlayerState state, Vector3 target, int level)
    {
        UnitId enemy = FirstEnemyInLine(state, state.Hero.Position, target - state.Hero.Position, 12f, 1.4f);
        if (!enemy.IsValid) return;
        int slot = state.Slot;
        float[] damage = { 30f, 45f, 60f };
        float[] pull = { 6f, 7f, 8f };
        _api.DrawCastTelegraph(CastTelegraphShape.Line, state.Hero.Position, enemy.Position, 1.6f, HookTelegraphSeconds, CollapseColor);
        Schedule(HookTelegraphSeconds, () =>
        {
            WarlockPlayerState? caster = StateOf(slot);
            if (caster == null) return;
            if (!enemy.IsValid || enemy.IsDead) return;
            DealAbilityDamage(caster, enemy, damage[level - 1]);
            PullToward(enemy, caster.Hero.Position, pull[level - 1]);
            _api.SpawnGroundShockwave(caster.Hero.Position, Normalize(enemy.Position - caster.Hero.Position), 12f, 18f, 0.45f, CollapseColor);
            _api.SpawnTargetIndicator(enemy.Position, CollapseColor);
        });
    }

    private void PullToward(UnitId enemy, Vector3 destination, float distance)
    {
        // A pull towards the caster is a push away from him with a negative distance. It still stops short of a wall,
        // which is what this did before; it now draws a body travelling instead of one blinking.
        _api.PushUnit(enemy, destination, -distance, 0.3f, PushPathMode.StopAtObstacle);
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
        _api.SpawnExpandingGroundRing(point, 6.5f, 14f, 0.45f, CollapseColor);
        _api.SpawnTargetIndicator(point, CollapseColor);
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
            ApplyKnockback(state, enemy, state.Hero.Position, push[level - 1], level);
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
                ApplyKnockback(caster, enemy, target, push[level - 1], level);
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
            ApplyKnockback(state, enemy, state.Hero.Position, push[level - 1], level);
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

        float halfLength = 3.2f;
        float halfWidth = 0.8f;
        // The wall that blocks movement was invisible: only the ground it closed was real. It is raised as an effect
        // that stands in the world for as long as the ground stays closed, so a player sees what they must walk around.
        float wallYaw = MathF.Atan2(perpendicular.X, perpendicular.Z) * (180f / MathF.PI);

        _api.SetOrientedRegionPathing(center.X, center.Z, halfLength, halfWidth, wallYaw, PathingFlags.Ground, true);

        float duration = RampartDuration(level);
        int vfxHandle = _api.SpawnWorldVfx("warlock/rampart_wall", center, new Vector3(1.6f, 2.2f, 6.4f), wallYaw, duration);
        Vector3 edgeNear = center - direction * halfWidth;
        Vector3 edgeFar = center + direction * halfWidth;
        _api.DrawLineOnTerrain(
            new Vector2(edgeNear.X - perpendicular.X * halfLength, edgeNear.Z - perpendicular.Z * halfLength),
            new Vector2(edgeNear.X + perpendicular.X * halfLength, edgeNear.Z + perpendicular.Z * halfLength),
            CollapseColor, duration, 0.25f);
        _api.DrawLineOnTerrain(
            new Vector2(edgeFar.X - perpendicular.X * halfLength, edgeFar.Z - perpendicular.Z * halfLength),
            new Vector2(edgeFar.X + perpendicular.X * halfLength, edgeFar.Z + perpendicular.Z * halfLength),
            CollapseColor, duration, 0.25f);
        WallState rampart = new WallState
        {
            Id = ++_nextWallId,
            Center = center,
            HalfLength = halfLength,
            HalfWidth = halfWidth,
            YawDegrees = wallYaw,
            ExpiresAt = _matchSeconds + duration,
            Slot = state.Slot,
            Samples = samples,
            VfxHandle = vfxHandle
        };
        _walls.Add(rampart);

        foreach (UnitId unit in _api.GetUnitsInRadius(center, halfLength + halfWidth + PushBodyRadius))
            ShoveOutOfWall(unit, rampart);

        _api.SpawnGroundShockwave(center, perpendicular, 6f, 10f, 0.6f, CollapseColor);
        _api.SpawnTargetIndicator(center, CollapseColor);
        _api.SendMessageToPlayer(state.Slot, "Slag Rampart is up.");
    }

    private static float RampartDuration(int level) => level switch
    {
        <= 1 => 5f,
        2 => 5.5f,
        _ => 6f
    };

    private void CastCinderChain(WarlockPlayerState state, int level)
    {
        float[] damage = { 25f, 35f, 45f };
        foreach (UnitId enemy in EnemiesInRadius(state.Hero.Position, 5.5f, state.Slot))
        {
            DealAbilityDamage(state, enemy, damage[level - 1]);
            PullToward(enemy, state.Hero.Position, 3f);
            ApplySlow(enemy, 0.3f, 2f);
        }

        _api.SpawnExpandingGroundRing(state.Hero.Position, 5.5f, 12f, 0.45f, CollapseColor);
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
        _api.SpawnExpandingBurstSphere(origin, 3f, 12f, 0.5f, CollapseColor);
        _api.SpawnExpandingGroundRing(exit, 2.5f, 8f, 0.4f, CollapseColor);
    }

    private void CastCinderMend(WarlockPlayerState state, int level)
    {
        float[] heal = { 0.12f, 0.16f, 0.2f };
        _api.HealUnit(state.Hero, state.Hero.MaxHealth * heal[level - 1]);

        float[] damage = { 25f, 40f, 55f };
        foreach (UnitId enemy in EnemiesInRadius(state.Hero.Position, 4f, state.Slot))
            DealAbilityDamage(state, enemy, damage[level - 1]);
        _api.SpawnExpandingGroundRing(state.Hero.Position, 4f, 8f, 0.6f, HealColor);
    }

    private void CastAshVeil(WarlockPlayerState state)
    {
        state.VeilUntil = _matchSeconds + 2.5f;
        ApplyHeroStats(state.Slot, true);
        _api.SpawnExpandingGroundRing(state.Hero.Position, 2.5f, 6f, 0.5f, ShieldColor);
    }

    private void CastMoltenPlate(WarlockPlayerState state, int level)
    {
        float[] shield = { 100f, 150f, 200f };
        state.ShieldAmount = shield[level - 1];
        state.ShieldReflect = 10f + (level - 1) * 5f;
        state.ShieldUntil = _matchSeconds + 5f;
        ApplyHeroStats(state.Slot, true);
        _api.SpawnExpandingGroundRing(state.Hero.Position, 3f, 7f, 0.55f, ShieldColor);
    }

    private void CastGraveAnchor(WarlockPlayerState state)
    {
        state.AnchorActive = true;
        state.AnchorPosition = state.Hero.Position;
        state.AnchorUntil = _matchSeconds + 6f;
        _api.SpawnExpandingGroundRing(state.AnchorPosition, 2f, 6f, 0.8f, ShieldColor);
        _api.SendMessageToPlayer(state.Slot, "Grave Anchor is set for 6 seconds.");
    }

    private void CastSearingBrand(WarlockPlayerState state, Vector3 target, int level)
    {
        UnitId enemy = FirstEnemyInLine(state, state.Hero.Position, target - state.Hero.Position, 10f, 3.5f);
        if (!enemy.IsValid) return;
        int slot = state.Slot;
        float[] damage = { 35f, 50f, 65f };
        _api.DrawCastTelegraph(CastTelegraphShape.Line, state.Hero.Position, enemy.Position, 3.5f, BrandTelegraphSeconds, CollapseColor);
        Schedule(BrandTelegraphSeconds, () =>
        {
            WarlockPlayerState? caster = StateOf(slot);
            if (caster == null) return;
            if (!enemy.IsValid || enemy.IsDead) return;
            DealAbilityDamage(caster, enemy, damage[level - 1]);
            ApplySlow(enemy, 0.4f, 2.5f);
            _api.SpawnGroundShockwave(caster.Hero.Position, Normalize(enemy.Position - caster.Hero.Position), 10f, 16f, 0.45f, CollapseColor);
            _api.SpawnTargetIndicator(enemy.Position, CollapseColor);
        });
    }

    private void CastEmberRecall(WarlockPlayerState state)
    {
        if (state.BeaconActive && _matchSeconds <= state.BeaconUntil)
        {
            state.BeaconActive = false;
            Vector3 landing = StepOutOfWalls(state.Beacon);
            _api.TeleportUnit(state.Hero, landing);
            _api.SpawnExpandingGroundRing(landing, 2f, 6f, 0.6f, ShieldColor);
            if (Vector3.DistanceSquared(landing, state.Beacon) > 0.0001f)
                _api.CreateFloatingText("Recall blocked", landing + new Vector3(0f, 2.4f, 0f), ShieldColor, 1.2f);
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
        _api.DrawCastTelegraph(CastTelegraphShape.Circle, target, target, AnvilCrushRadius, AnvilCrushSeconds, CollapseColor);
        Schedule(AnvilCrushSeconds, () =>
        {
            WarlockPlayerState? caster = StateOf(slot);
            if (caster == null) return;
            _api.SpawnExpandingBurstSphere(target, 1.5f, 5f, 0.7f, null);
            foreach (UnitId enemy in EnemiesInRadius(target, 5f, slot))
            {
                DealAbilityDamage(caster, enemy, damage[level - 1]);
                ApplyKnockback(caster, enemy, target, push[level - 1], level);
            }
        });
    }

    private void CastSlagTide(WarlockPlayerState state, Vector3 target, int level)
    {
        int slot = state.Slot;
        float[] damage = { 70f, 100f, 130f };
        float[] push = { 7f, 9f, 11f };
        Vector3 center = new(target.X, state.Hero.Position.Y, target.Z);

        _api.DrawCastTelegraph(CastTelegraphShape.Circle, center, center, SlagTideRadius, SlagTideTelegraphSeconds, CollapseColor);
        Schedule(SlagTideTelegraphSeconds, () =>
        {
            WarlockPlayerState? caster = StateOf(slot);
            if (caster == null) return;

            foreach (UnitId enemy in EnemiesInRadius(center, SlagTideRadius, slot))
            {
                DealAbilityDamage(caster, enemy, damage[level - 1]);
                ApplyKnockback(caster, enemy, center, push[level - 1], level);
            }

            _api.SpawnExpandingGroundRing(center, SlagTideRadius, 1.5f, 1f, null);
        });
    }

    private void CastPitAnswers(WarlockPlayerState state, int level)
    {
        UnitId enemy = NearestEnemy(state, 12f);
        if (!enemy.IsValid) return;

        Vector3 self = state.Hero.Position;
        Vector3 enemyPosition = enemy.Position;
        Vector3 heroLanding = StepOutOfWalls(enemyPosition);
        Vector3 enemyLanding = StepOutOfWalls(self);
        _api.TeleportUnit(state.Hero, heroLanding);
        _api.TeleportUnit(enemy, enemyLanding);
        if (Vector3.DistanceSquared(heroLanding, enemyPosition) > 0.0001f || Vector3.DistanceSquared(enemyLanding, self) > 0.0001f)
            _api.CreateFloatingText("Swap blocked", heroLanding + new Vector3(0f, 2.4f, 0f), ShieldColor, 1.2f);
        _api.StunUnit(enemy, 0.3f);
        float[] damage = { 40f, 60f, 80f };
        DealAbilityDamage(state, enemy, damage[level - 1]);
        _api.SpawnExpandingBurstSphere(self, 3f, 12f, 0.5f, CollapseColor);
    }

    private void CastColossus(WarlockPlayerState state)
    {
        state.ColossusUntil = _matchSeconds + 8f;
        ApplyHeroStats(state.Slot, true);
        _api.SpawnExpandingBurstSphere(state.Hero.Position, 4f, 10f, 0.6f, CollapseColor);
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
                ApplyKnockback(caster, enemy, center, push[level - 1], level);
            }
        });
    }

    private const float EmberShoveRadius = 3.4f;
    private const float EmberShoveTelegraphSeconds = 0.9f;
    private const float EmberShovePush = 10f;
    private const int ShoveRingSegments = 20;
    private const float ShoveRingWidth = 0.35f;

    private void CastEmberShove(WarlockPlayerState state, Vector3 target)
    {
        Vector3 origin = state.Hero.Position;
        Vector3 point = new(target.X, origin.Y, target.Z);
        int slot = state.Slot;

        _api.SpawnTargetIndicator(point, CollapseColor);
        _api.SpawnExpandingGroundRing(
            point, EmberShoveRadius, EmberShoveRadius / EmberShoveTelegraphSeconds, EmberShoveTelegraphSeconds, CollapseColor);
        DrawShoveCircle(point, EmberShoveTelegraphSeconds);
        _api.CreateFloatingText("Ember Shove", point + new Vector3(0f, 2.4f, 0f), CollapseColor, 1.2f);

        Schedule(EmberShoveTelegraphSeconds, () =>
        {
            WarlockPlayerState? caster = StateOf(slot);
            if (caster == null || caster.Eliminated) return;

            _api.SpawnGroundShockwave(point, Normalize(point - origin), EmberShoveRadius, 16f, 0.45f, CollapseColor);
            _api.SpawnExpandingBurstSphere(point, EmberShoveRadius + 0.6f, 16f, 0.4f, CollapseColor);

            foreach (UnitId enemy in EnemiesInRadius(point, EmberShoveRadius, slot))
            {
                ApplyKnockback(caster, enemy, origin, EmberShovePush, 1);
            }
        });
    }

    private void DrawShoveCircle(Vector3 center, float duration)
    {
        for (int index = 0; index < ShoveRingSegments; index++)
        {
            float startAngle = MathF.Tau * index / ShoveRingSegments;
            float endAngle = MathF.Tau * (index + 1) / ShoveRingSegments;
            Vector2 start = new(
                center.X + MathF.Cos(startAngle) * EmberShoveRadius,
                center.Z + MathF.Sin(startAngle) * EmberShoveRadius);
            Vector2 end = new(
                center.X + MathF.Cos(endAngle) * EmberShoveRadius,
                center.Z + MathF.Sin(endAngle) * EmberShoveRadius);
            _api.DrawLineOnTerrain(start, end, CollapseColor, duration, ShoveRingWidth);
        }
    }

    private const float PendingCastTimeoutSeconds = 4f;

    private static readonly Vector3 HealColor = new(0.35f, 1f, 0.45f);
    private static readonly Vector3 ShieldColor = new(0.45f, 0.7f, 1f);
    private static readonly Vector3 CastColor = new(1f, 0.78f, 0.4f);
    private static readonly Vector3 DamageColor = new(1f, 0.4f, 0.3f);

    private readonly List<PendingCast> _pendingCasts = new();

    private class PendingCast
    {
        public int Slot;
        public string SpellId = string.Empty;
        public string AbilityId = string.Empty;
        public Vector3 Target;
        public float Range;
        public float ExpiresAt;
    }

    private static float CastRangeFor(string abilityId) => abilityId switch
    {
        "cinder_ash_lance" => 12f,
        "cinder_hook_of_slag" => 12f,
        "cinder_emberstep" => 9f,
        "cinder_slag_bloom" => 10f,
        "cinder_slag_rampart" => 8f,
        "cinder_vent_ride" => 9f,
        "cinder_searing_brand" => 10f,
        "cinder_anvil_from_heaven" => 14f,
        "cinder_slag_tide" => 12f,
        "cinder_pit_answers" => 12f,
        _ => 0f
    };

    private static float FlatDistance(Vector3 left, Vector3 right)
    {
        float x = left.X - right.X;
        float z = left.Z - right.Z;
        return MathF.Sqrt(x * x + z * z);
    }

    private static string AbilityNameOf(string abilityId)
    {
        for (int slot = 0; slot < SlotAbilityIds.Length; slot++)
        {
            for (int option = 0; option < SlotAbilityIds[slot].Length; option++)
            {
                if (SlotAbilityIds[slot][option].EndsWith("/" + abilityId, StringComparison.OrdinalIgnoreCase))
                    return SlotAbilityNames[slot * SlotOptionCount + option];
            }
        }

        return abilityId;
    }

    private float ManaCostOfAbility(WarlockPlayerState state, string spellId)
    {
        if (string.Equals(spellId, EmberShoveAbilityId, StringComparison.OrdinalIgnoreCase)) return EmberShoveManaCost;

        int slot = SlotOfAbility(state, spellId);
        if (slot < 0) return 0f;
        return ManaCostFor(slot, Math.Max(1, state.AbilityLevel[slot]));
    }

    private void WalkIntoRange(WarlockPlayerState state, string spellId, string abilityId, Vector3 target, float range)
    {
        CancelPendingCast(state.Slot, true);
        if (!state.Hero.IsValid || state.Hero.IsDead) return;

        Vector3 origin = state.Hero.Position;
        Vector3 direction = Normalize(target - origin);
        float standOff = MathF.Max(1f, range * 0.7f);
        Vector3 stand = target - direction * standOff;
        stand.Y = origin.Y;

        if (!_api.IsPointPassable(stand.X, stand.Z, PathingFlags.Ground) || !InsideArena(stand))
        {
            Vector3 reachable = origin;
            for (int sample = 1; sample <= 6; sample++)
            {
                Vector3 candidate = origin + (stand - origin) * (sample / 6f);
                if (!_api.IsPointPassable(candidate.X, candidate.Z, PathingFlags.Ground) || !InsideArena(candidate)) break;
                reachable = candidate;
            }

            stand = reachable;
        }

        if (FlatDistance(stand, origin) < 0.5f)
        {
            _api.SendMessageToPlayer(state.Slot, $"{AbilityNameOf(abilityId)}: there is no ground to walk to.");
            return;
        }

        _api.IssueMoveOrder(state.Hero, stand);
        _pendingCasts.Add(new PendingCast
        {
            Slot = state.Slot,
            SpellId = spellId,
            AbilityId = abilityId,
            Target = target,
            Range = range,
            ExpiresAt = _matchSeconds + PendingCastTimeoutSeconds
        });

        _api.SendMessageToPlayer(state.Slot, $"{AbilityNameOf(abilityId)}: moving into range.");
        _api.CreateFloatingText("Moving into range", state.Hero.Position + new Vector3(0f, 2.6f, 0f), CastColor, 1f);
    }

    private void TickPendingCasts()
    {
        for (int index = _pendingCasts.Count - 1; index >= 0; index--)
        {
            PendingCast pending = _pendingCasts[index];
            WarlockPlayerState? state = StateOf(pending.Slot);

            if (state == null || state.Eliminated || _phase != WarlockPhase.Combat)
            {
                _pendingCasts.RemoveAt(index);
                continue;
            }

            if (!state.Hero.IsValid || state.Hero.IsDead || _matchSeconds >= pending.ExpiresAt)
            {
                _pendingCasts.RemoveAt(index);
                RefundPendingMana(pending, true);
                continue;
            }

            if (FlatDistance(state.Hero.Position, pending.Target) > pending.Range) continue;

            _pendingCasts.RemoveAt(index);
            CastFor(state, pending.SpellId, pending.AbilityId, pending.Target);
        }
    }

    private void CancelPendingCast(int slot, bool refund)
    {
        for (int index = _pendingCasts.Count - 1; index >= 0; index--)
        {
            if (_pendingCasts[index].Slot != slot) continue;

            PendingCast pending = _pendingCasts[index];
            _pendingCasts.RemoveAt(index);
            if (refund) RefundPendingMana(pending, false);
        }
    }

    private void RefundPendingMana(PendingCast pending, bool announce)
    {
        WarlockPlayerState? state = StateOf(pending.Slot);
        if (state == null || !state.Hero.IsValid || state.Hero.IsDead) return;

        float cost = ManaCostOfAbility(state, pending.SpellId);
        if (cost <= 0f) return;

        _api.SetUnitMana(state.Hero, MathF.Min(state.Hero.MaxMana, state.Hero.Mana + cost));
        if (announce)
            _api.SendMessageToPlayer(pending.Slot, $"{AbilityNameOf(pending.AbilityId)}: the target stayed out of reach.");
    }
}
