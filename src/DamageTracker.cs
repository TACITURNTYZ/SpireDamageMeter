using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Runs;

namespace SpireDamageMeter;

/// <summary>
/// Central state manager for combat and run damage tracking.
/// Thread-safe via a lightweight lock; pushes immutable snapshots to the UI overlay.
/// </summary>
internal sealed class DamageTracker
{
    public static DamageTracker Instance { get; } = new();

    private readonly object _sync = new();
    private readonly Dictionary<ulong, PlayerDamageEntry> _players = new();
    private readonly HashSet<ulong> _activeTurnNetIds = new();
    private readonly Dictionary<ulong, int> _combatHitVersions = new();
    private readonly Dictionary<ulong, int> _runHitVersions = new();

    // Per-target status stack attribution (Creature -> (PlayerNetId -> weighted stacks))
    private readonly Dictionary<Creature, Dictionary<ulong, decimal>> _poisonStacks = new();
    private readonly Dictionary<Creature, Dictionary<ulong, decimal>> _doomStacks = new();

    private bool _isRunActive;
    private bool _isInCombat;
    private bool _hasSeenCombatOrDamage;
    private bool _hasSnapshotData;
    private int _dirtyCounter;

    public event Action<MeterSnapshot>? SnapshotChanged;

    public void OnRunStarted(RunState? runState)
    {
        MeterSnapshot snap;
        lock (_sync)
        {
            _players.Clear();
            _activeTurnNetIds.Clear();
            _combatHitVersions.Clear();
            _runHitVersions.Clear();
            _poisonStacks.Clear();
            _doomStacks.Clear();

            _isRunActive = true;
            _isInCombat = false;
            _hasSeenCombatOrDamage = false;
            _hasSnapshotData = true;

            if (runState != null)
                EnsurePlayersLocked(runState.Players, runState);

            snap = BuildSnapshotLocked();
        }
        Notify(snap);
    }

    public void OnCombatStarted(CombatState? combatState)
    {
        MeterSnapshot snap;
        lock (_sync)
        {
            _isInCombat = true;
            _isRunActive = true;
            _hasSeenCombatOrDamage = true;
            _hasSnapshotData = true;
            _poisonStacks.Clear();
            _doomStacks.Clear();
            _combatHitVersions.Clear();
            _activeTurnNetIds.Clear();

            if (combatState != null)
            {
                EnsurePlayersLocked(combatState.Players, combatState.RunState);
            }

            // Reset ONLY current-combat buckets; run totals keep accumulating.
            foreach (var entry in _players.Values)
            {
                entry.Combat.Reset();
            }

            snap = BuildSnapshotLocked();
        }
        Notify(snap);
    }

    public void OnCombatEnded()
    {
        MeterSnapshot snap;
        string summary = string.Empty;
        bool shouldLog;
        lock (_sync)
        {
            shouldLog = _isInCombat;
            _isInCombat = false;
            _activeTurnNetIds.Clear();
            _poisonStacks.Clear();
            _doomStacks.Clear();
            // Intentionally RETAIN Combat damage values until the next combat starts!
            snap = BuildSnapshotLocked();
            if (shouldLog)
            {
                summary = string.Join(" | ", _players.Values
                    .OrderBy(p => p.SlotIndex)
                    .Select(p => $"P{p.SlotIndex + 1}({p.CharacterId}) Combat={p.Combat.Total}[D:{p.Combat.Direct}/Ps:{p.Combat.Poison}/Dm:{p.Combat.Doom}/Pt:{p.Combat.Pet}/Max:{p.Combat.MaxHit}] Run={p.Run.Total}"));
            }
        }
        if (shouldLog && !string.IsNullOrEmpty(summary))
            Log.Info($"[SpireDamageMeter] CombatEnded — {summary}");
        Notify(snap);
    }

