# [Meitou Client] Player Outpost NPCs (Fork)

**v0.0.42 · Meitou Client 0.64.0 · API 11 · Single player**

An unofficial C# port by lolulile of [mxork's Player Outpost NPCs](https://github.com/mxork/kenshi-PlayerOutpostNPCs).

This plugin allows NPC squads to move into buildings at your own outposts, including shopkeepers, bartenders, guards and other residents.

Originally developed for personal use while migrating from RE_Kenshi to Meitou Client.

## Download / ダウンロード

**[Download the latest release / 最新版をダウンロード](https://github.com/lolulile/PlayerOutpostNPCs-Meitou-Fork/releases/latest)**

Download `PlayerOutpostNPCs-Meitou-Fork-vX.X.X.zip` from Assets. No compilation is required.

Assetsから `PlayerOutpostNPCs-Meitou-Fork-vX.X.X.zip` をダウンロードしてください。
ご自身でビルドする必要はありません。

## Installation

1. Download and extract the installation ZIP.
2. Copy the `PlayerOutpostNPCs_Meitou_Fork` folder into your Kenshi `mods` directory.
3. Enable the mod in Meitou Launcher.

RE_Kenshi and the original plugin are not required.

## Usage

Select a completed building at your outpost and choose **Add resident**.
Select a faction, squad and interior layout.

Choose **NONE** to keep existing furniture.

**Selecting an interior preset removes existing furniture. This cannot be undone by evicting the residents.**

The Resident AI button and debug logging are disabled by default.

## Save Compatibility

This plugin supports existing saves created with the original RE_Kenshi version.
Compatibility in the opposite direction has also been tested.

Please back up your saves before switching clients.

## Differences from the original

- Designed specifically for Meitou Client.
- Some NPC behaviour and AI processing may differ due to differences between the two game clients.
- Experimental features such as Town squads, standalone ownership transfer and outdoor work extensions are not included.
- Pending squad regeneration information is specific to the Meitou version.

## 日本語

[mxork氏のPlayer Outpost NPCs](https://steamcommunity.com/sharedfiles/filedetails/?id=3852227314)をMeitou Client向けに移植した非公式版です。

プレイヤー拠点の建物に商人、バーテンダー、衛兵などのNPC部隊を入居させることができます。

自分のMOD環境をRE_KenshiからMeitou Clientに移行するために作成しました。

## 導入方法

1. Releasesから導入用ZIPをダウンロードして展開します。
2. `PlayerOutpostNPCs_Meitou_Fork` フォルダーをKenshiの `mods` フォルダーにコピーします。
3. Meitou Launcherで本MODを有効にします。

RE_Kenshiおよび原作プラグインは不要です。

## 使用方法

プレイヤー拠点の完成済みの建物を選択し、「入居者を追加」を押します。
入居させる派閥・部隊・内装プリセットを選択してください。

既存の家具を残したい場合は **NONE** を選択してください。

**内装プリセットを選択すると既存の家具が撤去されます。退去させても元の家具は復元されません。**

入居者AIボタンおよびデバッグログは初期設定でOFFです。

## セーブデータの互換性

RE_Kenshi版でNPCを入居させた既存セーブデータの引き継ぎに対応しています。
逆方向の互換性についても動作確認を行っています。

クライアントを切り替える前にセーブデータのバックアップを推奨します。

## RE_Kenshi版との違い

- Meitou Client専用です。
- ゲーム本体の処理が異なるため、一部のNPCの挙動やAI処理が異なる場合があります。
- 町所属部隊、設備単体の所有権譲渡、屋外作業の拡張など、原作の実験的機能は含まれていません。
- 部隊の再生成待ちに関する情報はMeitou版独自のものです。

## Build / ビルド（開発者向け）

Use .NET SDK 11.0.101 and the Windows x64 release of Meitou Client 0.64.0. From the repository root, run the following command to build the plugin and check loading through ModHost.

.NET SDK 11.0.101 と Meitou Client 0.64.0 の Windows x64 版を使用します。リポジトリ直下で次のコマンドを実行すると、ビルドと ModHost の読み込み試験を行います。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Build-Test.ps1
```

The script uses the launcher's InstallFolder and checks the five reference DLLs. For a separate installation, append `-MeitouDir` followed by the folder containing MeitouClient.dll.

ランチャーの InstallFolder を参照し、対象版の DLL 5点を照合します。手動配置の場合は `-MeitouDir` で MeitouClient.dll のあるフォルダーを指定してください。

Output / 出力先

`artifacts/PlayerOutpostNPCs_Meitou_Fork/`

## Credits

- Original mod and implementation: mxork
- Unofficial Meitou Client port: lolulile
- [Original GitHub repository](https://github.com/mxork/kenshi-PlayerOutpostNPCs)
- [Original Steam Workshop page](https://steamcommunity.com/sharedfiles/filedetails/?id=3852227314)

## License

GNU General Public License v3.0

See [LICENSE](LICENSE) and [NOTICE.txt](NOTICE.txt).
