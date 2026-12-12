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

**Combat brain** and **Mechs** enable automatic control of supported combat mechs across factions. **Colonists** applies only to colonists you select in Tactics. They can leave work or wake up when a threat appears. Draft a colony mech or colonist to take over.

### Modded equipment

[PawnReader](../SmarterCombatAI/Observation/PawnReader.cs) reads armor from each worn item and weights it by the body parts it covers. [WeaponDescriptions](../SmarterCombatAI/Observation/WeaponDescriptions.cs) evaluates weapons the pawn can switch to or pick up. Both use the actual item, so material, quality and other modifiers count when they change a stat. The model receives the resulting numbers.

A new item, gene or health condition can change those numbers without appearing in the training data. [Usables](../SmarterCombatAI/Observation/Usables.cs) only offers abilities and pack actions the model understands. An unfamiliar ability stays out of the action list while the pawn keeps fighting.

Unsupported races, mutants and non-adult humanlikes can still trigger fallback for a pawn or side. Supported animals can be targets while RimWorld controls them. Check **Tactics** to see why a pawn is sitting out.

## Decision timing

A newly controlled pawn is due immediately. The [decision clock](../SmarterCombatAI/Brain/Control/DecisionClock.cs) normally schedules another decision after 30 ticks. Events can bring it forward. The reaction delay sets the earliest tick the pawn can respond to an event. A separate switch interval protects an order it just started.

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

The [scheduler](../SmarterCombatAI/Brain/Control/DecisionRounds.cs) lets up to two pawns start a decision each game tick, even in large raids. The mod normally runs the model on [background CPU threads](../SmarterCombatAI/Control/DecisionSources.cs). Teams take turns. Within a team the longest wait wins, with a shuffle to break ties. If two opponents decide in the same round, both see the same game state. Teammates act in separate rounds so the second can see the first pawn’s orders.

The limit spreads CPU work across ticks. A waiting pawn keeps its current intent and pending events. The director checks for player orders and live targets again before applying an order.

### Tier presets

See [Choosing a difficulty](../README.md#choosing-a-difficulty) for play examples. Every tier uses the same actor. These [presets](../SmarterCombatAI/Brain/Control/TierSettings.cs) give the limits before skill adjustments. The cell count includes the pawn’s current position.

| Tier | Enemies | Cells | Reaction (ticks) | Switch (ticks) | Execution noise | Temperature |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Low | 3 | 3 | 60 | 6 | 25% | 0.25 |
| Medium | 6 | 12 | 24 | 12 | 10% | 0.15 |
| High | 16 | 32 | 6 | 20 | 2% | 0.08 |
| Unshackled | 16 | 32 | 0 | 0 | 0% | 0 |

By default enemies follow the storyteller’s threat scale. They start at Low, reach Medium at 0.45 and High at 0.8. Allies and colonists start at High. Low hides teammate intents.

[Human proficiency](../SmarterCombatAI/Control/BrainControl.cs) uses the higher of Shooting and Melee, adjusted for traits. It changes reaction time, decision frequency, noise and [sampling temperature](actions.md#why-tactics-can-rank-a-different-action-first). Turning skill scaling off sets temperature to zero and retains the tier’s execution noise. Combat mechanoids always use Unshackled.

## Build and test

Use the .NET 10 SDK. The [test project](../SmarterCombatAI.Tests/) compiles the game-independent [Brain](../SmarterCombatAI/Brain/) code and checks the bundled models. Run it from the repository root without a game installation.

```sh
dotnet test SmarterCombatAI.Tests/SmarterCombatAI.Tests.csproj
```

The [core](../SmarterCombatAI/SmarterCombatAI.csproj) needs RimWorld 1.7 and Harmony. Build it alone for vanilla development.

```sh
dotnet build SmarterCombatAI/SmarterCombatAI.csproj -c Release \
  -p:RimWorldManagedPath="/path/to/RimWorld" \
  -p:HarmonyAssembliesPath="/path/to/Harmony/1.7/Assemblies"
```

### Combat Extended

The [adapter](../SmarterCombatAI.CE/) calls CE directly. [LoadFolders.xml](../LoadFolders.xml) loads it when `CETeam.CombatExtended` is active. The core has no CE dependency. If CE is enabled and the adapter fails to load, RimWorld keeps control.

Build the full solution with a reference from a matching [CE 1.7 build](https://github.com/CombatExtended-Continued/CombatExtended/tree/6903f44584c671de0e7c82fe2e06ea434471c9cf). Use the compiler output under `Source/CombatExtended/obj/Release/ref/` or that build’s runtime assembly. The DLL under CE’s `Source/packages/` targets an older game.

When upgrading CE, check the reload guard in [Ammo.cs](../SmarterCombatAI.CE/Ammo.cs). CE keeps the last reload tick private. A .NET `UnsafeAccessor` reads that field so checking available orders never starts a reload.

```sh
dotnet build SmarterCombatAI.sln -c Release \
  -p:RimWorldManagedPath="/path/to/RimWorld" \
  -p:HarmonyAssembliesPath="/path/to/Harmony/1.7/Assemblies" \
  -p:CombatExtendedReference="/path/to/CombatExtended.dll"
```

Keep `LoadFolders.xml` at the mod root. Copy each Release DLL from its project’s `bin/Release/net10.0/` folder to the matching path.

| Mod file | Loaded for |
|---|---|
| `Assemblies/SmarterCombatAI.dll` | All games |
| `Compat/CE/Assemblies/SmarterCombatAI.CE.dll` | Combat Extended |

CE supplies its own runtime. Leave the reference DLL out of the package.

To check the build, enable only one copy of Smarter Combat AI, restart RimWorld and check the model in settings. Watch **Crossfire** and inspect a pawn in **Tactics**. Use [Dump observation](observation.md#comparing-a-dump-with-the-simulator) to check the inputs behind a decision.
