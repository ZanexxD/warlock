namespace Realm.Maps;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Realm.Ecs;
using Realm.MapAPI;

public enum WarlockPhase
{
    Forge,
    Combat,
    Resolution,
    Finished
}

public sealed class WallState
{
    public float MinX;
    public float MinZ;
    public float MaxX;
    public float MaxZ;
    public float ExpiresAt;
    public int Slot;
    public Vector3[] Samples = Array.Empty<Vector3>();
}

public sealed class PendingEffect
{
    public float At;
    public Action Action = static () => { };
}

public sealed class WarlockPlayerState
{
    public int Slot;
    public UnitId Hero = UnitId.Invalid;
    public Vector3 Forge;
    public int Gold;
    public int Crowns;
    public bool Ready;
    public bool Eliminated;
    public float Heat;
    public float AppliedMaxHealth;
    public float DamageDealt;
    public int Kills;
    public Vector3 LastSafe;
    public readonly int[] AbilityChoice = { -1, -1, -1, -1 };
    public readonly int[] AbilityLevel = { 1, 1, 1, 1 };
    public readonly int[] AbilitySpent = new int[4];
    public int PassiveChoice = -1;
    public int PassiveSpent;
    public readonly bool[] Items = new bool[8];
    public readonly int[] ItemSpent = new int[8];
    public float AnchorUntil;
    public Vector3 AnchorPosition;
    public bool AnchorActive;
    public bool PhoenixUsed;
    public bool LastEmberUsed;
    public float VeilUntil;
    public float ColossusUntil;
    public float ShieldUntil;
    public float ShieldAmount;
    public float ShieldReflect;
    public float StunUntil;
    public float BeaconUntil;
    public Vector3 Beacon;
    public bool BeaconActive;
    public float SlowUntil;
    public float SlowPercent;
    public float RootUntil;
    public int ItemCount
    {
        get
        {
            int count = 0;
            for (int i = 0; i < Items.Length; i++)
                if (Items[i]) count++;
            return count;
        }
    }
}

public partial class MapScript : IWasmModule
{
    private const int FirstPlayerSlot = 1;
    private const int LastPlayerSlot = 12;
    private const int RoundsToPlay = 5;
    private const int CrownsToWin = 3;
    private const float ForgeSecondsFirst = 40f;
    private const float ForgeSeconds = 25f;
    private const float CombatSeconds = 90f;
    private const float ResolutionSeconds = 4f;
    private const float SuddenDeathStart = 70f;
    private const float SuddenDeathInterval = 8f;
    private const float VentInterval = 14f;
    private const float StartingGold = 300f;
    private const float RoundGold = 220f;
    private const float KillGold = 60f;
    private const float CrownGold = 40f;
    private const float HeatDecayPerSecond = 6f;
    private const int MaxWallsPerPlayer = 3;
    private const int MaxWallsGlobal = 12;
    private const float ForgeCameraRadius = 24f;
    private const string ScoresBoardId = "warlock_scores";

    private static readonly Vector3 White = Vector3.One;

    private IGameAPI _api = null!;
    private WarlockPhase _phase = WarlockPhase.Forge;
    private int _round;
    private float _matchSeconds;
    private float _forgeClock;
    private float _combatClock;
    private float _resolutionClock;
    private float _nextVentAt;
    private float _nextSuddenDeathAt;
    private bool _suddenDeath;
    private bool _finished;
    private int _bannerHandle = -1;
    private float _hudClock;
    private float _statsClock;
    private float _botClock;

    private readonly Dictionary<int, WarlockPlayerState> _playerStates = new();
    private readonly Dictionary<int, int> _heroSlots = new();
    private readonly List<WallState> _walls = new();
    private readonly List<PendingEffect> _pending = new();

    private WarlockPlayerState? StateOf(int slot) =>
        _playerStates.TryGetValue(slot, out WarlockPlayerState? state) ? state : null;

    private WarlockPlayerState? StateOfUnit(int unitId) =>
        _heroSlots.TryGetValue(unitId, out int slot) ? StateOf(slot) : null;

