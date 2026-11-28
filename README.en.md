[JP](README.md) | **EN**

# Spend Me Maybe

Spend Me Maybe is a Dalamud plugin that shows how many of your selected FFXIV currencies and items you have. Use it to track progress toward an exchange or run a saved command by clicking an icon.

## Installation

1. Add the following URL to **Custom Plugin Repositories** in Dalamud settings.

   ```text
   https://raw.githubusercontent.com/minasis-min/Minasis-Dalamud-Plugins/main/pluginmaster.json
   ```

2. Install **Spend Me Maybe** from the plugin installer.
3. Run `/spendmemaybe` to open settings. Use 「貨幣を追加」 (Add Items) to select what to display.
4. Go to 「レイアウト → 配置」 (Layout → Placement) and use **Demo** to position the overlay. Turn off Demo to run commands by clicking icons.

You can also right-click the overlay to open settings.

Expand the settings sidebar and use Language to switch between English and Japanese.

## Features

- Shows icons and counts for currencies and items. You can show names, show icons only, or put counts on either side. In a vertical layout with counts on the left, the icons line up in one column.
- Sets per-item rules to show or hide an item or change its text color at a count threshold.
- Customizes item order, layout direction, icon size, font, text size and outline, spacing, and background opacity.
- Left-clicks run the saved commands for that item. Right-clicks open its settings.
- Copies commands for Teleporter or Lifestream from the Teleport list's right-click menu.
- Hides the overlay while logged out or in cutscenes. Saves settings automatically.

## Adding and Tracking Items

| What to track | How to add or use it |
| --- | --- |
| Gil, company seals, and tomestones | Select the currency from 「通貨リスト」 (Currency List). Set the text color to change when you reach a threshold. |
| Bicolor gemstones and scrips | Select them from the Currency List. Set the item to appear only when you have enough for an exchange. |
| Medicines, meals, aetheryte tickets, and dark matter | Enter part of the item's name in the selected display language under 「名前で検索」 (Search by Name). Set the item to appear at or below a threshold as a restock reminder. |
| Key items such as Wondrous Tails | Search for a term such as `Wondrous Tails` in English or `空想帳` in Japanese. Set the item to appear when the count is at least 1 and enable the icon-only option. |

Counts cover the current character's currencies, regular items in their bags (NQ and HQ), and key items. Retainer inventories and chocobo saddlebags are excluded.

## Command Examples

In 「貨幣設定」 (Tracked Items), select the item and enter the command under 「クリック」 (On Click). Turn off Demo and left-click the icon to run it.

| Command | Action |
| --- | --- |
| `/echo Check the exchange vendor` | Print a message in your own chat to test the click action |
| `/tp リムサ・ロミンサ` | Teleport via Teleporter. Substitute a destination name accepted by your setup. |
| `/li tp リムサ・ロミンサ` | Teleport via Lifestream. Substitute a destination name accepted by your setup. |
| `/snd run "Macro Name"` | Run a macro saved in Something Need Doing |

Enable the corresponding plugin before using its commands. You can enter up to five commands, one per line. Add `<wait.3>` at the end of a line to wait three seconds after sending it. Supported waits range from 1 to 60 seconds. [Usage](USAGE.md)

To launch an exchange automation plugin, enter its launch command. If you use Plugin Collections, you can switch to a profile, wait five seconds, and then launch the plugin.

```text
/xlenablecollection "ex.profile" <wait.5>
/exampleplugin
```

If your setup supports `/xltoggleprofile`, you can also toggle a profile's current state.

```text
/xltoggleprofile ex.profile <wait.5>
/exampleplugin
```

Replace `ex.profile` with your profile name and `/exampleplugin` with the launch command you use.

## License

[MIT](LICENSE). The bundled UI library has its own [MIT license](vendor/MinasisUI/LICENSE).
