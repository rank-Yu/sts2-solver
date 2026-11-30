// Native game 0.114.0 (a7b9a9c0).
using Sts2Solver.Simulation.Combat;
namespace Sts2Solver.Content.Powers;

public abstract class FoolBuff : PowerDef
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
}

[ContentId("STRETCH_POWER")]
public sealed class StretchPower : FoolBuff
{
    public override void BeforeCardPlayed(ref Exec x, Listener self, in CardPlayInfo play)
    {
        if (self.Owner != Limits.PlayerOwner || !GainsBlock(x.R, play.Card)
            || x.B.Powers[self.Index].Aux0 != 0) return;
        ref Power power = ref x.B.Powers[self.Index];
        power.Aux0 = x.PlayIdentity;
        power.Aux1 = power.Amount;
        power.AmountOnTurnStart = x.PlayIndex + 1;
    }

    public override decimal ModifyBlockAdditive(ref Exec x, Listener self, in BlockContext block, decimal amount)
    {
        if (!block.HasCardSource || self.Owner != Limits.PlayerOwner
            || !block.Props.IsPoweredAttack()) return 0;
        ref Power power = ref x.B.Powers[self.Index];
        if (power.Aux0 == 0)
            return x.PlayIdentity == 0 && GainsBlock(x.R, block.CardSource) ? power.Amount : 0;
        if (power.Aux0 != x.PlayIdentity || Math.Abs(power.AmountOnTurnStart) != x.PlayIndex + 1)
            return 0;
        // Native records gaveBonusBlock here, even when the final block amount becomes zero.
        power.AmountOnTurnStart = -Math.Abs(power.AmountOnTurnStart);
        return power.Aux1;
    }

    private static bool GainsBlock(Rules rules, in Card card)
        => rules.Card(card.Id, card.Upgrade).GainsBlock
            || card.EnchantmentId != 0 && Registry.Enchantment((ushort)(card.EnchantmentId - 1)).GainsBlock;

    public override void AfterCardPlayed(ref Exec x, Listener self, in CardPlayInfo play)
    {
        ref Power power = ref x.B.Powers[self.Index];
        if (power.Aux0 != x.PlayIdentity || Math.Abs(power.AmountOnTurnStart) != play.PlayIndex + 1) return;
        int spent = power.AmountOnTurnStart < 0 ? power.Aux1 : 0;
        int next = power.Amount - spent;
        power.Aux0 = power.Aux1 = power.AmountOnTurnStart = 0;
        if (spent != 0) Kernel.ModifyPowerAmount(ref x.B, self.Owner, Id, next);
    }
}

[ContentId("ALL_IS_WELL_POWER")]
public sealed class AllIsWellPower : FoolBuff
{
    public override void AfterCardGeneratedForCombat(ref Exec x, Listener self, int position, byte creator)
    {
        if (creator == self.Owner && Registry.Card(x.B.Cards[position].Id).NativeId == "SADNESS")
            Kernel.GainBlock(ref x, self.Owner, x.B.Powers[self.Index].Amount, ValueProps.Unpowered, false);
    }
}

[ContentId("ARCHERY_POWER")]
public sealed class ArcheryPower : FoolBuff
{
    public override IReadOnlyList<string> AppliedPowers => ["AIM_POWER"];
    public override void OwnerAfterSideTurnStart(ref Exec x, Listener self)
        => Kernel.ApplyPower(ref x, self.Owner, Registry.PowerId<AimPower>(),
            x.B.Powers[self.Index].Amount, self.Owner);
}

[ContentId("HIDDEN_ROOTS_POWER")]
public sealed class HiddenRootsPower : FoolBuff
{
    public override IReadOnlyList<string> AppliedPowers => ["STRETCH_POWER"];
    public override void OwnerAfterSideTurnStart(ref Exec x, Listener self)
        => Kernel.ApplyPower(ref x, self.Owner, Registry.PowerId<StretchPower>(),
            x.B.Powers[self.Index].Amount, self.Owner);
}

[ContentId("HONING_POWER")]
public sealed class HoningPower : FoolBuff
{
    public override decimal ModifyDamageMultiplicative(ref Exec x, Listener self, in DamageContext damage, decimal amount)
        => damage.Dealer == self.Owner && damage.Props.IsPoweredAttack() && (damage.Props & ValueProps.FromArrow) != 0
            ? 1m + x.B.Powers[self.Index].Amount / 100m : 1m;
}

[ContentId("DISLIKE_YOU_POWER")]
public sealed class DislikeYouPower : PowerDef
{
    public override PowerType Type => PowerType.Debuff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override decimal ModifyDamageMultiplicative(ref Exec x, Listener self, in DamageContext damage, decimal amount)
        => damage.Target == self.Owner && damage.Props.IsPoweredAttack() && (damage.Props & ValueProps.FromArrow) != 0
            ? 1m + x.B.Powers[self.Index].Amount / 100m : 1m;
    public override void EndTurnRegular(ref Exec x, Listener self, Side side, bool participates)
    {
        if (side == Side.Player) Kernel.RemovePowerAt(ref x.B, self.Index);
    }
}

