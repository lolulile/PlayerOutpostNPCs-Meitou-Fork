# [Meitou Client] Player Outpost NPCs (Fork)

**v0.0.41 · Meitou Client 0.57.0 · API 11 · Single player**

An unofficial C# port by lolulile of [mxork’s Player Outpost NPCs](https://github.com/mxork/kenshi-PlayerOutpostNPCs). Invite NPC squads to live and trade in buildings at your own outposts. RE_Kenshi and the original plugin are not required.

## Installation and use

When upgrading from a development build, disable Lolu_PlayerOutpostNPCs_Meitou before enabling this one. The plugin ID has changed. Check your settings after switching.

開発版から移行する場合は旧版 Lolu_PlayerOutpostNPCs_Meitou を無効にしてから本版を有効にしてください。プラグインIDの変更に伴い、移行後に設定をご確認ください。

1. Close Meitou Client and back up your save.
2. Copy the entire `PlayerOutpostNPCs_Meitou_Fork` folder into the `mods` directory of the Kenshi installation selected in Meitou Launcher.
3. Enable the mod in the launcher. Select a completed building at your outpost and choose **Add resident**. Check the receiving faction before confirming.
4. Choose **NONE** to keep existing furniture. **Selecting an interior preset removes existing furniture.** Eviction returns ownership and removes the residents, preset furnishings and shop stock. It cannot undo furniture replacement.

The optional Resident AI button and debug logging are off by default. This port does not include the experimental Town squads, standalone ownership transfer or outdoor work options. Back up your original save before switching clients. Pending squad regeneration is specific to the Meitou port.

## 日本語

[原作のWorkshopページ](https://steamcommunity.com/sharedfiles/filedetails/?id=3852227314)で公開されているmxork氏のMODをMeitou Client向けに移植した非公式版です。プレイヤー拠点の建物に商人や衛兵などのNPC部隊を入居させることができます。シングルプレイ用です。RE_Kenshiおよび原作プラグインは不要です。

1. ゲームを終了してセーブをバックアップします。
2. Meitou Launcherで指定したKenshiフォルダーの `mods` に `PlayerOutpostNPCs_Meitou_Fork` フォルダーをそのままコピーします。
3. ランチャーで有効にし、自拠点の完成済み建物を選択して「入居者を追加」を押します。確定前に所有権の移転先を確認してください。
4. 家具を残す場合は「NONE」を選びます。**内装プリセットを選ぶと既存の家具が撤去されます。** 退去すると所有権が戻り、住人・追加内装・販売商品が撤去されます。プリセットで置き換えた元の家具は復元されません。

「入居者AI」とデバッグログは初期設定でOFFです。原作の実験的機能のうち、町所属部隊、設備単体の所有権譲渡、屋外作業の拡張は含みません。クライアントを切り替える前に元のセーブを保管してください。再生成待ちの情報はMeitou版独自のものです。

Source and build instructions / ソースとビルド手順 — Source-v0.0.41.zip (README.md)
GNU GPL v3 — LICENSE / NOTICE.txt
