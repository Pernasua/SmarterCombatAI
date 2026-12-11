# Smarter Combat AI

Smarter Combat AI uses a machine learning model to guide pawns in **RimWorld 1.7**. They can take cover, switch targets, use psycasts and carry downed allies to safety.

The model runs offline on your CPU. Raiders, allies and enemy combat mechanoids use it by default. You choose which of your colonists and mechs use it.

## Try a fight

1. Install [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077). Use the Workshop copy of Smarter Combat AI or place this repository in `RimWorld/Mods/SmarterCombatAI`. The mod includes the DLL and automatically loads the newest compatible bundled model.
2. Enable one copy after Harmony, then restart. If you use **Combat Extended**, load it before Smarter Combat AI. CE support is experimental.
3. Save your colony. Open **Options → Mod settings → Smarter Combat AI → Demo Scenes** and pick **Crossfire**. Choose **Watch** to see the AI fight or **Play** to lead either side.

Select a pawn and open **Tactics** to see its current order, other choices and its side’s estimated chance of winning. **Pin** keeps the panel open.

To try it with a colonist, enable **Colonists** in settings and **Combat brain for this pawn** in Tactics. Draft the pawn to take over.

## [RimWorld Combat Simulator](https://github.com/Pernasua/rimworld-combat-ml)

The combat models were trained in this simulator. You can replay battles tick by tick, compare tactics on the same map, or train your own AI.

[How decisions work](docs/README.md) · [Model architecture](docs/model.md) · [Build and test](docs/README.md#build-and-test) · [MIT license](LICENSE)
