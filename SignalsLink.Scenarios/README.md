# SignalsLink.Scenarios

Run the Czech handbook checks from the solution directory with PowerShell, .NET 10,
Python 3.10+ and a local Vintage Story 1.22 installation.

```powershell
.\SignalsLink.Scenarios\Run-Handbook.ps1
```

The runner discovers the selected tests before starting the servers. The bar counts
completed tests across profiles, not estimated time. The active line shows the current
test and elapsed time. Completed lines include the result and test duration.
Build and server output goes to separate profile logs in `obj/runs/<id>` alongside
the TRX files. The last line links to that run's offline HTML report (Ctrl+click in
Windows Terminal). A full run also updates `obj/handbook.html`.

Use `-CoreOnly` to skip optional mods or `-Filter 'FullyQualifiedName~WoodScenarios'`
for a targeted VSTest run. Neither replaces the full report. The runner tries all
selected profiles and returns a nonzero exit code for failures or missing results.
No publishing is needed.

## Reading the results

The console summary combines all profiles. Its elapsed time runs from the first TRX
start to the last finish, including gaps.
The standalone HTML file works offline. Select an area or a slow test to see individual cases,
their parameters and linked handbook examples. Search ignores case and diacritics.
The examples count covers the current Czech pages and is separate from the number of cases.

In Visual Studio, rebuild SignalsLink.Scenarios and group Test Explorer by Traits.
Use Oblast for subject, Typ for Atlas versus syntax, and Profil for the build profile.
A normal build discovers core tests. Optional tests need their corresponding profile.
To rebuild an HTML report from a saved full run without starting a server, use its folder.

```powershell
$run = Get-ChildItem SignalsLink.Scenarios/obj/runs -Directory | Sort-Object LastWriteTime -Descending | Select-Object -First 1
python -B SignalsLink.Scenarios/coverage_report.py "$run/core.trx" "$run/extras.trx" "$run/wood.trx" --require-all
```

## Profiles

- Core uses the game, Signals and SignalsLink. The syntax tests also read the Czech pages
  of SignalsMachines, SignalsTubes, SignalsLink.EP and SignalsLink.YTT.
- `-p:ScenarioExtras=true` runs AddonScenarios and TrainScenarios with the local builds
  of SignalsMachines, SignalsTubes and SignalsLink.YTT plus Yang Transport, its dependencies
  and OrekiWoof's Beehives.
- `-p:ScenarioWood=true` runs WoodScenarios separately. Immersive Woodworking disables
  vanilla firewood and tannin recipes. Keep the two optional profiles separate.

Defaults are `VINTAGE_STORY=C:\VintageStory\1.22`,
`ScenarioMods=C:\VintageStory\1.22Data\Mods` and
`SignalsZip=C:\VintageStory\1.22Data\Mods\signals_v0.3.6-rc2.zip`.
Set those environment variables for other paths. The csproj lists exact archive names.
Use the complete Signals zip with signals.dll at its root. The game and test must load the same build.
Atlas stages the build in a temporary world and verifies the loaded assemblies.

For one scenario, use Test Explorer or run a filtered test.

```powershell
dotnet test SignalsLink.Scenarios -m:1 -p:SkipModPublish=true -p:SkipPublishCopy=true --filter FullyQualifiedName~RuleScenarios --logger "trx;LogFileName=rules.trx" --results-directory SignalsLink.Scenarios/obj
python SignalsLink.Scenarios/coverage_report.py SignalsLink.Scenarios/obj/rules.trx
```

## Adding a test

Atlas normally shares a server within a class. ScenarioSite allocates separate work areas
in a loaded chunk. Clean up moving entities and nearby active docks. Use FreshWorld when
the case must start with a new calendar, player or save. Time advances in the press and
oven tests simulate waiting in the same machine cycle.

Use `Read("fold-id/2")` for the second paper in a fold. The default is the first.
Existing tests also use `Paper(page, section, number)`. Each reads the Czech VTML using
the same conversion as the copy button. Keep expected effects independent of that text.
Use `Read(id, partial: true)` if only a subset is exercised.

The report pairs each selected block with its xUnit outcome and the SHA-256 digest of
the entire Czech page. SYNTAX means copy and parse, HANDBOOK checks the effect on a
server, PROBE means a partial check. A test may exercise multiple papers. All of them
receive the outcome of that test. Tests without a marker, including setup failures and
prose examples, are listed alongside other tests in the scenario view. Supply disjoint TRX files from the same revision.
Any changed Czech page invalidates its recorded results. Rerun after changing code or mods.

## Limits

- The report counts individual sl-code examples. It also lists other checks including
  doors, the evening light, the entity sensor, wall chute, radio and pile guides.
  It does not certify every paragraph, diagram, translation or client interaction.
- The mill test uses a joined player to apply and copy a parchment and grind manually.
  Most scenarios place blocks, set inventories, attach wires and apply papers via server APIs.
  Heat, tool wear, charged devices, a prepared chopper and stationary convoy membership
  are fixture inputs. The tests do not play through crafting all components or driving trains.
- The press, oven and tannin tests advance game time. The anvil tests check delivery
  and selected recipe. The crafting machine tests check the grid and withdrawal of
  a prepared product. They do not simulate forging or a full powered crafting cycle.
- The negation regression intentionally checks the entire scoped inventory, including
  output conditions on the target. An exact tin code selects tin from mixed ingots.
