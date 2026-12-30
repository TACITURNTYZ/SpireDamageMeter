using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.ValueProps;

namespace SpireDamageMeter;

/// <summary>
/// Read-only Harmony patches observing damage, status stacks (Poison/Doom),
/// and run/combat lifecycle. Never mutates any game state or gameplay logic.
/// </summary>
internal static class DamagePatches
{
    // AsyncLocal survives await continuations inside PoisonPower.Trigger().
    private static readonly AsyncLocal<Creature?> ActivePoisonTarget = new();

    private static Player? ResolveSourcePlayer(Creature? applier, CardModel? cardSource)
    {
        if (applier != null)
        {
            if (applier.IsPlayer && applier.Player != null)
                return applier.Player;
            if (applier.IsPet && applier.PetOwner != null)
                return applier.PetOwner;
        }

        if (cardSource != null)
        {
            try
            {
                if (cardSource.Owner != null)
                    return cardSource.Owner;
            }
            catch
            {
                // Ignore if CardModel.Owner unavailable
            }
        }

        return null;
    }

    // -------------------------------------------------------------------------
    // 1. Track Poison & Doom stack application/removal for accurate attribution
    // -------------------------------------------------------------------------
    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterPowerAmountChanged))]
    private static class PatchAfterPowerAmountChanged
    {
        private static void Postfix(
            ICombatState combatState,
            PowerModel power,
            decimal amount,
            Creature? applier,
            CardModel? cardSource)
        {
            try
            {
                bool isPoison = power is PoisonPower;
                bool isDoom = power is DoomPower;
                if (!isPoison && !isDoom) return;

                Player? source = ResolveSourcePlayer(applier, cardSource);
                DamageTracker.Instance.RecordPowerChanged(power.Owner, isPoison, isDoom, amount, source, combatState);
            }
            catch (Exception ex)
            {
                Log.Warn($"[SpireDamageMeter] AfterPowerAmountChanged error: {ex.Message}");
            }
        }
    }

    // -------------------------------------------------------------------------
    // 2. Mark async PoisonPower.Trigger execution scope
    // -------------------------------------------------------------------------
    [HarmonyPatch(typeof(PoisonPower), nameof(PoisonPower.Trigger))]
    private static class PatchPoisonTrigger
    {
        private static void Prefix(PoisonPower __instance, out Creature? __state)
        {
            __state = ActivePoisonTarget.Value;
            ActivePoisonTarget.Value = __instance.Owner;
        }

        private static void Postfix(ref Task __result, Creature? __state)
        {
            if (__result == null)
            {
                ActivePoisonTarget.Value = __state;
                return;
            }

            if (__result.IsCompleted)
            {
                ActivePoisonTarget.Value = __state;
                return;
            }

            Task original = __result;
            Creature? previous = __state;
            __result = RestoreAfterAsync(original, previous);
        }

        private static async Task RestoreAfterAsync(Task original, Creature? previous)
        {
            try
            {
                await original;
            }
            finally
            {
                ActivePoisonTarget.Value = previous;
            }
        }
    }

    // -------------------------------------------------------------------------
    // 3. Record actual effective unblocked damage (no block, no overkill)
    //    CRITICAL: Patch AfterDamageGiven (NOT AfterDamageReceived) because
    //    STS2 skips AfterDamageReceived on killing hits that end combat!
    // -------------------------------------------------------------------------
    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterDamageGiven))]
    private static class PatchAfterDamageGiven
    {
        private static void Postfix(
            PlayerChoiceContext choiceContext,
            ICombatState combatState,
            Creature? dealer,
            DamageResult results,
            ValueProp props,
            Creature target,
            CardModel? cardSource)
        {
            try
            {
                if (target == null || results == null) return;
                if (target.Side != CombatSide.Enemy || target.IsPlayer || target.IsPet) return;

                int effective = results.UnblockedDamage;
                if (effective <= 0) return;

                // Check Poison tick context first (PoisonPower.Trigger passes dealer: null)
                if (ActivePoisonTarget.Value != null && ReferenceEquals(ActivePoisonTarget.Value, target))
                {
                    DamageTracker.Instance.RecordStatusDamage(target, effective, isPoison: true, combatState);
                    return;
                }

                // Pet / Summon damage (e.g. Osty)
                if (dealer != null && dealer.IsPet && dealer.PetOwner != null)
                {
                    DamageTracker.Instance.RecordDirectOrPetDamage(dealer.PetOwner, effective, DamageKind.Pet, combatState);
                    return;
                }

                // Direct player damage (cards, relics, potions, powers, thorns, orbs)
                Player? player = ResolveSourcePlayer(dealer, cardSource);
                if (player != null)
                {
                    DamageTracker.Instance.RecordDirectOrPetDamage(player, effective, DamageKind.Direct, combatState);
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"[SpireDamageMeter] AfterDamageGiven error: {ex.Message}");
            }
        }
    }

    // -------------------------------------------------------------------------
    // 4. Doom execution damage (actual remaining HP right before death)
    // -------------------------------------------------------------------------
    [HarmonyPatch(typeof(DoomPower), nameof(DoomPower.DoomKill))]
    private static class PatchDoomKill
    {
        private static void Prefix(
            IReadOnlyList<Creature> creatures,
            out List<(Creature Creature, int PreKillHp, ICombatState? CombatState)>? __state)
        {
            __state = null;
            if (creatures == null || creatures.Count == 0) return;

            var list = new List<(Creature, int, ICombatState?)>(creatures.Count);
            foreach (Creature c in creatures)
            {
                if (c != null && c.Side == CombatSide.Enemy && c.IsAlive && c.CurrentHp > 0)
                {
                    list.Add((c, c.CurrentHp, c.CombatState));
                }
            }

            if (list.Count > 0)
                __state = list;
        }

        private static void Postfix(
            ref Task __result,
            List<(Creature Creature, int PreKillHp, ICombatState? CombatState)>? __state)
        {
            if (__state == null || __state.Count == 0) return;

            if (__result == null || __result.IsCompleted)
            {
                CommitDoomDamage(__state);
                return;
            }

            __result = CommitAfterAsync(__result, __state);
        }

        private static async Task CommitAfterAsync(
            Task original,
            List<(Creature Creature, int PreKillHp, ICombatState? CombatState)> captured)
        {
            try
            {
                await original;
            }
            finally
            {
                CommitDoomDamage(captured);
            }
        }

        private static void CommitDoomDamage(
            List<(Creature Creature, int PreKillHp, ICombatState? CombatState)> captured)
        {
            try
            {
                foreach (var (creature, preHp, combatState) in captured)
                {
                    if (preHp > 0 && (creature.IsDead || creature.CurrentHp <= 0))
                    {
                        DamageTracker.Instance.RecordStatusDamage(creature, preHp, isPoison: false, combatState);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"[SpireDamageMeter] DoomKill commit error: {ex.Message}");
            }
        }
    }

    // -------------------------------------------------------------------------
    // 5. Run lifecycle patches (ensuring Clear button unlocks ONLY after run end)
    // -------------------------------------------------------------------------
    [HarmonyPatch(typeof(RunManager), nameof(RunManager.OnEnded))]
    private static class PatchRunOnEnded
    {
        private static void Postfix()
        {
            try
            {
                DamageTracker.Instance.OnRunEnded();
            }
            catch (Exception ex)
            {
                Log.Warn($"[SpireDamageMeter] RunManager.OnEnded error: {ex.Message}");
            }
        }
    }

    // Patch AbandonInternal (not Abandon) so BOTH host AND multiplayer clients unlock Clear.
    [HarmonyPatch(typeof(RunManager), "AbandonInternal")]
    private static class PatchRunAbandonInternal
    {
        private static void Postfix(ref Task __result)
        {
            if (__result == null || __result.IsCompleted)
            {
                SafeMarkEnded();
                return;
            }
            __result = MarkEndedAfterAsync(__result);
        }

        private static async Task MarkEndedAfterAsync(Task original)
        {
            try
            {
                await original;
            }
            finally
            {
                SafeMarkEnded();
            }
        }

        private static void SafeMarkEnded()
        {
            try
            {
                DamageTracker.Instance.OnRunEnded();
            }
            catch (Exception ex)
            {
                Log.Warn($"[SpireDamageMeter] RunManager.AbandonInternal error: {ex.Message}");
            }
        }
    }

    [HarmonyPatch(typeof(NGame), nameof(NGame.Relocalize))]
    private static class PatchNGameRelocalize
    {
        private static void Postfix()
        {
            try
            {
                OverlayController.NotifyRelocalize();
            }
            catch (Exception ex)
            {
                Log.Warn($"[SpireDamageMeter] NGame.Relocalize error: {ex.Message}");
            }
        }
    }

    [HarmonyPatch(typeof(NGame), nameof(NGame._Input))]
    private static class PatchNGameInput
    {
        private static void Postfix(InputEvent inputEvent)
        {
            try
            {
                OverlayController.HandleInput(inputEvent);
            }
            catch (Exception ex)
            {
                Log.Warn($"[SpireDamageMeter] NGame._Input error: {ex.Message}");
            }
        }
    }

    [HarmonyPatch(typeof(NGame), nameof(NGame._Ready))]
    private static class PatchNGameReady
    {
        private static void Postfix(NGame __instance)
        {
            try
            {
                OverlayController.AttachTo(__instance);
            }
            catch (Exception ex)
            {
                Log.Warn($"[SpireDamageMeter] NGame._Ready attach error: {ex.Message}");
            }
        }
    }

    [HarmonyPatch(typeof(NRun), nameof(NRun._Ready))]
    private static class PatchNRunReady
    {
        private static void Postfix(NRun __instance)
        {
            try
            {
                OverlayController.EnsureAttached();
                OverlayController.SyncTopBarMargin(__instance);
                DamageTracker.Instance.RefreshPlayersFromState(
                    CombatManager.Instance?.DebugOnlyGetState(),
                    RunManager.Instance?.DebugOnlyGetState());
            }
            catch (Exception ex)
            {
                Log.Warn($"[SpireDamageMeter] NRun._Ready hook error: {ex.Message}");
            }
        }
    }
}