    public void OnTurnStarted(CombatState? combatState)
    {
        if (combatState == null) return;

        MeterSnapshot snap;
        lock (_sync)
        {
            EnsurePlayersLocked(combatState.Players, combatState.RunState);
            _activeTurnNetIds.Clear();
            if (combatState.CurrentSide == CombatSide.Player)
            {
                foreach (var p in combatState.Players)
                {
                    if (p.Creature?.IsAlive == true)
                        _activeTurnNetIds.Add(p.NetId);
                }
            }
            snap = BuildSnapshotLocked();
        }
        Notify(snap);
    }

    public void OnPlayerEndedTurn(Player? player)
    {
        if (player == null) return;
        MeterSnapshot snap;
        lock (_sync)
        {
            _activeTurnNetIds.Remove(player.NetId);
            snap = BuildSnapshotLocked();
        }
        Notify(snap);
    }

    public void OnPlayerUnendedTurn(Player? player)
    {
        if (player == null) return;
        MeterSnapshot snap;
        lock (_sync)
        {
            _activeTurnNetIds.Add(player.NetId);
            snap = BuildSnapshotLocked();
        }
        Notify(snap);
    }

    public void OnSwitchToEnemyTurn()
    {
        MeterSnapshot snap;
        lock (_sync)
        {
            _activeTurnNetIds.Clear();
            snap = BuildSnapshotLocked();
        }
        Notify(snap);
    }

    public void OnRunEnded()
    {
        MeterSnapshot snap;
        lock (_sync)
        {
            _isRunActive = false;
            _isInCombat = false;
            _activeTurnNetIds.Clear();
            _poisonStacks.Clear();
            _doomStacks.Clear();
            // Keep final snapshot visible and unlock the manual Clear button.
            snap = BuildSnapshotLocked();
        }
        Notify(snap);
    }

    public void ManualClear()
    {
        MeterSnapshot snap;
        lock (_sync)
        {
            // Double-guard: manual clear is strictly disallowed while a run is active.
            if (_isRunActive)
                return;

            _players.Clear();
            _activeTurnNetIds.Clear();
            _combatHitVersions.Clear();
            _runHitVersions.Clear();
            _poisonStacks.Clear();
            _doomStacks.Clear();
            _hasSeenCombatOrDamage = false;
            _hasSnapshotData = false;
            snap = BuildSnapshotLocked();
        }
        Notify(snap);
    }

    public void RefreshPlayersFromState(ICombatState? combatState, IRunState? runState)
    {
        MeterSnapshot? snap = null;
        lock (_sync)
        {
            if (combatState != null)
            {
                EnsurePlayersLocked(combatState.Players, combatState.RunState);
                snap = BuildSnapshotLocked();
            }
            else if (runState != null)
            {
                EnsurePlayersLocked(runState.Players, runState);
                snap = BuildSnapshotLocked();
            }
        }
        if (snap != null) Notify(snap);
    }

    public void RecordPowerChanged(Creature? target, bool isPoison, bool isDoom, decimal delta, Player? applierPlayer, ICombatState? combatState)
    {
        if (target == null || (!isPoison && !isDoom) || target.Side != CombatSide.Enemy)
            return;

        if (delta == 0m) return;

        lock (_sync)
        {
            if (combatState != null)
                EnsurePlayersLocked(combatState.Players, combatState.RunState);

            var map = isPoison ? _poisonStacks : _doomStacks;
            if (!map.TryGetValue(target, out var stacks))
            {
                stacks = new Dictionary<ulong, decimal>();
                map[target] = stacks;
            }

            if (delta > 0m)
            {
                ulong? ownerNetId = applierPlayer?.NetId;
                if (!ownerNetId.HasValue)
                {
                    // If applier is unknown, attribute to the single player if solo, or leave existing weights intact.
                    if (_players.Count == 1)
                        ownerNetId = _players.Keys.First();
                }

                if (ownerNetId.HasValue)
                {
                    stacks[ownerNetId.Value] = stacks.GetValueOrDefault(ownerNetId.Value) + delta;
                }
            }
            else
            {
                // Decay / reduction: scale existing weights down proportionally.
                decimal currentTotal = stacks.Values.Sum();
                decimal remaining = Math.Max(0m, currentTotal + delta);
                if (currentTotal <= 0m || remaining <= 0m)
                {
                    stacks.Clear();
                }
                else
                {
                    decimal factor = remaining / currentTotal;
                    var keys = stacks.Keys.ToList();
                    foreach (ulong k in keys)
                    {
                        stacks[k] *= factor;
                        if (stacks[k] < 0.001m) stacks.Remove(k);
                    }
                }
            }
        }
    }

