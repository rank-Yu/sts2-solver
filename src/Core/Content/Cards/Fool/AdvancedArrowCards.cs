// 对照游戏 0.114.0 (a7b9a9c0) 的 BlossomShot、RainShot、Florescence 和 TheShot。
using Sts2Solver.Simulation.Combat;
using Sts2Solver.Content.Powers;
namespace Sts2Solver.Content.Cards.Fool;

[ContentId("BLOSSOM_SHOT")]
public sealed class BlossomShot : SingleArrowCard
{
    public override IReadOnlyList<string> AppliedPowers => ["IMPALED_POWER", "STRETCH_POWER"];
    public override void OnPlay(ref Exec x)
    {
        byte target = x.Target;
        if (x.B.Creature(target).IsDead) return;
        int arrow = Kernel.TryShootArrow(ref x);
        if (arrow < 0 || x.NeedsChoice) return;
        if (x.B.Creature(target).IsDead)
        {
            x.B.Fool.Arrows[arrow].SetStatus(0);
            return;
        }
        int outer = x.B.Fool.ActiveAttack;
        x.B.Fool.ActiveAttack = ++x.B.Fool.AttackSerial;
        try
        {
            Kernel.CardAttack(ref x, FoolEffects.Var(ref x, 0), 1, AttackTargeting.Single, target,
                ValueProps.Move | ValueProps.FromArrow, endAttack: false);
            if (x.NeedsChoice) return;
            int amount = x.LastDamageTotal + x.LastDamageOverkill;
            Kernel.EndAttackContext(ref x, Limits.PlayerOwner);
            if (!x.NeedsChoice) FoolEffects.Apply<StretchPower>(ref x, amount);
        }
        finally { x.B.Fool.ActiveAttack = outer; }
        if (!x.NeedsChoice) Kernel.ImpaleArrow(ref x, target, arrow);
    }
}

[ContentId("RAIN_SHOT")]
public sealed class RainShot : SingleArrowCard
{
    public override void OnPlay(ref Exec x)
    {
        byte target = x.Target;
        if (x.B.Creature(target).IsDead) return;
        int arrow = Kernel.TryShootArrow(ref x);
        if (arrow < 0 || x.NeedsChoice) return;
        // The enclosing AttackContext has Move props. Only the first damage call is FromArrow.
        x.AttackUnblockedHits = 0;
        BeforeAttackHook before = new() { Attacker = Limits.PlayerOwner, Props = ValueProps.Move };
        HookDispatch.Dispatch(ref x, ref before, gatedByEnding: true);
        if (x.NeedsChoice) return;
        Kernel.BeginAttack(ref x, ValueProps.Move, hasCardSource: true);
        if (x.B.Creature(target).IsDead)
        {
            x.B.Fool.Arrows[arrow].SetStatus(0);
            Kernel.EndAttackContext(ref x, Limits.PlayerOwner);
            return;
        }
        Span<byte> targets = stackalloc byte[Limits.Enemies];
        targets[0] = target;
        Kernel.Damage(ref x, targets[..1], FoolEffects.Var(ref x, 0),
            ValueProps.Move | ValueProps.FromArrow, Limits.PlayerOwner, true, x.Card);
        if (x.NeedsChoice) return;
        int amount = x.LastDamageTotal + x.LastDamageOverkill;
        Kernel.SetPowerAmount(ref x.B, Limits.PlayerOwner, Registry.PowerId<AimPower>(), 0);
        Kernel.SetPowerAmount(ref x.B, Limits.PlayerOwner, Registry.PowerId<QuietusPower>(), 0);
        Kernel.SetPowerAmount(ref x.B, target, Registry.PowerId<DislikeYouPower>(), 0);
        int count = 0;
        for (int i = 0; i < x.B.RosterCount; i++)
        {
            byte owner = Kernel.EnemyOwner(x.B.Roster[i]);
            if (owner != target && Kernel.IsHittable(x.B, owner)) targets[count++] = owner;
        }
        if (count > 0) Kernel.Damage(ref x, targets[..count], amount, ValueProps.Move,
            Limits.PlayerOwner, true, x.Card, capOnly: true);
        if (x.NeedsChoice) return;
        Kernel.ImpaleArrow(ref x, target, arrow);
        if (!x.NeedsChoice) Kernel.EndAttackContext(ref x, Limits.PlayerOwner);
    }
}

[ContentId("THE_SHOT")]
public sealed class TheShot : SingleArrowCard;

[ContentId("FLORESCENCE")]
public sealed class Florescence : CardDef
{
    public override IReadOnlyList<(string CardId, int Upgrade)> GeneratedCards => [("THE_SHOT", 0), ("THE_SHOT", 1)];
    public override void OnPlay(ref Exec x)
    {
        Span<int> options = stackalloc int[x.B.HandCount];
        for (int i = 0; i < options.Length; i++) options[i] = i;
        Span<int> chosen = stackalloc int[1];
        if (Kernel.ChooseCards(ref x, ChoiceEffect.Transform, Pile.Hand, options, 1, chosen, out int count)
            && count > 0)
            Kernel.ReplaceCard(ref x, Pile.Hand, chosen[0], Kernel.CreateCard(x.R, Registry.CardId<TheShot>(), x.Card.Upgrade));
    }
}
