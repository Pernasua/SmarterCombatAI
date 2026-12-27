# How a pawn decides

[Smarter Combat AI](../README.md) · [Observations](observation.md) · [Model architecture](model.md) · [Actions](actions.md)

RimWorld assigns the raid’s goal. Smarter Combat AI chooses what each eligible pawn does next. Follow a rifleman whose shot is blocked by a wall.

| Stage | What happens in this decision |
| --- | --- |
| [Observe](observation.md#an-enemy-behind-a-wall) | The enemy is in row 2. The wall rules out the shot. A cell with a clear angle is in movement row 3. |
| [Score](model.md#the-actor) | The actor compares the current cell with alternatives before scoring five action kinds. |
| [Choose](actions.md#read-the-action-mask) | The actor picks Move, then row 3. The mod looks up the cell in that row. |
| [Execute](actions.md#when-the-order-changes) | RimWorld handles pathfinding. Arrival or a failed path can trigger a fresh decision. |

## Who has control

[BrainDirector](../SmarterCombatAI/Control/BrainDirector.cs) checks the pawn’s settings, [duty](../SmarterCombatAI/Control/ControlTable.cs), combat state and [coverage](../SmarterCombatAI/Control/Coverage.cs). A pawn can enter combat because of a threat on the map, direct targeting or a recent exchange of attacks. The default memory for recent attacks and harm is 600 ticks.

**Combat brain** and **Mechs** enable automatic control of supported combat mechs across factions. Draft a colony mech or colonist to take over.

**Colonists** and **Colonist auto equip** are both off by default. Enable **Colonists**, then use the **Combat brain** button on a selected pawn or the checkbox in **Tactics**. That colonist can leave work or wake up when a threat appears. Enable **Colonist auto equip** separately to let them swap weapons, apparel or outfit stands during combat.

[Sheltered work](../SmarterCombatAI/Control/ShelteredWork.cs) only applies while the Combat brain controls an undrafted colonist. Inside a secure room, colonists keep working or resting. **Tactics** shows **Sheltered** and the current job. Combat options and win estimates return when the pawn resumes fighting. A breach, an enemy with a clear view or a direct threat brings them back into combat. The colonist can use interior doors but avoids closed doors leading to hostile areas. Manual orders take priority. Drafting the colonist or turning off their Combat brain removes the door restrictions.

### How a pawn gets a job

The [pawn component](../SmarterCombatAI/Control/CompBrainPawn.cs) stores the opt-in flag and current combat state. Only the flag is saved. [CombatMap](../SmarterCombatAI/Control/CombatMap.cs) keeps threat scans, shelter data and [building and item lists](../SmarterCombatAI/Observation/MapBuildingCache.cs) separate for each map. [DecisionScheduler](../SmarterCombatAI/Control/DecisionScheduler.cs) schedules decisions and checks that each order still belongs to the pawn. RimWorld calls [JobGiver_BrainIntent](../SmarterCombatAI/Control/ThinkNodes.cs) to turn the current decision into a job.

The [race patch](../Patches/SCA_BrainPawn.xml) declares the component and the Tactics tab. Its [patch operation](../SmarterCombatAI/Brain/Control/PawnDefinitionPatch.cs) follows named parents before RimWorld resolves XML inheritance. A race normally inherits both entries. If a child replaces only its component list, the patch restores the component and leaves the inherited tab alone. If the same component or tab is already present, the patch keeps one copy and preserves the order of other entries. RimWorld creates the component when it initializes the pawn.

[Separate XML patches](../Patches) add the [combat subtree](../Defs/ThinkTreeDefs/SCA_BrainControl.xml) to the mech tree. Humans use RimWorld’s `Humanlike_PostMentalState` insertion point. If a mod replaces the main tree for `Human` or `CreepJoiner` and omits that insertion point, the patch can place the combat subtree immediately before drafted work in a top-level priority list. Earlier jobs keep their priority. Undrafted colonists still use RimWorld’s emergency jobs to flee danger and find oxygen. If the pawn’s active tree has no combat hook, RimWorld keeps control and **Tactics** explains why.

### Modded equipment

[PawnArmor](../SmarterCombatAI/Observation/PawnArmor.cs) reads armor from each worn item and weights it by the body parts it covers. [WeaponDescriptions](../SmarterCombatAI/Observation/WeaponDescriptions.cs) evaluates weapons the pawn can switch to or pick up. Both use the actual item, so material, quality and other modifiers count when they change a stat. [PawnStatsCache](../SmarterCombatAI/Observation/PawnStatsCache.cs) checks equipped items for changes to identity, material, quality and hit points. When several pawns consider the same dropped weapon or outfit stand, [PawnTickCache](../SmarterCombatAI/Observation/PawnTickCache.cs) shares weapon readings for that decision batch. It clears them before orders run. Replay recording always reads the item directly.

Teammate and enemy rows count ready actions once per pawn in that batch. [Usables](../SmarterCombatAI/Observation/Usables.cs) checks pack charges, available abilities, combat drugs and CE ammo again after an order, even if the game tick has not changed.

A new item, gene or health condition can change those numbers without appearing in the training data. [Usables](../SmarterCombatAI/Observation/Usables.cs) only offers abilities and pack actions the model understands. An unfamiliar ability stays out of the action list while the pawn keeps fighting.

RimWorld classifies beam, fire and spray attacks as ranged even when they launch no projectile. The reader uses their effective range and timing. For a beam graser or a Scorcher's flame attack, it also reads base damage and penetration from the damage definition. A beam that divides a fixed total across a path has no known per-cell damage before targeting. Firefoam's extinguishing power contributes no combat damage.

### When RimWorld keeps control

[Coverage](../SmarterCombatAI/Control/Coverage.cs) checks two things separately.

- **Can Combat Brain issue orders?** An unlisted adult humanlike can qualify if it uses the standard `Pawn` class, human body and main job tree, with no extra race verbs. The component, job hook, duty and player settings still apply. Children and mutants keep their RimWorld jobs.
- **Can the model follow the fight?** A natural shot, a mounted gun or an attack from an ability can supply the [weapon and threat inputs](observation.md#special-attacks). Combat Brain can keep directing fighters around children, mutants, workers and bosses. A mod that adds an attack the model cannot read can still interrupt control. This check only considers visible hostile combatants and engaged allies who can appear as teammates.

**Tactics** shows the current cause. The game log records changes with the affected faction, pawn ID, definition and source. In developer mode, **Log coverage report** lists [all current causes](../SmarterCombatAI/Control/CoverageReport.cs) and separates skipped actions from handoffs. The source identifies the mod or DLC that defined the item or ability. Other mods can patch that definition later.

## Decision timing

A newly controlled pawn is due immediately. The [decision clock](../SmarterCombatAI/Brain/Control/DecisionClock.cs) normally schedules another decision after 30 ticks. [Combat events](../SmarterCombatAI/Control/DecisionEvents.cs) can bring that decision forward. For example, a pawn might approach burning chemfuel or regain the use of a combat ability.

The reaction delay sets the earliest tick the pawn can respond to an event. A separate switch interval protects an order it just started. A warning gives the pawn a chance to reconsider its order. The model can still decide to keep fighting where it is.

```mermaid
sequenceDiagram
    accTitle: Reaction delay and switch interval on High
    accDescr: A hit at tick 104 triggers a decision at 110. The move that started at tick 100 is protected until tick 120.
    participant C as Decision clock
    participant P as Pawn
    participant S as Switch rule
    P->>S: 100 · Start moving
    P->>C: 104 · Take a hit
    C-->>P: 110 · Reconsider after 6 ticks
    P->>S: 110 · Request an attack
    S-->>P: Keep moving
    Note over S: 120 · Switching allowed
```

[Decision timing (SVG)](diagrams/decision-timing.svg)

On High, the pawn can react to a hit after 6 ticks. The current move is protected for 20 ticks from its start. Tick 120 lifts the restriction without scheduling a decision.

The [round scheduler](../SmarterCombatAI/Brain/Control/DecisionRounds.cs) lets up to two pawns start a decision each game tick, even in large raids. The mod normally runs the model on [background CPU threads](../SmarterCombatAI/Control/ModelDecisionSource.cs). Teams take turns. Within a team the longest wait wins, with a shuffle to break ties. If two opponents decide in the same round, both see the same game state. Teammates act in separate rounds so the second can see the first pawn’s orders.

The limit spreads CPU work across ticks. A waiting pawn keeps its current intent and pending events. A [worker](../SmarterCombatAI/Control/DecisionWorker.cs) keeps its copy of the map until it finishes reading. If the pawn has been drafted, the map has closed or the decision has been replaced, the scheduler discards the result.

### Tier presets

See [Choosing a difficulty](../README.md#choosing-a-difficulty) for play examples. Every tier uses the same actor. These [presets](../SmarterCombatAI/Brain/Control/TierSettings.cs) give the limits before skill adjustments. The cell count includes the pawn’s current position.

| Tier | Enemies | Cells | Reaction (ticks) | Switch (ticks) | Execution noise | Temperature |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Low | 3 | 3 | 60 | 6 | 25% | 0.25 |
| Medium | 6 | 12 | 24 | 12 | 10% | 0.15 |
| High | 16 | 32 | 6 | 20 | 2% | 0.08 |
| Unshackled | 16 | 32 | 0 | 0 | 0% | 0 |

By default enemies follow the storyteller’s threat scale. They start at Low, reach Medium at 0.45 and High at 0.8. Allies and colonists start at High. Low hides teammate intents.

### Combat skill and traits

[BrainControl](../SmarterCombatAI/Control/BrainControl.cs) takes the higher of Shooting and Melee. It adds the effects of active traits and clamps the result to the equivalent of 0 to 20 skill points. This score only affects tactical decisions. It does not change the pawn’s actual skill levels.

| Trait | Adjustment in equivalent skill points |
| --- | --- |
| Careful shooter / Trigger-happy | +0.4 / −0.4 when Shooting is at least as high as Melee, otherwise 0 |
| Brawler | +0.6 when Melee is at least as high as Shooting, otherwise −0.6 |
| Nimble, Tough | +0.6 each |
| Wimp | −1.2 |

[TierSettings.ForPawn](../SmarterCombatAI/Brain/Control/TierSettings.cs) applies that score to the selected tier. Adjust the routine interval under **Tuning → Decision interval**. The default is 30 ticks, or half a second at normal speed. Changes within each band are linear. Timing rounds to the nearest tick.

- **Below 5**, the penalty grows as the score falls. At 0, add 18 reaction ticks, 24 ticks to the routine interval, 10 percentage points to execution noise and 0.15 to sampling temperature.
- **From 5 through 11**, use the tier’s values and the configured decision interval.
- **Above 11**, reaction delay, execution noise and temperature decrease to zero at 20. If the configured interval exceeds 30 ticks, it falls toward 30. Intervals of 30 ticks or less stay as configured.

At the default 30-tick interval, a level 16 fighter on Medium has an 11-tick reaction delay, 4.44% execution noise and a temperature of about 0.067. A level 2 fighter has a 44-tick routine interval, a 35-tick reaction delay, 16% execution noise and a temperature of 0.24. Both retain Medium’s attention, coordination and order-switch limits.

[The decision clock](../SmarterCombatAI/Brain/Control/DecisionClock.cs) makes a pawn eligible when either the interval expires or an event reaches it. The scheduler can delay the turn. [Sampling](actions.md#why-tactics-can-rank-a-different-action-first) affects the model’s choice. [Execution noise](../SmarterCombatAI/Brain/Control/ExecutionNoise.cs) can then draw a legal Continue, Idle, Move or Attack order. This draw can repeat the original order or replace an ability. It never selects a random ability.

Turning **Scale humanlike tactics with combat skill** off keeps the tier’s reaction delay, execution noise and configured interval but sets temperature to zero. **Unshackled** and brain-controlled combat mechs bypass the entire adjustment, including the custom interval. They use a 30-tick routine interval with no added event delay, sampling randomness, random order draw or switch delay.

## Build and test

Use the .NET 10 SDK. The [test project](../SmarterCombatAI.Tests/) compiles the game-independent [Brain](../SmarterCombatAI/Brain/) code and checks the bundled models. Run it from the repository root without a game installation.

```sh
dotnet test SmarterCombatAI.Tests/SmarterCombatAI.Tests.csproj -c Release
```

The [parity tests](../SmarterCombatAI.Tests/Brain/ActorParityTests.cs) replay [600 recorded decisions](../SmarterCombatAI.Tests/Data/Parity/) against the two bundled actors. Each recording includes the SHA-256 of its actor weights. Missing or mismatched recordings fail the test. The Workshop package excludes test data.

The [core project](../SmarterCombatAI/SmarterCombatAI.csproj) builds without a game installation. [GameReferences.props](../GameReferences.props) restores RimWorld 1.7.5028 and Harmony 3.0.0-rc.7 from NuGet for compilation.

```sh
dotnet build SmarterCombatAI/SmarterCombatAI.csproj -c Release
```

To compile against an installed game, pass `-p:RimWorldManagedPath="/path/to/RimWorld"` and `-p:HarmonyAssembliesPath="/path/to/Harmony/1.7/Assemblies"`. Each path overrides its own NuGet reference.

### RimWorld integration

[CombatMap](../SmarterCombatAI/Control/CombatMap.cs) listens for buildings and doors through RimWorld's map events. [MapPatches](../SmarterCombatAI/Control/MapPatches.cs) handles changes that those events miss, including a thing moving between cells without despawning. The [replay interval patch](../SmarterCombatAI/Replay/ReplayHooks.cs) runs only while recording. It leaves the game method unchanged and logs a warning if it cannot identify a single tick interval clamp.

When updating RimWorld, check the typed `UnsafeAccessor` declarations against the new game assembly. They depend on private member names and signatures. Three other cases use cached Harmony delegates. [Weapon placement](../SmarterCombatAI/Observation/WeaponOrders.cs) and [outfit stands](../SmarterCombatAI/Observation/GearOrders.cs) need private game checks to preview an order. [Target validation](../SmarterCombatAI/Observation/UsableQueries.cs) calls specific base implementations to avoid UI messages and checks against the wrong map.

### Combat Extended

The [adapter](../SmarterCombatAI.CE/) calls CE directly. [LoadFolders.xml](../LoadFolders.xml) loads it when `CETeam.CombatExtended` is active. The core has no CE dependency. If CE is enabled and the adapter fails to load, RimWorld keeps control.

[Weapon stats](../SmarterCombatAI.CE/WeaponStats.cs) use the gun's current aim mode for teammates and enemies. The attack options show how warmup, sustained damage and accuracy change in each available mode. A weapon that keeps RimWorld's own ranged attack, such as a Tesseron's beam, uses the single snapshot slot.

Build the full solution with a reference from a matching [CE 1.7 build](https://github.com/CombatExtended-Continued/CombatExtended/tree/6903f44584c671de0e7c82fe2e06ea434471c9cf). Use the compiler output under `Source/CombatExtended/obj/Release/ref/` or that build’s runtime assembly. The DLL under CE’s `Source/packages/` targets an older game.

When upgrading CE, verify both [projectile hooks](../SmarterCombatAI.CE/Integration.cs). Ordinary rounds pass through `ProjectileCE.Launch`. Instant shots use the origin passed to `RayCast`.

Check the [reload guard](../SmarterCombatAI.CE/Ammo.cs) against `CompAmmoUser.TryStartReload`. CE can unload a gun before checking its private `_lastReloadJobTick`. A typed accessor lets the mod refuse a second order before changing the selected shell. Test partial and full magazines, alternate shells and a reload interrupted in the same tick.

```sh
dotnet build SmarterCombatAI.sln -c Release \
  -p:CombatExtendedReference="/path/to/CombatExtended.dll"
```

The full build also accepts `.rimworld-harness/references/CombatExtended.dll` at the repository root. Each project copies its DLL to the mod folder automatically. Build both projects together after changing the CE interface. Keep `LoadFolders.xml` at the mod root.

| Mod file | Loaded for |
|---|---|
| `Assemblies/SmarterCombatAI.dll` | All games |
| `Compat/CE/Assemblies/SmarterCombatAI.CE.dll` | Combat Extended |

CE supplies its own runtime. Leave the reference DLL out of the package.

To check the build, enable only one copy of Smarter Combat AI, restart RimWorld and check the model in settings. Watch **Crossfire** and inspect a pawn in **Tactics**. Use [Dump observation](observation.md#comparing-a-dump-with-the-simulator) to check the inputs behind a decision.

### Checking a bug report

The startup log prints `[SmarterCombatAI] Build` followed by the core DLL’s module ID. Compare it with `header.scaBuildId` in a [combat replay](../SmarterCombatAI/Replay/LiveCombatReplay.cs) to check that the recording came from the same build. The replay also identifies the model separately.

If RimWorld cannot calculate a shot’s aim or cover chances during recording, the first failure produces a warning. The replay records the total in `outcome.shotReportFailures`. Older replays lack these fields.

For tools that export a replay, `LiveCombatReplay.FinishAndWaitForPath` returns the completed archive path or `null` if recording was inactive. Write failures reach the caller. A `TimeoutException` after 30 seconds ends the wait while the writer continues in the background.