    public void RecordDirectOrPetDamage(
        Player? dealerPlayer,
        int unblockedDamage,
        DamageKind kind,
        ICombatState? combatState)
    {
        if (unblockedDamage <= 0 || dealerPlayer == null) return;

        MeterSnapshot snap;
        lock (_sync)
        {
            if (combatState != null)
                EnsurePlayersLocked(combatState.Players, combatState.RunState);

            EnsureSinglePlayerLocked(dealerPlayer, combatState?.RunState);
            AddDamageLocked(dealerPlayer.NetId, unblockedDamage, kind);
            _hasSeenCombatOrDamage = true;
            _hasSnapshotData = true;
            snap = BuildSnapshotLocked();
        }
        Notify(snap);
    }

    public void RecordStatusDamage(
        Creature? target,
        int unblockedDamage,
        bool isPoison,
        ICombatState? combatState)
    {
        if (target == null || unblockedDamage <= 0) return;

        MeterSnapshot? snap = null;
        lock (_sync)
        {
            if (combatState != null)
                EnsurePlayersLocked(combatState.Players, combatState.RunState);

            var map = isPoison ? _poisonStacks : _doomStacks;
            DamageKind kind = isPoison ? DamageKind.Poison : DamageKind.Doom;

            Dictionary<ulong, decimal>? weights = map.TryGetValue(target, out var w) && w.Count > 0 ? w : null;

            if (weights != null)
            {
                var distributed = DistributeProportionally(unblockedDamage, weights);
                foreach (var (netId, share) in distributed)
                {
                    if (share > 0 && _players.ContainsKey(netId))
                    {
                        AddDamageLocked(netId, share, kind);
                    }
                }
            }
            else if (_players.Count == 1)
            {
                // Solo fallback: single player owns the status damage.
                AddDamageLocked(_players.Keys.First(), unblockedDamage, kind);
            }
            else
            {
                // Unknown multi-player attribution — skip rather than miscredit.
                return;
            }

            _hasSeenCombatOrDamage = true;
            _hasSnapshotData = true;
            snap = BuildSnapshotLocked();
        }

        if (snap != null) Notify(snap);
    }

    public MeterSnapshot GetCurrentSnapshot()
    {
        lock (_sync)
        {
            return BuildSnapshotLocked();
        }
    }

    private void AddDamageLocked(ulong netId, long amount, DamageKind kind)
    {
        if (amount <= 0) return;
        if (!_players.TryGetValue(netId, out var entry)) return;

        entry.Combat.Add(amount, kind);
        entry.Run.Add(amount, kind);
        _combatHitVersions[netId] = _combatHitVersions.GetValueOrDefault(netId) + 1;
        _runHitVersions[netId] = _runHitVersions.GetValueOrDefault(netId) + 1;
        _dirtyCounter++;
    }

    private void EnsureSinglePlayerLocked(Player player, IRunState? runState)
    {
        if (_players.ContainsKey(player.NetId)) return;

        var list = _players.Values.Select(e => (e.CharacterId, (Color?)null)).ToList();
        var (charId, charName, dispName, portrait, rawColor) = ExtractPlayerMeta(player, _players.Count);
        list.Add((charId, rawColor));
        var assigned = ColorHelper.AssignPartyColors(list);

        int slot = TryGetSlotIndex(runState, player, _players.Count);
        _players[player.NetId] = new PlayerDamageEntry
        {
            NetId = player.NetId,
            SlotIndex = slot,
            CharacterId = charId,
            CharacterName = charName,
            DisplayName = dispName,
            Portrait = portrait,
            AccentColor = assigned[^1]
        };
    }

