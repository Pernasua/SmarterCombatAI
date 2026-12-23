# From a score to a game order

[Decision loop](README.md) · [Observations](observation.md) · [Model architecture](model.md)

The actor chooses an **action kind**, then fills in the arguments for that kind. A move needs a destination. An attack needs a target and a way to attack it. Splitting the decision lets the same model handle different weapons, maps and numbers of pawns.

| Kind | Arguments | Request |
| --- | --- | --- |
| Continue | None | Keep the current intent. |
| Idle | None | Hold position. A turret operator stays at the post. |
| Move | Candidate row | Go to the cell in that row. |
| Attack | Target and verb, scored as a pair | Use that attack mode against that target. |
| Use ability | Usable row, first target, optional destination | Perform a supported command, including psycasts, item use, tending, carrying, gear changes and turret orders. |

## Read the action mask

Each nonzero byte enables one option. Ranges are zero-based and inclusive. A **usable** is an ability, item or command in one of the eight ability rows. Each usable has its own set of targets and destinations.

| Region | Vanilla Gear | CE Gear | Shape |
| --- | ---: | ---: | --- |
| Kind | 0 to 4 | 0 to 4 | 5 |
| Move | 5 to 36 | 5 to 36 | 32 |
| Attack | 37 to 116 | 37 to 196 | 40 × 2 or 40 × 4 |
| Usable | 117 to 124 | 197 to 204 | 8 |
| First target | 125 to 636 | 205 to 716 | 8 × 64 |
| Destination | 637 to 892 | 717 to 972 | 8 × 32 |

[ActionMasks](../SmarterCombatAI/Observation/ActionMasks.cs) always permits Continue. A stunned pawn that could otherwise act can only continue or idle. Move row 0 represents the current cell. Other rows must respect the pawn’s duty area.

### The blocked shot

In the [rifleman example](observation.md#an-enemy-behind-a-wall), E occupies `enemy[2]`. Attack slots 0 to 15 identify enemies, 16 to 31 structures and 32 to 39 ground targets. A **verb** is one way to attack. [ActionSlots](../SmarterCombatAI/Brain/Control/ActionSlots.cs) puts each target’s verbs next to one another.

```text
mask index = attack offset + target slot × verbs per target + verb slot

Vanilla    37 + 2 × 2 + 0 = 41     primary      melee
CE         37 + 2 × 4 + 0 = 45     aimed shot   snapshot   suppress fire   melee
```

[AttackMask](../SmarterCombatAI/Observation/AttackMask.cs) checks whether the weapon can fire from the pawn’s current position. The wall disables the vanilla primary shot at byte 41. Melee has a separate check for whether the pawn can reach the target. Attack stays available if any pair is legal.

### Why a legal destination can disappear

An ability’s first target can be self (0), a teammate (1 to 15), an enemy (16 to 31) or an ability cell (32 to 63). Its optional destination is an ability cell (0 to 31). The model scores destinations conditional on the first target, but all first targets for one ability share a destination mask.

Suppose a command can take three different targets to two cells. The game allows five pairs.

| First target | Cell 1 | Cell 2 |
| --- | :---: | :---: |
| A | Allowed | Allowed |
| B | Allowed | Allowed |
| C | Blocked | Allowed |

Offering both cells to all three targets would allow the impossible C → 1. [ChooseDestinations](../SmarterCombatAI/Brain/Observation/UseAbilityMask.cs) tries each target’s destination set and counts the pairs it can safely expose. Both cells with A and B give **four pairs**. Cell 2 alone with A, B and C gives three. The first set wins, so C → 2 drops out. Sharing the mask costs 96 bytes per usable instead of 2,048.

## Why Tactics can rank a different action first

[Live selection](../SmarterCombatAI/Brain/ActorInference.cs) chooses at each branch. At zero temperature it picks the highest legal score, breaking ties by slot order. At positive temperatures it samples from a softmax over legal scores. Lower temperatures favor the higher scores.

[Tactics](../SmarterCombatAI/Brain/ActorInspection.cs) ranks **complete actions** by multiplying probabilities along each path. Here are illustrative scores for the rifleman in greedy mode.

```mermaid
flowchart LR
    accTitle: Why the pawn chooses A while Continue ranks first
    accDescr: Move wins the first choice at 60 percent. A wins half of that, or 30 percent overall. Continue has the highest complete probability at 35 percent.
    kind["Action kind"] -->|60%| move["Move"]
    kind --->|35%| keep["Continue · ranked first"]
    kind --->|5%| idle["Idle"]
    move -->|50%| a["Row 3 · A · 30% · chosen"]
    move -->|30%| b["Row 1 · 18%"]
    move -->|15%| c["Row 2 · 9%"]
    move -->|5%| here["Row 0 · here · 3%"]
    classDef chosen fill:#d9f1e7,stroke:#22735f,color:#103e34,stroke-width:2px
    classDef ranked fill:#ffedcc,stroke:#a56c21,color:#623b0a,stroke-width:2px
    class move,a chosen
    class keep ranked
```

[Action probabilities (SVG)](diagrams/action-probabilities.svg)

Move wins the first choice, then A wins the second. The complete move gets 60% × 50% = 30%, which puts it below Continue. In greedy mode the percentages come from the unscaled softmax and describe preferences. The choice is deterministic.

The panel takes up to four complete actions, then [groups moves](../SmarterCombatAI/Brain/TacticalSummary.cs) with identical descriptions. In this example those four actions total 92%. Expand the details to see individual destinations.

## When the order changes

After inspection, [execution noise](../SmarterCombatAI/Brain/Control/ExecutionNoise.cs) can replace the chosen action with a uniform draw from legal Continue, Idle, moves and attack pairs. It can replace an ability but never draws one as the replacement.

[ActionResolver](../SmarterCombatAI/Control/ActionResolver.cs) resolves the indices against the same observation. Row 3 might mean a different cell next time. [DecisionScheduler](../SmarterCombatAI/Control/DecisionScheduler.cs) can refuse a new intent during the [switch interval](README.md#decision-timing), except when leaving a manned turret. Commands go through [UseOrders](../SmarterCombatAI/Control/UseOrders.cs), where live game checks can still fail.
