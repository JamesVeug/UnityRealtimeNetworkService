# CLAUDE.md

Shared network code for the user's multiplayer mods (BepInEx plugins for Unity games). `README.md` says what is here, how a mod uses it, and the rules for changes: read it first. This repository is always worked on as a submodule inside a mod's repository (`TOTS_Multiplayer`, `ATS_Multiplayer`); it has no solution and does not build alone.

- **It knows no game.** Never add a game's type, name or path. If a change needs one, it belongs in the mod.
- **A change here is a change to every mod that carries it.** After editing, build the mod you are in, then the other one (each compiles this code against its own game), and say which were run in their game and which only compiled.
- The three library projects are C# 7.3 and may call only what every game's UniTask has with the same signature (README, Rules for changes).
- No `Directory.Build.props` here, ever: the carrying mod's supplies `GameManaged` and `UnityModulesVersion` (`Game.props`).
- Commit here first, then move the submodule's commit forward in the mod and commit that. Push this repository before pushing a mod that points at a new commit of it.
- The packet pipeline, sequencing and the join handshake's rule are described in the Tales of the Shire mod's `CLAUDE.md` (Architecture) and its `docs/systems/` pages 02 to 07, which predate this repository and still name the old paths in places.
