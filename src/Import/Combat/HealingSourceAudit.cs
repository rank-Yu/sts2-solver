// 0.115.0 native closure, reviewed against
// CombatSolver b2a5c474 src/Search/StrategicHpRecoveryBound.Components.cs,
// src/Prediction/PredictionModHookSubscriberCapture.cs and the installed native IL.
// MIT, Copyright (c) 2026 Torch1230 and contributors.
using System.Reflection;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Blitz;
using MegaCrit.Sts2.Core.Models.Dread;
using MegaCrit.Sts2.Core.Models.Dread.Dominions;

namespace Sts2Solver.Import;

/// <summary>只在根导入时检查已审计原版版本与游戏模式。</summary>
internal static class HealingSourceAudit
{
    // The game embeds its source revision in each platform's managed assembly.
    internal static readonly bool IsCurrentNativeAssembly =
        typeof(AbstractModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            == "0.1.0+5b7e59a80e72ecce9b65546a7fcf7bd1baa35a07";

    internal static bool IsNonHealingModeSource(AbstractModel source)
        => source is DreadRunModel or BlitzRunModel
            or AeonglassDominion or CeremonialBeastDominion or InsatiableDominion
            or KaiserCrabDominion or KinDominion or KnowledgeDemonDominion
            or LagavulinMatriarchDominion or QueenDominion or SoulFyshDominion
            or TestSubjectDominion or VantomDominion or WaterfallGiantDominion;
}
