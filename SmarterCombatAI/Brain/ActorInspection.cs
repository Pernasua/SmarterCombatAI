using System;
using SmarterCombatAI.Brain.Control;

namespace SmarterCombatAI.Brain
{
    internal readonly struct ScoredAction
    {
        internal ScoredAction(PolicyAction action, float logProbability)
        {
            Action = action;
            LogProbability = logProbability;
        }

        internal PolicyAction Action { get; }
        internal float LogProbability { get; }
        internal float Probability => MathF.Exp(LogProbability);
    }

    public sealed partial class ActorInference
    {
        private float[] inspectionFirstTarget;
        private float[] inspectionDestination;

        /// <summary>Uses the same draw as live play and ranks legal actions by their joint head probability.</summary>
        internal PolicyAction DecideForInspection(float[] features, byte[] tokenMask, byte[] mask,
            ActionSelection selection, ScoredAction[] best, out int count)
        {
            lock (sync)
            {
                ActorOutput heads = Decide(features, tokenMask, mask, selection);
                count = 0;
                float inverseTemperature = selection.IsGreedy ? 1f : 1f / selection.Temperature;
                for (int i = 0; i < actions.KindSize; i++)
                {
                    if (mask[actions.KindOffset + i] == 0)
                        continue;

                    ActionKind kind = kindOfHead[i];
                    float logKind = heads.KindLogProbs[i];
                    switch (kind)
                    {
                        case ActionKind.Move:
                            RankHead(kind, logKind, heads.MoveLogProbs, mask, actions.MoveOffset, best, ref count);
                            break;
                        case ActionKind.Attack:
                            RankHead(kind, logKind, heads.AttackLogProbs, mask, actions.AttackOffset, best, ref count);
                            break;
                        case ActionKind.UseAbility:
                            RankAbilities(logKind, mask, inverseTemperature, best, ref count);
                            break;
                        default:
                            Offer(new ScoredAction(new PolicyAction(kind), logKind), best, ref count);
                            break;
                    }
                }
                return heads.Action;
            }
        }

        private static void RankHead(ActionKind kind, float logKind, float[] logHead, byte[] mask, int offset,
            ScoredAction[] best, ref int count)
        {
            for (int i = 0; i < logHead.Length; i++)
            {
                if (mask[offset + i] != 0)
                    Offer(new ScoredAction(new PolicyAction(kind, i), logKind + logHead[i]), best, ref count);
            }
        }

        private void RankAbilities(float logKind, byte[] mask, float inverseTemperature, ScoredAction[] best, ref int count)
        {
            inspectionFirstTarget ??= new float[actions.AbilityTarget1Size];
            inspectionDestination ??= new float[actions.AbilityTarget2Size];
            for (int row = 0; row < actions.AbilitySize; row++)
            {
                if (mask[actions.AbilityOffset + row] == 0)
                    continue;

                float logRow = logKind + output.AbilityLogProbs[row];
                int first = row * actions.AbilityTarget1Size;
                int firstOffset = actions.AbilityTarget1Offset + first;
                int secondOffset = actions.AbilityTarget2Offset + row * actions.AbilityTarget2Size;
                bool hasDestination = AnyLegal(mask, secondOffset, actions.AbilityTarget2Size);
                Choose(output.Target1Logits, first, actions.AbilityTarget1Size, mask, firstOffset, inverseTemperature,
                    inspectionFirstTarget, null);

                for (int target = 0; target < inspectionFirstTarget.Length; target++)
                {
                    if (mask[firstOffset + target] == 0)
                        continue;

                    float logTarget = logRow + inspectionFirstTarget[target];
                    if (!hasDestination)
                    {
                        Offer(new ScoredAction(new PolicyAction(ActionKind.UseAbility, row, target, -1), logTarget),
                            best, ref count);
                        continue;
                    }

                    if (count == best.Length && logTarget <= best[count - 1].LogProbability)
                        continue;
                    Target2(row, target, inspectionDestination);
                    Choose(inspectionDestination, 0, actions.AbilityTarget2Size, mask, secondOffset, inverseTemperature,
                        inspectionDestination, null);
                    for (int dest = 0; dest < inspectionDestination.Length; dest++)
                    {
                        if (mask[secondOffset + dest] != 0)
                            Offer(new ScoredAction(new PolicyAction(ActionKind.UseAbility, row, target, dest),
                                logTarget + inspectionDestination[dest]), best, ref count);
                    }
                }
            }
        }

        private static void Offer(ScoredAction candidate, ScoredAction[] best, ref int count)
        {
            int index = count;
            while (index > 0 && candidate.LogProbability > best[index - 1].LogProbability)
            {
                if (index < best.Length)
                    best[index] = best[index - 1];
                index--;
            }
            if (index < best.Length)
            {
                best[index] = candidate;
                count = Math.Min(count + 1, best.Length);
            }
        }
    }
}