    public void Initialize(IGameAPI gameApi)
    {
        _api = gameApi;
        _api.DisableShroud();

        InitializeTerrain();
        RegisterAbilities();
        InitializePlayers();
        ConfigureHud();

        _api.OnUnitDied += HandleUnitDied;
        _api.OnUnitDamaged += HandleUnitDamaged;
        _api.OnSpellCast += HandleSpellCast;
        _api.OnPlayerChatMessage += HandleChatMessage;
        _api.OnPlayerLeft += HandlePlayerLeft;

        StartForge(1);

        _api.BroadcastMessage("Warlock: five rounds, three crowns. Spend gold in the forge, then knock your rivals into the lava.");
    }

    public void Update(IGameAPI api, float delta)
    {
        _api = api;
        _matchSeconds += delta;
        ProcessPending();
        ProcessWalls();
        ProcessUnfreeze();

        if (_phase == WarlockPhase.Forge)
        {
            _forgeClock -= delta;
            TickBots(delta);
            if (_forgeClock <= 0f || AllReady())
                StartCombat();
        }
        else if (_phase == WarlockPhase.Combat)
        {
            _combatClock += delta;
            TickCombat(delta);
        }
        else if (_phase == WarlockPhase.Resolution)
        {
            _resolutionClock -= delta;
            if (_resolutionClock <= 0f)
                AdvanceRound();
        }

        TickState(delta);
    }

    private bool AllReady()
    {
        bool any = false;
        foreach (WarlockPlayerState state in _playerStates.Values)
        {
            if (state.Eliminated) continue;
            any = true;
            if (!state.Ready) return false;
        }
        return any;
    }

    private void InitializePlayers()
    {
        foreach (int slot in _api.GetActivePlayerIndices())
        {
            if (slot < FirstPlayerSlot || slot > LastPlayerSlot) continue;

            WarlockPlayerState state = new()
            {
                Slot = slot,
                Forge = _forgeCenters[slot]
            };
            _playerStates[slot] = state;
            _api.SetPlayerGold(slot, 0f);
            _api.SetPlayerWood(slot, 0f);
            _api.SetPlayerStone(slot, 0f);
            _api.SetPlayerMaxPopulation(slot, 1);
            _api.SetPlayerTeam(slot, slot);
            SpawnHero(state);
        }
    }

    private void SpawnHero(WarlockPlayerState state)
    {
        if (!SpawnHeroAt(state, state.Forge).IsValid)
            Fail($"Warlock: could not spawn the hero for slot {state.Slot} at its forge.");
    }

    private UnitId SpawnHeroAt(WarlockPlayerState state, Vector3 position)
    {
        UnitId hero = _api.GetPlayer(state.Slot).SpawnUnit(UnitIds.ArcaneScholar, position, false, true);
        if (!hero.IsValid) return UnitId.Invalid;

        state.Hero = hero;
        state.AppliedMaxHealth = 0f;
        state.LastSafe = position;
        _heroSlots[hero.UniqueId] = state.Slot;

        _api.SetUnitName(hero, $"{_api.GetPlayerName(state.Slot)} the Warlock");
        _api.SetUnitInvulnerable(hero, false);
        _api.EnableUnitAutoCombat(hero, true);
        _api.SetUnitBarVisibility(true, true, true);
        _api.SetUnitFacing(hero, _arenaCenter);
        ApplyAbilityLoadout(state);
        ApplyHeroStats(state.Slot, true);
        _api.SetUnitMana(hero, hero.MaxMana);
        return hero;
    }

    private void RespawnHero(WarlockPlayerState state)
    {
        if (state.Hero.IsValid && !state.Hero.IsDead)
        {
            _api.TeleportUnit(state.Hero, state.Forge);
            _api.SetUnitHealth(state.Hero, state.Hero.MaxHealth);
            _api.SetUnitMana(state.Hero, state.Hero.MaxMana);
            return;
        }

        SpawnHero(state);
    }

