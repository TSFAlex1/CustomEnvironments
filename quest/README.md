# Custom Environments (Quest)

Native Quest port of the PC mod. Same file formats; see [../docs/QUEST.md](../docs/QUEST.md) for install steps,
what was tested (compiled only; never run on a headset) and how to build.

- `src/core`, `include/core`: format, animator, mesh, loader (engine independent, checked against the C# code)
- `src/game`, `include/game`: Unity/game side (materials, scene, mirrors, hiding, settings page)
- `src/main.cpp`: mod entry and the three hooks
- `scripts/build-all.ps1`: build and package both versions into `../dist`
- `tests/host`: host test that compares the C++ core with the C# one (`run.ps1`)
