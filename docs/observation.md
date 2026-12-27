# What a pawn sees

[Decision loop](README.md) · [Model architecture](model.md) · [Actions](actions.md)

For each decision, [ObservationBuilder](../SmarterCombatAI/Observation/ObservationBuilder.cs) describes the fight from one pawn’s position. Each row describes a pawn, an object, a location or part of the fight. The model gets numbers, a **token mask** marking which rows exist, and an **action mask** marking which choices the pawn can make.

## An enemy behind a wall

Suppose a rifleman **P** has a hostile pawn **E** eight cells east. The wall blocks the shot. Cell **A** offers a clear angle. Only the relevant pawns are shown.

![A wall blocks the shot from P to E. Moving four cells north to A opens a clear diagonal shot.](diagrams/line-of-sight.svg)

| Question | Lookup | Value |
| --- | --- | --- |
| Does the model know about E? | `token_mask[19 + 2]` | **1** |
| Can P fire its primary weapon at E? | `action_mask[37 + 2 × 2 + 0]` | **0** |
| Can P move to A? | `action_mask[5 + 3]` | **1** |

The actor can use E’s position when comparing destinations even though it cannot choose that shot. Reaching A signals the decision clock. By then E may have moved, gone down or changed rows.

## Row layout

Each entry is **maximum rows × floats per row**. The two default [schemas](../Models/) define the field names, offsets, transforms and action slots. All indices start at zero.