    private void StartForge(int round)
    {
        _round = round;
        _phase = WarlockPhase.Forge;
        _forgeClock = round == 1 ? ForgeSecondsFirst : ForgeSeconds;
        _combatClock = 0f;
        _suddenDeath = false;
        _nextSuddenDeathAt = 0f;

        foreach (WarlockPlayerState state in _playerStates.Values)
        {
            state.Ready = false;
            state.Eliminated = false;
            state.Heat = 0f;
            state.DamageDealt = 0f;
            state.AnchorActive = false;
            state.BeaconActive = false;
            state.VeilUntil = 0f;
            state.ColossusUntil = 0f;
            state.ShieldUntil = 0f;
            state.ShieldAmount = 0f;
            state.ShieldReflect = 0f;
            state.StunUntil = 0f;
            state.SlowUntil = 0f;
            state.SlowPercent = 0f;
            state.RootUntil = 0f;
            state.PhoenixUsed = false;
            state.LastEmberUsed = false;
            state.Gold += (int)(round == 1 ? StartingGold : RoundGold + state.Crowns * CrownGold);
            _api.SetPlayerGold(state.Slot, state.Gold);

            RespawnHero(state);
            state.LastSafe = state.Forge;
            _api.SetUnitInvulnerable(state.Hero, false);
            _api.SetUnitCommandsFrozen(state.Hero, false);
            ApplyHeroStats(state.Slot, true);
            ApplyAbilityLoadout(state);

            _api.SetPlayerCameraBounds(
                state.Slot,
                state.Forge.X - ForgeCameraRadius,
                state.Forge.Z - ForgeCameraRadius,
                state.Forge.X + ForgeCameraRadius,
                state.Forge.Z + ForgeCameraRadius);
            _api.PanPlayerCameraTo(state.Slot, state.Forge, 0f);
            _api.SetPlayerHudElementVisible(state.Slot, HudElement.Leaderboard, true);
            _api.SendMessageToPlayer(state.Slot, $"Forge {round}/{RoundsToPlay}: -buy q1..q5, w1..w5, e1..e5, r1..r5, p1..p5, -up q, -item 1..8, -sell q, -ready.");
        }

        Broadcast($"Forge {round}/{RoundsToPlay}: buy your kit, then -ready.");
        RefreshHud(true);
    }

    private void StartCombat()
    {
        if (_phase != WarlockPhase.Forge) return;

        _phase = WarlockPhase.Combat;
        _combatClock = 0f;
        _nextVentAt = 8f;
        _nextSuddenDeathAt = SuddenDeathStart;
        _suddenDeath = false;

        List<WarlockPlayerState> participants = _playerStates.Values
            .Where(state => !state.Eliminated)
            .OrderBy(state => state.Slot)
            .ToList();

        for (int index = 0; index < participants.Count; index++)
        {
            WarlockPlayerState state = participants[index];
            if (!state.Hero.IsValid || state.Hero.IsDead) RespawnHero(state);

            Vector3 position = FindArenaSpawn(index, participants.Count);
            _api.TeleportUnit(state.Hero, position);
            _api.SetUnitHealth(state.Hero, state.Hero.MaxHealth);
            _api.SetUnitMana(state.Hero, state.Hero.MaxMana);
            _api.SetUnitInvulnerable(state.Hero, false);
            _api.SetUnitCommandsFrozen(state.Hero, false);
            _api.SetUnitFacing(state.Hero, _arenaCenter);
            _api.SetPlayerCameraBounds(state.Slot, _arenaCoordinate);
            _api.PanPlayerCameraTo(state.Slot, _arenaCenter, 0f);
            state.LastSafe = position;
            ApplyHeroStats(state.Slot, true);
            ApplyAbilityLoadout(state);
            _api.SendMessageToPlayer(state.Slot, "Fight. The lava is the only line that matters.");
        }

        Broadcast($"Round {_round}: combat. Sudden death at {SuddenDeathStart:0}s.");
        RefreshHud(true);
    }

