# Diving depths

From version 0.9.0 the mod replaces the game's test and crush depths with published figures, in every mission.
The game's files stay as they are; the change is made in memory by `mod/probe/Depths.cs`.

Navies keep real limits secret, sources disagree, and most crush depths have never been published. Read these as
the best public estimates, not facts. Both players' games use the same table, and the game no longer picks a
random crush depth for each sub, so both players get the same limits. Damage still makes the crush depth shallower.

## How the numbers are chosen

- **Test depth** is the deepest a sub is normally allowed to go. For Soviet and Russian subs it is the published
  *maximum* depth, the usual counterpart of a Western test depth, not the shallower operational depth.
- **Crush depth** is the published figure where there is one, marked "published" below. Otherwise it is worked out:
  - US: test depth x 1.5. The US Navy sets test depth at two thirds of design depth ([Wikipedia][ratio]).
  - UK: test depth x 1.75, from the Royal Navy's four sevenths (same source).
  - German design: test depth x 2, from one half (same source).
  - Soviet, Russian and Chinese: maximum depth x 1.3. This is the ratio in the Victor I figures of 1,300 ft
    never-exceed and 1,700 ft crush ([GlobalSecurity][671]).
  - Dutch: test depth x 1.5. This is our assumption.

## United States

| Sub | Test | Crush | Source for the test depth |
|---|---|---|---|
| GUPPY IIA, GUPPY III, Taiwan's GUPPY | 400 ft | 600 ft | Tench class, [Wikipedia][tench] |
| Barbel | 700 ft | 1,050 ft | [Wikipedia][barbel] |
| Nautilus | 700 ft | 1,050 ft | 210 m, [Navypedia][nautilus] |
| Skipjack | 700 ft | 1,050 ft | [Wikipedia][skipjack] |
| George Washington | 700 ft | 1,050 ft | [Wikipedia][gw], [FAS][gwfas] |
| Permit | 1,300 ft | 1,950 ft | [Wikipedia][permit] |
| Sturgeon | 1,320 ft | 1,980 ft | [Wikipedia][sturgeon] |
| Narwhal | 1,300 ft | 1,950 ft | About 400 m, [GlobalMilitary][gm] |
| Los Angeles, all flights | 950 ft | 1,475 ft, published | Tyler, *Running Critical*, and *Jane's Fighting Ships*, both through [Wikipedia][la]. Its infobox instead calls 1,480 ft the test depth |
| Seawolf | 1,600 ft | 2,400 ft | [Wikipedia][seawolf] |
| Virginia | 1,600 ft | 2,400 ft | "Allegedly around 1,600 feet"; officially only "over 800 ft", [Wikipedia][virginia] |
| Ohio | 1,300 ft | 1,950 ft | DotMod's own figure kept: officially only "over 800 ft", [Wikipedia][ohio] |

## Soviet Union and Russia

Test depths are the maximum depths given by [russianships.info][rs], except where noted.