    private void EnsurePlayersLocked(IReadOnlyList<Player>? players, IRunState? runState)
    {
        if (players == null || players.Count == 0) return;

        // Sort deterministically by slot index so duplicate-character fallback colors stay stable.
        var ordered = players
            .Select((p, idx) => (Player: p, Slot: TryGetSlotIndex(runState, p, idx)))
            .OrderBy(x => x.Slot)
            .ToList();

        var colorInputs = new List<(string CharacterId, Color? ModelColor)>(ordered.Count);
        var metas = new List<(string CharId, string CharName, string DispName, Texture2D? Portrait, Color? RawColor)>(ordered.Count);

        foreach (var item in ordered)
        {
            var meta = ExtractPlayerMeta(item.Player, item.Slot);
            metas.Add(meta);
            colorInputs.Add((meta.CharId, meta.RawColor));
        }

        Color[] assignedColors = ColorHelper.AssignPartyColors(colorInputs);

        for (int i = 0; i < ordered.Count; i++)
        {
            Player p = ordered[i].Player;
            int slot = ordered[i].Slot;
            var meta = metas[i];
            Color color = assignedColors[i];

            if (_players.TryGetValue(p.NetId, out var existing))
            {
                existing.SlotIndex = slot;
                existing.CharacterId = meta.CharId;
                existing.CharacterName = meta.CharName;
                existing.DisplayName = meta.DispName;
                if (existing.Portrait == null && meta.Portrait != null)
                    existing.Portrait = meta.Portrait;
                existing.AccentColor = color;
            }
            else
            {
                _players[p.NetId] = new PlayerDamageEntry
                {
                    NetId = p.NetId,
                    SlotIndex = slot,
                    CharacterId = meta.CharId,
                    CharacterName = meta.CharName,
                    DisplayName = meta.DispName,
                    Portrait = meta.Portrait,
                    AccentColor = color
                };
            }
        }
    }

    private static int TryGetSlotIndex(IRunState? runState, Player player, int fallback)
    {
        if (runState is RunState concrete)
        {
            try
            {
                int idx = concrete.GetPlayerSlotIndex(player);
                if (idx >= 0) return idx;
            }
            catch
            {
                // Ignore
            }
        }
        return fallback;
    }

