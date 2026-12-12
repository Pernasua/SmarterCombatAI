# Smarter Combat AI

Smarter Combat AI uses **machine learning** to guide pawns in **RimWorld 1.7**. A neural network trained in simulated battles decides when to take cover, switch targets, use psycasts or carry downed allies to safety.

The model runs offline on your CPU. Raiders, allies and combat mechs use it by default. You choose which colonists use it.

[Try a fight](#try-a-fight) · [Difficulty](#choosing-a-difficulty) · [Benchmarks](#raid-benchmarks) · [Decisions](#how-a-pawn-decides) · [Architecture](#model-architecture) · [Training](#how-the-models-learned) · [Mod compatibility](#compatibility-with-other-mods)

## Try a fight

1. Install [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077). Use the Workshop copy of Smarter Combat AI or place this repository in `RimWorld/Mods/SmarterCombatAI`. The mod includes the DLL and automatically loads the newest compatible bundled model.
2. Enable one copy after Harmony, then restart. If you use **Combat Extended**, load it before Smarter Combat AI. CE support is experimental.
3. **Main Menu → Options → Mod settings → Smarter Combat AI → Demo Scenes**. Pick **Crossfire**. Choose **Watch** to see the AI fight or **Play** to lead either side.

Select a pawn and open **Tactics** to see its current order, other choices and its side’s estimated chance of winning. **Pin** keeps the panel open.

- **Mechs** applies to all supported combat mechs, including yours. Leave **Combat brain** and **Mechs** on.
- **Colonists** lets you choose who fights automatically. Turn on **Combat brain for this pawn** in each colonist’s Tactics tab.

Draft a colonist or mech to take over. Undraft to resume automatic control.

## Choosing a difficulty

Start with **Medium** for smarter raids that give you time to respond. In **Mod settings → Smarter Combat AI → General → Tactical tier**, set **Enemies** separately from **Colonists and allies**. Enemies default to **Auto**. Colonists and allies default to **High**.

The same trained model runs at every tier. The settings change what a pawn considers, how quickly it reacts and how often it makes mistakes. Imagine one of your colonists steps out of cover.

| Tier | What to expect |
| --- | --- |
| **Auto** | Follows the storyteller’s threat scale. Peaceful and Community builder use Low, Adventure story uses Medium, and Strive to survive or higher uses High. Auto never picks Unshackled. |
| **Low** | Enemies may miss the opening. They react slowly, focus on a few targets and positions, and can’t see their teammates’ intended actions. |
| **Medium** | Enemies can coordinate and look for a better angle. They still hesitate and make mistakes, giving you time to get back behind cover. |
| **High** | Enemies notice openings faster and consider more targets and positions. They make fewer mistakes and tend to stick with an order once chosen. |
| **Unshackled** | Enemies can switch orders at their next decision without an extra delay. They choose the model’s preferred action without added randomness. They can still misjudge the fight. |

By default, Shooting, Melee and traits affect how quickly and reliably humanlike pawns act. A veteran can react faster than a rookie at the same tier. **Combat mechs always use Unshackled** while the brain controls them. See the [exact tier settings](docs/README.md#tier-presets) for the numbers.

## How a pawn decides

RimWorld sets the raid’s objective. The neural network chooses how each pawn pursues it. Suppose a wall blocks a rifleman’s shot. Moving four cells north would open a clear firing angle but put the rifleman in a turret’s line of fire. The model can weigh that move against staying in cover or switching targets.

For each decision, the mod builds a [snapshot of the fight](docs/observation.md) from the acting pawn’s perspective.

| What the model sees | Examples |
| --- | --- |
| The pawn | Injuries, bleeding, mobility, shield energy, armor from apparel and the current order |
| Weapons | Range, accuracy at different distances, damage, armor penetration, warmup and cooldown |
| Up to 15 teammates and 16 enemies | Positions, health, equipment, who is aiming at the pawn and whether an ally is in the line of fire |
| Up to 16 structures and 8 hazards | Doors, walls, turret coverage, incoming explosions, fire and smoke |
| The current cell and up to 31 alternatives | Travel time, cover, exposure, hit chances and distance to the objective |
| Up to 8 abilities, items or commands | Available targets, charges, cooldowns, effects and up to 32 candidate cells |

The model chooses among five [action types](docs/actions.md). It can **continue** the current order, **idle** in place, **move** to a cell, **attack** a target or **use** an ability, item or command. Commands include changing gear, tending wounds and operating turrets.

An **action mask** rules out unavailable choices, including the blocked shot. If the rifleman chooses to move, RimWorld handles pathfinding. Reaching the destination, losing the target or taking a hit can trigger another decision.

## Model architecture

Each decision model pairs two networks. The [actor](SmarterCombatAI/Brain/ActorInference.cs) chooses orders. The [win predictor](SmarterCombatAI/Brain/WinPredictor.cs) estimates the chance that the selected pawn’s side will win. Its estimate appears in Tactics and never feeds into the actor.

![The actor compares movement and ability cells to score actions. The predictor reads the same battlefield independently to estimate the chance of winning.](docs/diagrams/architecture.svg)

| Transformer architecture | Actor | Win predictor |
| --- | ---: | ---: |
| Battlefield encoder blocks | 3 | 2 |
| Attention heads per block | 4 | 4 |
| Embedding dimensions | 160 | 128 |
| Feed-forward hidden units per block | 384 | 256 |
| Hidden activation | SiLU | SiLU |
| Normalization | LayerNorm | LayerNorm |
| Output | Action scores | Win probability (sigmoid) |

The actor uses **cross-attention** to relate each destination to the battlefield and **self-attention** to compare movement options with one another. It combines four vectors representing the battlefield, current cell, movement options and ability targets into a single 160-dimensional vector. From this it scores the action type and the choices that go with it, such as a target and attack mode.

### Bundled v6.0 models

| Model specification | [Vanilla Gear](Models/brain_vanilla_v4/model.json) | [Combat Extended Gear](Models/brain_ce_v4/model.json) |
| --- | ---: | ---: |
| Input schema | [`v4_gear` v12](Models/brain_vanilla_v4/schema.json) | [`v4_ce_gear` v13](Models/brain_ce_v4/schema.json) |
| Input features per decision | 7,417 | 8,019 |
| Action mask entries | 893 | 973 |
| Actor parameters | 2,155,917 | 2,164,557 |
| Win predictor parameters | 510,406 | 516,806 |

Combat Extended adds ammunition, reload and suppression information. Its actor has four attack modes per target (aimed shot, snapshot, suppressive fire and melee) compared with two in vanilla (primary and melee). Across 40 target slots, that accounts for the 80 extra [action mask entries](docs/actions.md#read-the-action-mask).

The mod runs inference in C# on .NET 10 using [vectorized CPU operations](SmarterCombatAI/Brain/NetworkMath.cs). The weights stay fixed while you play.

## [RimWorld Combat Simulator](https://github.com/Pernasua/rimworld-combat-ml)

The combat AI was built from scratch for RimWorld and trained in this standalone simulator. You can replay battles tick by tick, compare tactics on the same map, or train your own AI.

### How the models learned

The v6.0 actors started with **behavior cloning**. They learned from earlier RimWorld models and examples of multi-step tasks such as changing equipment. **Reinforcement learning** then let them improve through simulated battles against a mix of opponents, including earlier versions of themselves. Rewards accounted for the outcome, allied casualties and role-specific goals such as protecting a base.

The C++ trainer uses MLX and [Ordered Policy Optimization (OPO)](https://arxiv.org/abs/2611.08936), a variant of Proximal Policy Optimization (PPO). During training, a **critic** estimates future reward across 51 bins to guide policy updates. A separate training step fits the win predictor to simulated battle outcomes.

Three v6.0 training stages recorded **13,736,996 pawn decisions** and **19,647 completed battles**. The two vanilla stages contributed 7,181,502 decisions and the final Combat Extended stage contributed 6,555,494. These figures exclude earlier training runs.

## Raid benchmarks

The AI runs on the **CPU**. In the seven-raider test, the game averaged **0.76 ms per simulation tick** with the combat brain on. With two large raids at once, it averaged **7.67 ms**. At normal speed, RimWorld aims for 60 ticks per second, which leaves about **16.67 ms** for each tick.

| Raid size | Combat brain | Raiders | Average | Median | 95th percentile |
| --- | --- | ---: | ---: | ---: | ---: |
| Small, 600 points | Off | 7 | 0.33 ms | 0.19 ms | 0.62 ms |
| Small, 600 points | On | 7 | 0.76 ms | 0.28 ms | 2.21 ms |
| Large, 2 × 9,000 points | Off | 214 | 3.03 ms | 2.52 ms | 5.55 ms |
| Large, 2 × 9,000 points | On | 210 | 7.67 ms | 7.01 ms | 12.39 ms |

Lower is faster. The 95th percentile shows how long the slower ticks took. For example, 95% of ticks in the large raid with the brain on finished in 12.39 ms or less. Individual ticks can take longer.

**Test setup.** [Release build 1aeb916](https://github.com/Pernasua/SmarterCombatAI/commit/1aeb916eb8ecd0ee0b6daddadc610176fc9a0a6a), RimWorld 1.7, Vanilla Gear v6.0, Intel Core i7-11700K, 32 GB RAM. Each row is one run on a fresh, flat 250 × 250 test map with three colonists. The mod stayed loaded in both modes. The two large runs used the same raid points and spawned slightly different groups.

Each run timed 600 simulation ticks after 120 warmup ticks. These timings exclude raid setup and rendering. Large bases, other mods and faster game speeds can change how smoothly your colony runs.

## Compatibility with other mods

Modded gear works through RimWorld’s live stats. The model can compare two coats made of different materials or judge a new weapon by its range, damage and firing speed. Material and quality matter whenever they change those stats.

An unfamiliar item, gene, health condition or ability no longer switches off the AI. The model skips abilities it can’t use. New mechanics may need dedicated support, as [Combat Extended](docs/README.md#combat-extended) does.

[Unsupported combatants](SmarterCombatAI/Control/Coverage.cs), such as a new race or a mutant, can still return a pawn or its side to RimWorld’s regular AI. Check **Tactics** for the reason.

[Decision timing](docs/README.md#decision-timing) · [Network internals and evaluation](docs/model.md) · [Build and test](docs/README.md#build-and-test) · [MIT license](LICENSE)
