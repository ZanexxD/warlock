namespace Realm.Maps;

using System;
using System.Collections.Generic;
using System.Numerics;
using Realm.Ecs;

public partial class MapScript
{
    private void ConfigureHud()
    {
        _api.SetLeaderboardBoard(ScoresBoardId, "Warlock", true);
        _api.SetLeaderboardVisible("Warlock", true);
        _api.ShowSummaryTable("Warlock - Arena Record", true);
        _api.SetSummaryTableHeaders(new[] { "Player", "Crowns", "Kills", "Damage", "Build" });
        _api.SetUnitBarVisibility(true, true, true);

        _bannerHandle = _api.CreateStaticText(string.Empty, _arenaCenter + new Vector3(0f, 16f, 0f), White, 96);
        _api.SetStaticTextVisible(_bannerHandle, false);

        _api.AddInstructionsSection("Warlock", "Five rounds. Three crowns win the arena.\nThe forge opens for 45 seconds each round: select a pedestal and buy there, or type -buy q1, -buy p3, -item 4, -up q, -sell q, then -ready.\nEvery knockback feeds your heat, and heat makes the next shove longer. Lava ends the round, and the ring starts collapsing after 40 seconds.");
    }

    private void RefreshHud(bool force)
    {
        _hudClock += force ? 10f : 0f;
        if (!force && _hudClock < 1f) return;
        _hudClock = 0f;

        UpdateBanner();
        UpdateLeaderboard();
        UpdateSummaryTable();
    }

    private void UpdateBanner()
    {
        if (_bannerHandle < 0) return;

        string text = _phase switch
        {
            WarlockPhase.Forge => $"FORGE {_round}/{RoundsToPlay} - {MathF.Max(0f, _forgeClock):0}",
            WarlockPhase.Combat => _suddenDeath
                ? $"SUDDEN DEATH - {MathF.Max(0f, CombatSeconds - _combatClock):0}"
                : $"ROUND {_round} - {MathF.Max(0f, CombatSeconds - _combatClock):0}",
            WarlockPhase.Resolution => $"ROUND {_round} OVER - {MathF.Max(0f, _resolutionClock):0}",
            _ => "WARLOCK"
        };

        _api.SetStaticText(_bannerHandle, text);
        _api.SetStaticTextVisible(_bannerHandle, _phase != WarlockPhase.Finished);
    }

    private void UpdateLeaderboard()
    {
        _api.ClearLeaderboardBoard(ScoresBoardId);

        List<WarlockPlayerState> states = new(_playerStates.Values);
        states.Sort((left, right) =>
        {
            int crownCompare = right.Crowns.CompareTo(left.Crowns);
            return crownCompare != 0 ? crownCompare : right.DamageDealt.CompareTo(left.DamageDealt);
        });

        foreach (WarlockPlayerState state in states)
        {
            string name = _api.GetPlayerName(state.Slot);
            _api.SetLeaderboardBoardGroup(ScoresBoardId, state.Slot, name);
            _api.AddLeaderboardBoardRow(ScoresBoardId, state.Slot, name, "Crowns", state.Crowns.ToString());
            _api.AddLeaderboardBoardRow(ScoresBoardId, state.Slot, name, "Heat", $"{state.Heat:0}");
            _api.AddLeaderboardBoardRow(ScoresBoardId, state.Slot, name, "Gold", ((int)GoldOf(state)).ToString());
            _api.AddLeaderboardBoardRow(ScoresBoardId, state.Slot, name, "Build", DescribeBuild(state));
        }
    }

    private static string DescribeBuild(WarlockPlayerState state)
    {
        string build = string.Empty;
        for (int slot = 0; slot < 4; slot++)
        {
            build += (char)('Q' + slot);
            build += state.AbilityChoice[slot] < 0 ? "- " : $"{state.AbilityChoice[slot] + 1}/{state.AbilityLevel[slot]} ";
        }

        if (state.PassiveChoice >= 0)
            build += $"P{state.PassiveChoice + 1}";
        else
            build += "P-";

        return build.Trim();
    }

    private void UpdateSummaryTable()
    {
        foreach (WarlockPlayerState state in _playerStates.Values)
        {
            _api.SetSummaryTableRow(
                _api.FormatColoredPlayerName(state.Slot),
                new[]
                {
                    state.Crowns.ToString(),
                    state.Kills.ToString(),
                    $"{state.DamageDealt:0}",
                    DescribeBuild(state)
                });
        }
    }
}
