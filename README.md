# WarfareTweaks

Give vanilla and modded weapons effects from Therzie's Warfare, and turn Warfare's throwing axes into repairable weapons. In multiplayer, the server sets the effects for everyone.

![Viper knife tooltip showing Adrenaline and Haste](https://i.ibb.co/N6ZLy8Y7/Screenshot-2026-06-24-184847.png)

*Viper restores stamina on the fifth hit against the same target and grants Haste on the sixth.*

![Skystrike greatbow tooltip showing Piercer and Pinning](https://i.ibb.co/kgmDQSVG/Screenshot-2026-06-24-185713.png)

*Skystrike shows how long its Pinning effect lasts.*

![Flint knife tooltip showing four configured Warfare effects](https://i.ibb.co/SbnSmMk/Screenshot-2026-06-24-183426.png)

*A vanilla flint knife can carry Adrenaline, Haste, Vampirism and Bleeding together.*

![Quality 4 silver throwing axe with 250 durability](https://i.ibb.co/gLxtDJCw/Screenshot-2026-06-24-183644.png)

*Throwing a silver axe uses durability. You keep the axe and can repair it.*

## Getting started

Install WarfareTweaks and Warfare with your mod manager. For multiplayer, install them on the host or dedicated server and on each player's client.

- **Throwing axes** fly faster and more accurately as your Axes skill rises. You can upgrade all six Warfare throwing axes at the Forge of Potential with the idol for their tier. If you have an old stack, leave one inventory slot free to equip a single axe.
- **Scythes** use vanilla skills too. The dual scythe uses Axes and the vampiric scythe uses Polearms.
- **Bleeding and Burning** damage scales with the hit that triggered the effect. Multiple hitboxes on a creature count as one target for Chain Lightning.

## Configure weapon effects

Launch the game or server once to create `BepInEx/config/WarfareTweaks.yml`. To give the flint knife Haste, add `KnifeFlint: 1.4` under `haste` → `prefabs` and save. Hit the same target six times within six seconds to gain 40% extra movement speed.

## Compatibility

- **WarfareFireAndIce** adds its own effects to the ones you can assign.
- **Epic Loot** can enchant eligible throwing axes. **Jewelcrafting** can add sockets to individual axes and respects its socket blacklist.
- **DataForge** can set a custom Forge of Potential idol for a throwing axe. WarfareTweaks uses that cost when one is set.
- **SecondaryAttacks** follow-up damage is excluded from direct-hit effects when its integration is available. **CaptainValheim** shield hits can count toward the attacking weapon's effects.

[Default weapon effects and YAML examples](https://github.com/sighsorry1029/WarfareTweaks/blob/main/Resources/Defaults/WarfareTweaks.yml)