| Sub | Test | Crush | Note |
|---|---|---|---|
| Whiskey, Zulu | 656 ft (200 m) | 853 ft | [613][r613], [611][r611] |
| Foxtrot | 919 ft (280 m) | 1,194 ft | [641][r641] |
| Romeo, Tango, Kilo | 984 ft (300 m) | 1,280 ft | [633][r633], [641B][r641b], [877][r877] |
| Juliett | 984 ft (300 m) | 1,280 ft | 240 m test and 300 m design, [Wikipedia][juliett] |
| Golf | 984 ft (300 m) | 1,280 ft | [629][r629] |
| November | 984 ft (300 m) | 1,280 ft | [627][r627]. [Wikipedia][november] has 300 to 340 m |
| Echo II | 984 ft (300 m) | 1,280 ft | [675][r675] |
| Charlie I, Charlie II | 984 ft (300 m) | 1,280 ft | [670][r670], [670M][r670m] |
| Victor I, II, III | 1,312 ft (400 m) | 1,706 ft, published for Victor I | [671][r671], [671RT][r671rt], [671RTM][r671rtm] |
| Alfa | 1,312 ft (400 m) | 1,706 ft | [705][r705]. [Wikipedia][alfa] calls the popular 1,000 m a myth |
| Papa | 1,312 ft (400 m) | 1,804 ft (550 m), published design depth | [Wikipedia][papa] |
| Yankee | 1,312 ft (400 m) | 1,706 ft | [667A][r667a] |
| Delta III, Delta IV | 1,312 ft (400 m) | 1,706 ft | [667BDR][r667bdr], [667BDRM][r667bdrm] |
| Typhoon | 1,640 ft (500 m) | 2,133 ft | [941][r941]. [Wikipedia][typhoon] has 400 m |
| Oscar | 1,640 ft (500 m) | 2,133 ft | [949A][r949]. [Wikipedia][oscar] has 600 m |
| Sierra | 1,969 ft (600 m) | 2,559 ft | [945][r945] |
| Akula | 1,969 ft (600 m) | 2,559 ft | [971][r971] |
| Yasen | 1,969 ft (600 m) | 2,559 ft | [885][r885] |
| Mike | 4,101 ft (1,250 m) | 4,921 ft (1,500 m), published | [Wikipedia][mike] |

## China

| Sub | Test | Crush | Source |
|---|---|---|---|
| Romeo, Kilo | 984 ft (300 m) | 1,280 ft | Same designs as the Soviet ones |
| Ming | 984 ft (300 m) | 1,280 ft | [Wikipedia][ming] |
| Song | 984 ft (300 m) | 1,280 ft | [Wikipedia][song] |
| Han | 984 ft (300 m) | 1,280 ft | [Wikipedia][han] |
| Xia | 984 ft (300 m) | 1,280 ft | [Wikipedia][xia] |

## United Kingdom

| Sub | Test | Crush | Source |
|---|---|---|---|
| Oberon | 650 ft | 1,138 ft | [Wikipedia][oberon] |
| Dreadnought | 755 ft (230 m) | 1,321 ft | [Navypedia][dreadnought] |
| Valiant, Churchill | 755 ft (230 m) | 1,321 ft | [Navypedia][valiant] |
| Resolution | 755 ft (230 m) | 1,321 ft | [Navypedia][resolution]. [Wikipedia][wresolution] has 275 m |
| Trafalgar | 1,125 ft (343 m) | 1,969 ft (600 m) | [Wikipedia][trafalgar] gives only 600 m, as the test depth. That is far more than the other British subs, so we take it as the crush depth and work back to the test depth |

## Others

| Sub | Test | Crush | Source |
|---|---|---|---|
| Kobben (Norway) | 590 ft (180 m) | 1,181 ft | [Wikipedia][kobben] |
| Zwaardvis (Netherlands) | 722 ft (220 m) | 1,083 ft | [Wikipedia][zwaardvis] |
| Dolfijn (Netherlands) | 984 ft (300 m) | 1,476 ft | [Navypedia][dolfijn] |
| Collins (Australia) | unchanged | unchanged | Classified; only "over 180 m" is public, [Wikipedia][collins] |

A sub that is not in the table, from another mod for example, keeps the game's own depths. The log line that
starts with `depths:` lists any such subs.