    private static (string CharId, string CharName, string DispName, Texture2D? Portrait, Color? RawColor) ExtractPlayerMeta(Player player, int slot)
    {
        string charId = string.Empty;
        string charName = string.Empty;
        Texture2D? portrait = null;
        Color? rawColor = null;

        try
        {
            CharacterModel? ch = player.Character;
            if (ch != null)
            {
                charId = ch.Id?.Entry ?? ch.GetType().Name;
                try
                {
                    charName = ch.Title?.GetFormattedText() ?? charId;
                }
                catch
                {
                    charName = charId;
                }

                try
                {
                    portrait = ch.IconTexture ?? ch.CharacterSelectIcon;
                }
                catch
                {
                    portrait = null;
                }

                try
                {
                    rawColor = ch.NameColor;
                }
                catch
                {
                    rawColor = null;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"[SpireDamageMeter] Failed to read character metadata: {ex.Message}");
        }

        string displayName = string.Empty;
        try
        {
            string? platName = PlatformUtil.GetPlayerName(PlatformUtil.PrimaryPlatform, player.NetId);
            if (!string.IsNullOrWhiteSpace(platName))
                displayName = platName.Trim();
        }
        catch
        {
            // Offline / singleplayer / fake multiplayer fallback
        }

        if (string.IsNullOrWhiteSpace(displayName))
        {
            displayName = !string.IsNullOrWhiteSpace(charName)
                ? charName
                : Loc.PlayerFallback(slot + 1);
        }

        return (charId, charName, displayName, portrait, rawColor);
    }

    /// <summary>
    /// Largest-remainder proportional integer distribution so shares ALWAYS sum exactly to totalDamage.
    /// </summary>
    private static List<(ulong NetId, long Share)> DistributeProportionally(int totalDamage, Dictionary<ulong, decimal> weights)
    {
        var result = new List<(ulong NetId, long Share)>(weights.Count);
        decimal weightSum = weights.Values.Sum();
        if (weightSum <= 0m) return result;

        var remainders = new List<(ulong NetId, long BaseShare, decimal Remainder)>(weights.Count);
        long allocated = 0;

        foreach (var (netId, w) in weights)
        {
            if (w <= 0m) continue;
            decimal exact = totalDamage * (w / weightSum);
            long baseShare = (long)Math.Floor(exact);
            decimal rem = exact - baseShare;
            allocated += baseShare;
            remainders.Add((netId, baseShare, rem));
        }

        long left = totalDamage - allocated;
        var sorted = remainders
            .OrderByDescending(x => x.Remainder)
            .ThenByDescending(x => weights.GetValueOrDefault(x.NetId))
            .ThenBy(x => x.NetId)
            .ToList();

        for (int i = 0; i < sorted.Count; i++)
        {
            long extra = i < left ? 1 : 0;
            result.Add((sorted[i].NetId, sorted[i].BaseShare + extra));
        }

        return result;
    }

    private MeterSnapshot BuildSnapshotLocked()
    {
        bool show = _hasSnapshotData && _players.Count > 0 && (_hasSeenCombatOrDamage || !_isRunActive);

        if (!show)
        {
            return new MeterSnapshot
            {
                HasAnyData = false,
                IsRunActive = _isRunActive,
                IsInCombat = _isInCombat,
                CanManualClear = !_isRunActive && _players.Count > 0
            };
        }

        long combatTotal = _players.Values.Sum(p => p.Combat.Total);
        long combatMax = _players.Values.Max(p => p.Combat.Total);
        long runTotal = _players.Values.Sum(p => p.Run.Total);
        long runMax = _players.Values.Max(p => p.Run.Total);

        var combatRows = _players.Values
            .OrderByDescending(p => p.Combat.Total)
            .ThenBy(p => p.SlotIndex)
            .Select(p => new PlayerRowSnapshot(
                NetId: p.NetId,
                SlotIndex: p.SlotIndex,
                CharacterId: p.CharacterId,
                CharacterName: p.CharacterName,
                DisplayName: p.DisplayName,
                Portrait: p.Portrait,
                AccentColor: p.AccentColor,
                Value: p.Combat.Total,
                MaxValue: combatMax,
                SectionTotal: combatTotal,
                Direct: p.Combat.Direct,
                Poison: p.Combat.Poison,
                Doom: p.Combat.Doom,
                Pet: p.Combat.Pet,
                MaxHit: p.Combat.MaxHit,
                LastHit: p.Combat.LastHit,
                IsActiveTurn: _isInCombat && _activeTurnNetIds.Contains(p.NetId),
                HitVersion: _combatHitVersions.GetValueOrDefault(p.NetId)
            ))
            .ToList();

        var runRows = _players.Values
            .OrderByDescending(p => p.Run.Total)
            .ThenBy(p => p.SlotIndex)
            .Select(p => new PlayerRowSnapshot(
                NetId: p.NetId,
                SlotIndex: p.SlotIndex,
                CharacterId: p.CharacterId,
                CharacterName: p.CharacterName,
                DisplayName: p.DisplayName,
                Portrait: p.Portrait,
                AccentColor: p.AccentColor,
                Value: p.Run.Total,
                MaxValue: runMax,
                SectionTotal: runTotal,
                Direct: p.Run.Direct,
                Poison: p.Run.Poison,
                Doom: p.Run.Doom,
                Pet: p.Run.Pet,
                MaxHit: p.Run.MaxHit,
                LastHit: p.Run.LastHit,
                IsActiveTurn: _isInCombat && _activeTurnNetIds.Contains(p.NetId),
                HitVersion: _runHitVersions.GetValueOrDefault(p.NetId)
            ))
            .ToList();

        return new MeterSnapshot
        {
            HasAnyData = true,
            IsRunActive = _isRunActive,
            IsInCombat = _isInCombat,
            CanManualClear = !_isRunActive,
            CombatTotal = combatTotal,
            RunTotal = runTotal,
            CombatRows = combatRows,
            RunRows = runRows
        };
    }

    private void Notify(MeterSnapshot snap)
    {
        SnapshotChanged?.Invoke(snap);
    }
}
