namespace Sts2Solver.Simulation.Combat;

public static partial class Kernel
{
    private static readonly Lazy<ushort> PoisonPowerId = new(() => PowerIdOrMax("POISON_POWER"));
    private static readonly Lazy<ushort> AccelerantPowerId = new(() => PowerIdOrMax("ACCELERANT_POWER"));

    /// <summary>
    /// Mirrors <c>CorePowerSupport.TriggerPoison</c> (native <c>PoisonPower.Trigger</c>): each
    /// creature with poison takes <c>min(amount, 1 + opponents' Accelerant)</c> unblockable unpowered
    /// hits of its current amount, decrementing once per hit while it survives. The damage has no
    /// dealer and no card source. Returns false when a choice interrupted the loop.
    /// </summary>
    internal static bool TriggerPoison(ref Exec x, scoped ReadOnlySpan<byte> creatures)
    {
        ushort poison = PoisonPowerId.Value;
        if (poison == ushort.MaxValue)
        {
            // No PoisonPower definition is registered, so no poisoned creature can exist.
            return true;
        }
        ushort accelerant = AccelerantPowerId.Value;
        Span<byte> target = stackalloc byte[1];
        for (int index = 0; index < creatures.Length; index++)
        {
            byte creature = creatures[index];
            int amount = GetAmount(x.B, creature, poison);
            if (amount <= 0 || x.B.Creature(creature).IsDead)
                continue;
            int accelerated = 1;
            if (accelerant != ushort.MaxValue)
            {
                if (IsPlayerSide(creature))
                {
                    for (int position = 0; position < x.B.RosterCount; position++)
                    {
                        byte enemy = EnemyOwner(x.B.Roster[position]);
                        if (x.B.Creature(enemy).IsAlive)
                            accelerated += GetAmount(x.B, enemy, accelerant);
                    }
                }
                else
                {
                    if (x.B.Player.IsAlive)
                        accelerated += GetAmount(x.B, Limits.PlayerOwner, accelerant);
                    if ((x.B.Flags & BattleFlags.OstyPresent) != 0 && x.B.Osty.IsAlive)
                        accelerated += GetAmount(x.B, Limits.OstyOwner, accelerant);
                }
            }
            int iterations = Math.Min(amount, accelerated);
            target[0] = creature;
            for (int trigger = 0; trigger < iterations; trigger++)
            {
                Damage(ref x, target, amount, ValueProps.Unblockable | ValueProps.Unpowered,
                    Limits.NoOwner, hasCardSource: false, default);
                if (x.NeedsChoice)
                    return false;
                if (x.B.Creature(creature).IsDead)
                    break;
                // Native keeps ticking the same PoisonPower when Steam Eruption removes it
                // mid-trigger. Continue decrementing that instance without reapplying it.
                int attachedAmount = GetAmount(x.B, creature, poison);
                if (attachedAmount > 0)
                {
                    amount = attachedAmount - 1;
                    ModifyPowerAmount(ref x.B, creature, poison, amount);
                }
                else
                {
                    amount--;
                }
            }
        }
        return true;
    }
}