[ContentId("SERRATED_ARROWS_POWER")]
public sealed class SerratedArrowsPower : FoolBuff
{
    public override decimal ModifyDamageMultiplicative(ref Exec x, Listener self, in DamageContext damage, decimal amount)
        => damage.Props.IsPoweredAttack() && (damage.Dealer == self.Owner
                || self.Owner == Limits.PlayerOwner && damage.Dealer == Limits.OstyOwner)
            && damage.Target != Limits.NoOwner && Kernel.ImpaledPowerIndex(x.B, damage.Target) >= 0
            ? 1m + x.B.Powers[self.Index].Amount / 100m : 1m;
}

[ContentId("SONG_PATH_POWER")]
public sealed class SongPathPower : FoolBuff
{
    public override void AfterCardPlayed(ref Exec x, Listener self, in CardPlayInfo play)
    {
        if (self.Owner == Limits.PlayerOwner && Kernel.FirstMelodyPlay(ref x, CardTag.Cho))
            Kernel.GainBlock(ref x, self.Owner, x.B.Powers[self.Index].Amount, ValueProps.Unpowered, false);
    }
}

[ContentId("VIOLENT_CHORD_POWER")]
public sealed class ViolentChordPower : FoolBuff
{
    public override void AfterCardPlayed(ref Exec x, Listener self, in CardPlayInfo play)
    {
        if (self.Owner != Limits.PlayerOwner || !Kernel.FirstMelodyPlay(ref x, CardTag.Wah)) return;
        Span<byte> targets = stackalloc byte[Limits.Enemies];
        int count = 0;
        for (int i = 0; i < x.B.RosterCount; i++)
        {
            byte owner = Kernel.EnemyOwner(x.B.Roster[i]);
            if (Kernel.IsHittable(x.B, owner)) targets[count++] = owner;
        }
        Kernel.Damage(ref x, targets[..count], x.B.Powers[self.Index].Amount,
            ValueProps.Unpowered, self.Owner, false, default);
    }
}

public abstract class FirstMelodyCountPower : FoolBuff
{
    protected static int FirstCount(ref Exec x, in Card card)
    {
        CardTag tags = x.R.Card(card.Id, card.Upgrade).Tags;
        int count = 0;
        for (int i = 0; i < 3; i++)
            if ((tags & (CardTag)((int)CardTag.Wah << i)) != 0 && x.B.Fool.Started[i] == 1) count++;
        return count;
    }
}

[ContentId("MOTIF_POWER")]
public sealed class MotifPower : FirstMelodyCountPower
{
    public override void AfterCardPlayed(ref Exec x, Listener self, in CardPlayInfo play)
    {
        if (self.Owner == Limits.PlayerOwner)
            Kernel.Draw(ref x, FirstCount(ref x, play.Card) * x.B.Powers[self.Index].Amount, false);
    }
}

[ContentId("LOST_LUTE_POWER")]
public sealed class LostLutePower : FirstMelodyCountPower
{
    public override void AfterCardPlayed(ref Exec x, Listener self, in CardPlayInfo play)
    {
        if (self.Owner == Limits.PlayerOwner)
            Kernel.AutoPlayFromDrawPile(ref x, FirstCount(ref x, play.Card) * x.B.Powers[self.Index].Amount, false);
    }
}

[ContentId("TUNE_POWER")]
public sealed class TunePower : FoolBuff
{
    public override void AfterCardPlayed(ref Exec x, Listener self, in CardPlayInfo play)
    {
        if (self.Owner != Limits.PlayerOwner || !Kernel.FirstMelodyPlay(ref x, CardTag.Ki)) return;
        Span<int> options = stackalloc int[x.B.HandCount];
        int count = 0;
        for (int i = 0; i < x.B.HandCount; i++)
        {
            ref readonly Card card = ref x.B.Cards[i];
            if (card.Upgrade < x.R.Card(card.Id, card.Upgrade).MaxUpgradeLevel) options[count++] = i;
        }
        var rng = x.B.RngStream(RngStream.CombatCardSelection).CreateShuffleRng();
        for (int i = count - 1; i > 0; i--)
        {
            int j = rng.NextInt(i + 1);
            (options[i], options[j]) = (options[j], options[i]);
        }
        for (int i = 0; i < Math.Min(count, x.B.Powers[self.Index].Amount); i++)
            Kernel.UpgradeCard(x.R, ref x.B.Cards[options[i]]);
    }
}

[ContentId("CHO_BARBS_POWER")]
public sealed class ChoBarbsPower : FoolBuff
{
    public override bool IsTemporaryPower => true;
    public override string InternallyAppliedPowerId => "THORNS_POWER";
    public override IReadOnlyList<string> AppliedPowers => ["THORNS_POWER"];
    public override void EndTurnRegular(ref Exec x, Listener self, Side side, bool participates)
    {
        if (participates) return;
        int amount = x.B.Powers[self.Index].Amount;
        Kernel.RemovePowerAt(ref x.B, self.Index);
        ushort thorns = Registry.PowerId<ThornsPower>();
        Kernel.ModifyPowerAmount(ref x.B, self.Owner, thorns,
            Kernel.GetAmount(x.B, self.Owner, thorns) - amount);
    }
}