    private void TickCombat(float delta)
    {
        foreach (WarlockPlayerState state in _playerStates.Values)
        {
            if (state.Eliminated) continue;
            if (!state.Hero.IsValid || state.Hero.IsDead) continue;

            state.Heat = MathF.Max(0f, state.Heat - HeatDecayPerSecond * delta);

            if (IsOverLava(state.Hero.Position) || !InsideArena(state.Hero.Position))
            {
                HandleRingOut(state);
                continue;
            }
        }

        TickBotCombat(delta);

        if (_matchSeconds >= _nextVentAt)
        {
            _nextVentAt = _matchSeconds + VentInterval;
            EruptVent();
        }

        if (!_suddenDeath && _combatClock >= SuddenDeathStart)
        {
            _suddenDeath = true;
            _nextSuddenDeathAt = _combatClock;
            Broadcast("Sudden death: the arena burns anyone still standing.");
        }

        if (_suddenDeath && _combatClock >= _nextSuddenDeathAt)
        {
            _nextSuddenDeathAt = _combatClock + SuddenDeathInterval;
            ApplySuddenDeath();
        }

        List<WarlockPlayerState> alive = _playerStates.Values
            .Where(state => !state.Eliminated)
            .ToList();

        if (alive.Count <= 1 || _combatClock >= CombatSeconds)
            EndRound(alive);
    }

    private float _lastSafeUpdate;

    private void EndRound(List<WarlockPlayerState> alive)
    {
        if (_phase != WarlockPhase.Combat) return;

        _phase = WarlockPhase.Resolution;
        _resolutionClock = ResolutionSeconds;
        RestoreAllWalls();

        WarlockPlayerState? winner = null;
        if (alive.Count == 1)
            winner = alive[0];
        else if (alive.Count > 1)
            winner = alive.OrderByDescending(state => state.DamageDealt).FirstOrDefault();

        if (winner != null)
        {
            winner.Crowns++;
            Broadcast($"Round {_round}: {_api.GetPlayerName(winner.Slot)} takes the crown ({winner.Crowns}/{CrownsToWin}).");
            _api.SetUnitOverheadBadge(winner.Hero, winner.Crowns, new Vector3(1f, 0.85f, 0.2f));
        }
        else
        {
            Broadcast($"Round {_round}: no one survives. No crown.");
        }

        if (winner != null && winner.Crowns >= CrownsToWin)
        {
            FinishMatch(winner);
            return;
        }

        if (_round >= RoundsToPlay)
        {
            WarlockPlayerState? champion = _playerStates.Values
                .OrderByDescending(state => state.Crowns)
                .ThenByDescending(state => state.DamageDealt)
                .FirstOrDefault();
            FinishMatch(champion);
        }

        RefreshHud(true);
    }

    private void AdvanceRound()
    {
        if (_finished) return;
        StartForge(_round + 1);
    }

    private void FinishMatch(WarlockPlayerState? winner)
    {
        _finished = true;
        _phase = WarlockPhase.Finished;
        RestoreAllWalls();
        ClearPending();

        if (winner != null)
        {
            foreach (WarlockPlayerState state in _playerStates.Values)
            {
                if (state.Slot == winner.Slot)
                    _api.TriggerPlayerVictory(state.Slot);
                else
                    _api.TriggerPlayerDefeat(state.Slot, "Another warlock claimed the arena.");
            }

            Broadcast($"{_api.GetPlayerName(winner.Slot)} wins Warlock with {winner.Crowns} crown(s).");
        }

        RefreshHud(true);
    }

