// 对照游戏 0.113.0 (16ac0fe3) ShowOffPower。失去牌堆引用的原卡仍可给牌组版本增加永久成长。
// 成长计数对照 CombatSolver src/Search/SimulatedCombatState.ShowOff.cs (c8f6f9ad, MIT)。
using Sts2Solver.Simulation.Combat;
namespace Sts2Solver.Content.Powers;

[ContentId("SHOW_OFF_POWER")]
public sealed class ShowOffPower : FoolBuff
{
    public override bool IsInstanced => true;
    public override bool IsIdentityContent => true;
    // Aux2 holds the shot's card identity until its attack starts; the sign marks the active command.
    public override void AfterArrowShot(ref Exec x, Listener self, int arrow)
    {
        if (arrow >= 0 && x.B.Powers[self.Index].Aux2 == 0)
            x.B.Powers[self.Index].Aux2 = checked((short)Kernel.EnsureFoolCardIdentity(ref x));
    }

    public override void BeforeAttack(ref Exec x, Listener self, byte attacker, ValueProps props)
    {
        ref Power power = ref x.B.Powers[self.Index];
        if (attacker == self.Owner && power.Aux2 > 0 && power.Aux2 == x.Card.FoolIdentity)
            power.Aux2 = (short)-power.Aux2;
    }

    public override void AfterDeath(ref Exec x, Listener self, byte creature, bool wasRemovalPrevented,
        bool hasCardSource, in Card cardSource)
    {
        if (wasRemovalPrevented || !hasCardSource || !Kernel.IsEnemyOwner(creature)
            || x.B.Powers[self.Index].Aux2 >= 0 || -x.B.Powers[self.Index].Aux2 != cardSource.FoolIdentity
            || Kernel.FindPower(x.B, creature, Registry.PowerId<IllusionPower>()) >= 0
            || !Kernel.TargetDeathTriggersFatal(x.B, creature, allowMinions: true)) return;
        Power power = x.B.Powers[self.Index];
        if (power.Aux0 > 0)
            for (int i = 0; i < x.B.CardCount; i++)
            {
                ref Card card = ref x.B.Cards[i];
                if (card.FoolIdentity != power.Aux0) continue;
                if (power.Amount > short.MaxValue - card.Var0 || power.Amount > short.MaxValue - card.Private)
                    throw new CapacityException("ShowOffGrowth", short.MaxValue);
                card.Var0 += (short)power.Amount;
                card.Private += (short)power.Amount;
                break;
            }
        if (power.Aux1 != 0)
        {
            x.B.AddCounter(Counter.LongTermResourceValue, power.Amount);
            GrowthRewards.Add(ref x.B, GrowthRewardSource.ShowOff);
        }
        Kernel.RemovePowerAt(ref x.B, self.Index);
    }
    public override void AfterAttack(ref Exec x, Listener self, byte attacker)
    {
        short shot = x.B.Powers[self.Index].Aux2;
        if (attacker == self.Owner && shot < 0 && -shot == x.Card.FoolIdentity)
            Kernel.RemovePowerAt(ref x.B, self.Index);
    }

    public override void AfterCardPlayed(ref Exec x, Listener self, in CardPlayInfo play)
    {
        short shot = x.B.Powers[self.Index].Aux2;
        if (shot != 0 && Math.Abs((int)shot) == play.Card.FoolIdentity)
            Kernel.RemovePowerAt(ref x.B, self.Index);
    }
}
