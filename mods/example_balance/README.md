# example_balance

A worked example of a data mod (M9-T4). A mod mirrors the shape of `data/` and is stacked on
top of it: an entry whose `id` already exists REPLACES that def, a new `id` ADDS one. That is
why a balance mod can be three lines rather than a fork of the whole roster.

Enable it with:

    dotnet run --project sim/SimCli -- validate --mods example_balance

Loading a mod changes `GameData.DataChecksum`, which the multiplayer handshake compares. That is
deliberate: modded data plays only with identical mods, and the mismatch message names the
offending side rather than letting the match start and desync ten minutes in.