    private void HandleRingOut(WarlockPlayerState state)
    {
        if (state.AnchorActive && _matchSeconds <= state.AnchorUntil)
        {
            state.AnchorActive = false;
            _api.TeleportUnit(state.Hero, state.AnchorPosition);
            _api.HealUnit(state.Hero, state.Hero.MaxHealth * 0.1f);
            _api.ShowFeedbackText("Grave Anchor", state.AnchorPosition);
            _api.SendMessageToPlayer(state.Slot, "Grave Anchor pulls you back from the lava.");
            return;
        }

        if (state.Items[ItemPhoenixEmber] && !state.PhoenixUsed)
        {
            state.PhoenixUsed = true;
            _api.TeleportUnit(state.Hero, state.LastSafe);
            _api.SetUnitHealth(state.Hero, state.Hero.MaxHealth * 0.3f);
            _api.SetUnitInvulnerable(state.Hero, false);
            _api.ShowFeedbackText("Phoenix Ember", state.LastSafe);
            _api.SendMessageToPlayer(state.Slot, "Phoenix Ember returns you to safe ground.");
            return;
        }

        Eliminate(state, "fell into the lava");
    }

    private void ApplySuddenDeath()
    {
        foreach (WarlockPlayerState state in _playerStates.Values)
        {
            if (state.Eliminated) continue;
            if (!state.Hero.IsValid || state.Hero.IsDead) continue;

            state.Heat = MathF.Min(200f, state.Heat + 18f);
            _api.DealTypedDamage(state.Hero, state.Hero, state.Hero.MaxHealth * 0.08f, "fire");
            _api.ShowFeedbackText("Sudden death", state.Hero.Position);
        }
    }

    private void EruptVent()
    {
        if (_ventPositions.Count == 0) return;

        Vector3 vent = _ventPositions[_api.RandomInt(0, _ventPositions.Count - 1)];
        _api.SpawnVisualEffect("energy_explosion.rtex", vent, 3f);

        foreach (WarlockPlayerState state in _playerStates.Values)
        {
            if (state.Eliminated || !state.Hero.IsValid || state.Hero.IsDead) continue;
            if (Vector3.Distance(state.Hero.Position, vent) > 6f) continue;

            state.Heat = MathF.Min(200f, state.Heat + 20f);
            ApplyKnockback(state.Hero, vent, 8f, 1);
            _api.SendMessageToPlayer(state.Slot, "A vent erupts under you.");
        }

        Broadcast("A vent erupts.");
    }

    private void TickState(float delta)
    {
        _statsClock += delta;
        if (_statsClock < 0.25f) return;
        float step = _statsClock;
        _statsClock = 0f;

        _lastSafeUpdate += step;
        bool refreshSafe = _lastSafeUpdate >= 0.5f;
        if (refreshSafe) _lastSafeUpdate = 0f;

        foreach (WarlockPlayerState state in _playerStates.Values)
        {
            if (state.Eliminated || !state.Hero.IsValid || state.Hero.IsDead) continue;

            if (state.SlowUntil <= _matchSeconds) state.SlowPercent = 0f;
            if (state.StunUntil <= _matchSeconds) { }
            if (state.RootUntil > 0f && _matchSeconds >= state.RootUntil)
            {
                state.RootUntil = 0f;
                _api.SetUnitCommandsFrozen(state.Hero, false);
            }

            if (state.BeaconActive && _matchSeconds >= state.BeaconUntil)
                state.BeaconActive = false;

            if (state.ShieldAmount > 0f && _matchSeconds >= state.ShieldUntil)
            {
                state.ShieldAmount = 0f;
                state.ShieldReflect = 0f;
            }

            if (refreshSafe && _phase == WarlockPhase.Combat && !IsOverLava(state.Hero.Position) && InsideArena(state.Hero.Position))
                state.LastSafe = state.Hero.Position;

            ApplyHeroStats(state.Slot, false);
        }

        if (_phase == WarlockPhase.Combat)
            TickPassives(step);

        RefreshHud(false);
    }

    private void TickPassives(float delta)
    {
        _passiveClock += delta;
        if (_passiveClock < 1f) return;
        _passiveClock = 0f;

        foreach (WarlockPlayerState state in _playerStates.Values)
        {
            if (state.Eliminated || state.PassiveChoice != PassiveCinderAura) continue;
            if (!state.Hero.IsValid || state.Hero.IsDead) continue;

            foreach (UnitId enemy in EnemiesInRadius(state.Hero.Position, 6f, state.Slot))
                _api.DealTypedDamage(state.Hero, enemy, 6f, "fire");
        }
    }