| Family | [Vanilla Gear](../Models/brain_vanilla_v4/schema.json) | [CE Gear](../Models/brain_ce_v4/schema.json) | Examples |
| --- | ---: | ---: | --- |
| `self` | 1 × 90 | 1 × 101 | Health, stance, current intent, equipment |
| `context` | 1 × 37 | 1 × 37 | Role, objective, fight clock, relative strength |
| `verb` | 2 × 23 | 4 × 37 | Attack mode, range, warmup, damage |
| `teammate` | 15 × 92 | 15 × 99 | Position, health, weapon, known intent |
| `enemy` | 16 × 89 | 16 × 100 | Cover and hit chance both ways, allies in the line of fire |
| `structure` | 16 × 41 | 16 × 44 | Doors, turrets, power, path blockers |
| `hazard` | 8 × 27 | 8 × 27 | Incoming explosives, fire, smoke, shields |
| `cell_target` | 8 × 9 | 8 × 9 | Ground shots and pawns in the blast radius |
| `candidate` | 32 × 42 | 32 × 46 | Movement destinations, travel cost, exposure |
| `ability` | 8 × 49 | 8 × 53 | Abilities, items and commands |
| `ability_cell` | 32 × 55 | 32 × 55 | Spatial targets and destinations for commands |
| **Features** | **7,417** | **8,019** | 32-bit floats |
| **Token mask** | **139** | **141** | One byte per row |
| **[Action mask](actions.md#read-the-action-mask)** | **893** | **973** | One byte per option |

### Decode one field

In Vanilla Gear, enemy rows start at float 1,553. Each row has 89 floats. The first field, `pos`, starts at offset 0, so E’s position begins at **1,731** (`1553 + 2 × 89`).

[RowWriter](../SmarterCombatAI/Brain/Observation/RowWriter.cs) turns the offset of eight cells east into five values. The scale for this field is 0.025.

```text
                 offset × scale     log(1 + distance)     unit direction
raw (8, 0)  →    0.20     0.00            2.1972            1.00    0.00
```

At the pawn’s current cell all five position values are zero. The token mask distinguishes that cell from an empty row.

For other fields, the schema’s `transform` tells you how to reproduce the numbers in a dump.

| Transform | Values written |
| --- | --- |
| `linear` | Raw value times the field scale |
| `log1p` | Natural log of `1 + max(value, 0) × scale`. The product rounds to float32 before the log. |
| `ticks` | The same log transform plus a flag for positive time remaining |
| `flag`, `one_hot`, `multi_hot` | A single 0 or 1, one selected column or several selected columns. Index −1 leaves a one-hot field all zero. |

## What fits in the frame

[DecisionContext](../SmarterCombatAI/Observation/DecisionContext.cs) sorts teammates by distance, excluding prisoners and the deciding pawn. Teammates include allied humanlikes, combat mechs and other allies engaged in the fight. The pawn knows a teammate’s intent only when the AI controls that teammate and the tier allows sharing.

RimWorld's `HostileTo` determines hostility for each pair of pawns. Fog, psychological invisibility and peaceful, unengaged colony animals or worker mechs can exclude an enemy. A blocked shot alone does not. Active threats come first, including a shambler that can still fight while crawling. Other downed pawns follow. Thing ID breaks distance ties. Standing counts include pawns beyond the row limits, while health share uses the retained rows.

### Special attacks

The [weapon reader](../SmarterCombatAI/Observation/PawnReader.cs) uses the equipped weapon or a natural attack first. A pawn with no ordinary ranged attack can still have a mounted gun or an ability that launches a projectile. Those attacks contribute range, damage, penetration, timing and hit chance. RimWorld fires an independent gun itself. The model cannot aim it as a second primary weapon.

The shipped Gear models receive these summaries and a count of ready abilities. For example, a devourer has a melee attack and a leap. Its leap can contribute to the count even though the job belongs to the creature. A shambler uses its mutant attacks, including when it was raised from a creature that previously fired spines.

The [DLC layouts](../SmarterCombatAI/Observation/Families/NativeAttackFields.cs) for future models add separate enemy fields for mounted guns, innate shots, sprays, jumps, pulses and roars. They distinguish a devourer digesting an ally from one ready to leap, report hypnosis and flight, and show how many times a cultist can still refuse death. They also report how many reinforcements a war queen can release and how many charges an apocriton has left to revive mechs. The current weights use the original Gear layouts. A new model must train on the additional fields before it can use them.

With Vanilla Factions Expanded - Insectoids 2, the ready count includes the Patriarch's burrow calls and the Fuelmite, Gigamite and Hellbeetle sprays. The DLC layouts also read the sprays' live cast ranges and cooldowns, including Combat Extended adjustments. The game runs the attacks and spawns reinforcements. The model sees the new insects when they enter the fight. It has no timer for the next wave from a burrow.

### Incoming fire and movement

The self row points toward the origin of the last [hostile shot](../SmarterCombatAI/Observation/IncomingFire.cs) aimed at this pawn for 300 ticks. This includes Combat Extended projectiles and instant shots. Friendly fire and shots aimed at a cell do not replace that direction.

Both the game thread and background workers use [TravelCosts](../SmarterCombatAI/Brain/Observation/TravelCosts.cs) to calculate movement costs and [CandidateRanking](../SmarterCombatAI/Observation/CandidateRanking.cs) to order cells. [CombatReachability](../SmarterCombatAI/Observation/CombatReachability.cs) shares route checks for ordinary pawns with the same faction and race. Door and building changes clear those results.

[CandidateStage](../SmarterCombatAI/Observation/CandidateStage.cs) reserves row 0 for the pawn’s cell. It considers standable cells within 900 ticks of travel, excluding cells outside the duty area or occupied by another standing pawn. Generators rank cells for cover, firing lines, crossfire, retreat and other purposes. They take turns adding distinct cells up to their quotas and the [tier limit](README.md#tier-presets). This leaves room for a firing angle like A even when several nearby cells offer good cover.

A movement candidate, a ground shot and an ability target can point to the same map cell. Each has its own row because travel cost, blast radius and spell targeting answer different questions.

## Explosives

The [hazard rows](../SmarterCombatAI/Observation/Families/HazardFamily.cs) include the blast radius and time to detonation. A grenade in flight has both travel time and a delay after impact. Once it lands, only the remaining fuse time counts. [Combat Extended](../SmarterCombatAI.CE/Observations.cs) supplies its own projectile timers.

Ground items and buildings with a lit fuse also appear here. A pawn can recognize a dangerous item even if it cannot shoot it.

## Combat Extended armor

The [CE adapter](../SmarterCombatAI.CE/Observations.cs) reads each covered body part once for sharp, blunt and heat protection. The [armor profile](../SmarterCombatAI/Brain/Observation/CeArmorProfile.cs) keeps the individual sharp and blunt ratings. Each matchup uses those ratings before averaging by coverage, so a heavily protected torso cannot hide a gap elsewhere.

During play, [PawnTickCache](../SmarterCombatAI/Observation/PawnTickCache.cs) reuses slow stats for up to 30 ticks. It checks equipment, apparel condition and health on each new snapshot. Ammo, firing mode and suppression stay current. Previewing an outfit uses a separate profile. Replay recording bypasses the cross-tick cache.

## How a live fight maps to training

The model expects the same inputs in a colony that it saw in simulated fights. Some come from the map, others from settings.

| Input | Live interpretation |
| --- | --- |
| Role and objective | With buildings belonging to the map owner, hostile factions attack and the others defend. The objective is the center of those buildings at fight start. In a skirmish the objective is the nearest standing enemy, if any. |
| Seat | Training paired defenders with the colonist seat and attackers and skirmishers with the raider seat. The input preserves those pairings. [ControlTable](../SmarterCombatAI/Control/ControlTable.cs) separately determines who can take control. |
| Clock | [FightClock](../SmarterCombatAI/Observation/FightClock.cs) checks for threats every 30 ticks and ends the fight after 2,500 quiet ticks by default. The model sees a 40,000-tick raid or 10,800-tick skirmish horizon. [Elapsed time](../SmarterCombatAI/Brain/Observation/FightHorizon.cs) stops at 12,000 ticks or one tick before the horizon, whichever comes first. This keeps a long raid within the training range. |
| Raid progress | The game tracks time until withdrawal and damage to the colony. The model gets the furthest progress toward each trigger across attacking groups, or zero in a skirmish. |
| Role weights | [Defaults](../SmarterCombatAI/Brain/Observation/RewardDials.cs) for lives, base protection and spite are (0.50, 0.25, 0) for defenders, (0.08, 0, 0.30) for attackers and (0.08, 0, 0) for skirmishers. Changing them changes the input to the trained model. |
| Unused signals | VIP value, objective carrying, scenario high-value tags and allowed-area features stay zero. Move and melee checks still enforce duty boundaries. |

### Comparing a dump with the simulator

In developer mode, choose **Smarter Combat AI → Dump observation** and click the pawn. [ObservationDebug](../SmarterCombatAI/Observation/ObservationDebug.cs) writes `Config/SmarterCombatAI/observations/obs_<tick>_<pawn>.json`. The builder reuses its frame, so compare the saved tick and pawn before comparing row numbers.

1. Match each row by subject. A nearer enemy can push the same pawn into a different slot.
2. Compare `raw` with `written`. A null raw value means the writer skipped a field. A zero in the token mask means the entire row was absent.
3. Check the action mask against the same frame. For the rifleman, look at token 21, shot 41 and move 8.

[Schema binding](../SmarterCombatAI/Brain/Observation/SchemaBinding.cs) rejects a required field without a producer when the builder is created.

When raw values differ, check live game rules first. RimWorld uses the larger of door and grid costs where the simulator adds them. Unique weapons can change burst counts, Ideology can restrict drug use, and equally distant hazards can appear in a different order. The [travel flood](../SmarterCombatAI/Observation/TravelFlood.cs) also omits some pathfinder costs, so a candidate’s travel estimate can differ from the eventual route.
