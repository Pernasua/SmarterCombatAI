# Smarter Combat AI

A combat mod for **RimWorld 1.7**. When a shot is blocked, a raider can move for a better angle, switch targets or hold position. A trained model makes that choice on your CPU. RimWorld still directs the raid.

Raiders, allies and enemy combat mechanoids use the AI by default. Your colonists and mechs are opt-in.

## Try a fight

1. Install [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077). Use the Workshop copy of Smarter Combat AI or place this repository in `RimWorld/Mods/SmarterCombatAI`. The mod includes the DLL and automatically loads the newest compatible bundled model.
2. Enable one copy after Harmony, then restart. If you use **Combat Extended**, load it before Smarter Combat AI. CE support is experimental.
3. Save your colony. Open **Options → Mod settings → Smarter Combat AI → Demo Scenes** and watch **Crossfire**.

Select a pawn and open **Tactics** to see its current order, other choices and its side’s estimated chance of winning. **Pin** keeps the panel open.

To try it with a colonist, enable **Colonists** in settings and **Combat brain for this pawn** in Tactics. Draft the pawn to take over.

[How decisions work](docs/README.md) · [Model architecture](docs/model.md) · [Build and test](docs/README.md#build-and-test) · [MIT license](LICENSE)