    private float _passiveClock;

    private bool _reflecting;

    private void HandleUnitDamaged(UnitId victimUnit, UnitId attackerUnit, float amount)
    {
        WarlockPlayerState? victim = StateOfUnit(victimUnit.UniqueId);
        WarlockPlayerState? attacker = StateOfUnit(attackerUnit.UniqueId);

        if (victim != null && attacker != null && attacker.Slot != victim.Slot)
        {
            attacker.DamageDealt += amount;
            victim.Heat = MathF.Min(200f, victim.Heat + amount * 0.35f);

            if (!_reflecting && victim.ShieldAmount > 0f && _matchSeconds <= victim.ShieldUntil && victim.ShieldReflect > 0f)
            {
                _reflecting = true;
                _api.DealTypedDamage(victim.Hero, attacker.Hero, victim.ShieldReflect, "fire");
                _reflecting = false;
            }
        }
    }

    private void HandleUnitDied(UnitId deadUnit, UnitId killerUnit)
    {
        int deadUnitId = deadUnit.UniqueId;
        WarlockPlayerState? victim = StateOfUnit(deadUnitId);
        if (victim == null || victim.Eliminated) return;

        WarlockPlayerState? killer = StateOfUnit(killerUnit.UniqueId);
        if (killer != null && killer.Slot != victim.Slot)
        {
            killer.Kills++;
            killer.Gold += (int)KillGold;
            _api.SetPlayerGold(killer.Slot, killer.Gold);
            _api.SendMessageToPlayer(killer.Slot, $"Kill: {_api.GetPlayerName(victim.Slot)} is out. +{KillGold:0} gold.");
        }

        if (_phase == WarlockPhase.Combat && victim.PassiveChoice == PassiveLastEmber && !victim.LastEmberUsed)
        {
            victim.LastEmberUsed = true;
            _heroSlots.Remove(deadUnitId);
            if (!SpawnHeroAt(victim, victim.LastSafe).IsValid)
            {
                Eliminate(victim, "was knocked out");
                return;
            }

            _api.SetUnitHealth(victim.Hero, MathF.Max(1f, victim.Hero.MaxHealth * 0.15f));
            _api.SetUnitInvulnerable(victim.Hero, true);
            _heroesToUnfreeze.Add((victim.Slot, _matchSeconds + 2f));
            _api.ShowFeedbackText("Last Ember", victim.LastSafe);
            _api.SendMessageToPlayer(victim.Slot, "Last Ember keeps you alive once this round.");
            return;
        }

        Eliminate(victim, "was knocked out");
    }

    private readonly List<(int Slot, float Until)> _heroesToUnfreeze = new();

    private void ProcessUnfreeze()
    {
        for (int i = _heroesToUnfreeze.Count - 1; i >= 0; i--)
        {
            (int slot, float until) = _heroesToUnfreeze[i];
            if (_matchSeconds < until) continue;
            _heroesToUnfreeze.RemoveAt(i);

            WarlockPlayerState? state = StateOf(slot);
            if (state == null || !state.Hero.IsValid || state.Hero.IsDead) continue;
            _api.SetUnitInvulnerable(state.Hero, false);
        }
    }

    private void Eliminate(WarlockPlayerState state, string reason)
    {
        if (state.Eliminated) return;

        state.Eliminated = true;
        state.AnchorActive = false;
        state.BeaconActive = false;

        if (state.Hero.IsValid && !state.Hero.IsDead)
            _api.DestroyUnit(state.Hero, false, false);

        Broadcast($"{_api.GetPlayerName(state.Slot)} {reason}.");
        RefreshHud(true);
    }