[ratio]: https://en.wikipedia.org/wiki/Test_depth
[671]: https://www.globalsecurity.org/military/world/russia/671-specs.htm
[tench]: https://en.wikipedia.org/wiki/Tench-class_submarine
[barbel]: https://en.wikipedia.org/wiki/Barbel-class_submarine
[nautilus]: https://navypedia.org/ships/usa/us_ss_nautilus.htm
[skipjack]: https://en.wikipedia.org/wiki/Skipjack-class_submarine
[gw]: https://en.wikipedia.org/wiki/George_Washington-class_submarine
[gwfas]: https://nuke.fas.org/guide/usa/slbm/ssbn-598.htm
[permit]: https://en.wikipedia.org/wiki/Permit-class_submarine
[sturgeon]: https://en.wikipedia.org/wiki/Sturgeon-class_submarine
[gm]: https://www.globalmilitary.net/rankings/deepest-submarines/
[la]: https://en.wikipedia.org/wiki/Los_Angeles-class_submarine
[seawolf]: https://en.wikipedia.org/wiki/Seawolf-class_submarine
[virginia]: https://en.wikipedia.org/wiki/Virginia-class_submarine
[ohio]: https://en.wikipedia.org/wiki/Ohio-class_submarine
[rs]: https://russianships.info/eng/submarines/
[r613]: https://russianships.info/eng/submarines/project_613.htm
[r611]: https://russianships.info/eng/submarines/project_611.htm
[r641]: https://russianships.info/eng/submarines/project_641.htm
[r633]: https://russianships.info/eng/submarines/project_633.htm
[r641b]: https://russianships.info/eng/submarines/project_641b.htm
[r877]: https://russianships.info/eng/submarines/project_877.htm
[juliett]: https://en.wikipedia.org/wiki/Juliett-class_submarine
[r629]: https://russianships.info/eng/submarines/project_629.htm
[r627]: https://russianships.info/eng/submarines/project_627.htm
[november]: https://en.wikipedia.org/wiki/November-class_submarine
[r675]: https://russianships.info/eng/submarines/project_675.htm
[r670]: https://russianships.info/eng/submarines/project_670.htm
[r670m]: https://russianships.info/eng/submarines/project_670m.htm
[r671]: https://russianships.info/eng/submarines/project_671.htm
[r671rt]: https://russianships.info/eng/submarines/project_671rt.htm
[r671rtm]: https://russianships.info/eng/submarines/project_671rtm.htm
[r705]: https://russianships.info/eng/submarines/project_705.htm
[alfa]: https://en.wikipedia.org/wiki/Alfa-class_submarine
[papa]: https://en.wikipedia.org/wiki/Papa-class_submarine
[r667a]: https://russianships.info/eng/submarines/project_667a.htm
[r667bdr]: https://russianships.info/eng/submarines/project_667bdr.htm
[r667bdrm]: https://russianships.info/eng/submarines/project_667bdrm.htm
[r941]: https://russianships.info/eng/submarines/project_941.htm
[typhoon]: https://en.wikipedia.org/wiki/Typhoon-class_submarine
[r949]: https://russianships.info/eng/submarines/project_949.htm
[oscar]: https://en.wikipedia.org/wiki/Oscar-class_submarine
[r945]: https://russianships.info/eng/submarines/project_945.htm
[r971]: https://russianships.info/eng/submarines/project_971.htm
[r885]: https://russianships.info/eng/submarines/project_885.htm
[mike]: https://en.wikipedia.org/wiki/Soviet_submarine_K-278_Komsomolets
[ming]: https://en.wikipedia.org/wiki/Type_035_submarine
[song]: https://en.wikipedia.org/wiki/Song_class
[han]: https://en.wikipedia.org/wiki/Type_091_submarine
[xia]: https://en.wikipedia.org/wiki/Type_092_submarine
[oberon]: https://en.wikipedia.org/wiki/Oberon-class_submarine
[dreadnought]: https://navypedia.org/ships/uk/brit_ss_dreadnought.htm
[valiant]: https://www.navypedia.org/ships/uk/brit_ss_valiant.htm
[resolution]: https://www.navypedia.org/ships/uk/brit_ss_resolution.htm
[wresolution]: https://en.wikipedia.org/wiki/Resolution-class_submarine
[trafalgar]: https://en.wikipedia.org/wiki/Trafalgar-class_submarine
[kobben]: https://en.wikipedia.org/wiki/Kobben-class_submarine
[zwaardvis]: https://en.wikipedia.org/wiki/Zwaardvis-class_submarine
[dolfijn]: https://navypedia.org/ships/netherlands/nl_ss_dolfijn60.htm
[collins]: https://en.wikipedia.org/wiki/Collins-class_submarine