    private void HandlePlayerLeft(int playerIndex)
    {
        if (!_playerStates.TryGetValue(playerIndex, out WarlockPlayerState? state)) return;

        if (state.Hero.IsValid && !state.Hero.IsDead)
            _api.DestroyUnit(state.Hero, false, false);

        _playerStates.Remove(playerIndex);
        _heroSlots.Remove(state.Hero.UniqueId);
        Broadcast($"{_api.GetPlayerName(playerIndex)} left the arena.");
    }

    private void HandleChatMessage(string message, int slot)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        if (!_playerStates.TryGetValue(slot, out WarlockPlayerState? state)) return;

        string text = message.Trim();
        if (text.Length == 0) return;

        if (text.Equals("-ready", StringComparison.OrdinalIgnoreCase))
        {
            state.Ready = true;
            _api.SendMessageToPlayer(slot, "Ready.");
            return;
        }

        if (text.Equals("-help", StringComparison.OrdinalIgnoreCase))
        {
            _api.SendMessageToPlayer(slot, "Commands: -buy q1..q5 / w1..w5 / e1..e5 / r1..r5 / p1..p5, -up q|w|e|r, -item 1..8, -sell q|w|e|r|p, -ready.");
            return;
        }

        string[] parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string command = parts[0].ToLowerInvariant();

        if ((command == "-buy" || command == "-item" || command == "-up" || command == "-sell") && parts.Length < 2)
        {
            _api.SendMessageToPlayer(slot, "Usage: " + command + " <choice>.");
            return;
        }

        string argument = parts.Length > 1 ? parts[1].ToLowerInvariant() : string.Empty;
        string target = command == "-buy" || command == "-item" ? argument : (parts.Length > 1 ? command.TrimStart('-') : string.Empty);

        switch (command)
        {
            case "-buy":
                HandleBuyCommand(state, argument);
                break;
            case "-up":
                HandleUpgradeCommand(state, argument);
                break;
            case "-item":
                HandleItemCommand(state, argument);
                break;
            case "-sell":
                HandleSellCommand(state, argument);
                break;
            default:
                if (command.Length == 2 && "qwer".Contains(command[0]) && char.IsDigit(command[1]))
                    HandleBuyCommand(state, command);
                else if (command.Length == 2 && command[0] == 'p' && char.IsDigit(command[1]))
                    HandleBuyCommand(state, command);
                else if (command is "-q" or "-w" or "-e" or "-r" or "-p")
                    HandleUpgradeCommand(state, command.TrimStart('-'));
                break;
        }
    }

    private void ProcessPending()
    {
        for (int i = _pending.Count - 1; i >= 0; i--)
        {
            if (_matchSeconds < _pending[i].At) continue;
            Action action = _pending[i].Action;
            _pending.RemoveAt(i);
            action();
        }
    }

    private void ClearPending() => _pending.Clear();

    private void ProcessWalls()
    {
        for (int i = _walls.Count - 1; i >= 0; i--)
        {
            WallState wall = _walls[i];
            if (_matchSeconds < wall.ExpiresAt) continue;

            _api.SetRegionPathing(wall.MinX, wall.MinZ, wall.MaxX, wall.MaxZ, PathingFlags.Ground, false);
            _walls.RemoveAt(i);

            foreach (Vector3 sample in wall.Samples)
            {
                if (_api.IsPointPassable(sample.X, sample.Z, PathingFlags.Ground)) continue;
                _api.BroadcastMessage($"Warlock: wall restore at ({sample.X:0.#}, {sample.Z:0.#}) did not reopen the ground.");
                throw new InvalidOperationException("Warlock wall restoration failed to reopen passable ground.");
            }
        }
    }

    private void RestoreAllWalls()
    {
        foreach (WallState wall in _walls)
            _api.SetRegionPathing(wall.MinX, wall.MinZ, wall.MaxX, wall.MaxZ, PathingFlags.Ground, false);

        _walls.Clear();
    }

    private void Broadcast(string message) => _api.BroadcastMessage(message);

    private void Fail(string message)
    {
        _api.BroadcastMessage(message);
        throw new InvalidOperationException(message);
    }
}
