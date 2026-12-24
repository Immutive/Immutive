# Visual Studio で未保存の編集を検査する

[公開済みの 1.0.0-alpha.1](https://github.com/Immutive/Immutive/releases/tag/immutability/v1.0.0-alpha.1) で、保存や再ビルドをせずに Visual Studio のエラー一覧が編集に追随した。[2026-12-24 の実行記録](https://github.com/Immutive/Immutive/actions/runs/51557371256/job/159343807029)は Windows Server 2022 の Visual Studio 2022 17.14.37930.15、C# 13、`net8.0` を使用した。

検査対象 nupkg の SHA-256 は `e3053cdfd6fdd928181d2295a9531833272049390d23f4b7cd4270eacc0c5b1c`。`Models.cs` の4行目を `[Immutable] sealed record Sample(ImmutableArray<int> Values);` とし、`Values` の型だけを変更する。

| 確認時刻（JST） | `Values` の宣言型 | エラー一覧の実測 |
|---|---|---|
| 18:41:03 | `ImmutableArray<int>` | 警告なし |
| 18:41:10 | `int[]` | IMM001 `Sample contains mutable state at Sample.Values (array int[])` |
| 18:41:16 | `IReadOnlyList<int>` | IMM002 `Sample contains state whose immutability is unknown at Sample.Values (unverified type IReadOnlyList<int>)` |
| 18:41:23 | `ImmutableArray<int>` | 警告なし |

警告はどちらも `Warning (active)`、プロジェクトは `Sample`、対象は `Models.cs` の4行目。ディスク上のファイルは最初の状態を維持した。別のプロジェクトでの CLI ビルドも同じ順に変化し、警告はどちらも4行27列を指した。表の時刻は複数回の照合を経て確認した時刻であり、診断の表示にかかる時間を測定したものではない。

## 再実行

英語表示の Visual Studio 2022 17.14、.NET SDK 10.0.405 と 9.0.x、.NET 8 ターゲットパックを備えた一時的な Windows 環境を使う。実行前に対象の `Immutive.Immutability` の nupkg とその SHA-256 を検証する。製品ディレクトリで PowerShell の変数 `$package` に絶対パスを設定し、次を実行する。

```powershell
powershell.exe -NoProfile -NonInteractive -STA -ExecutionPolicy Bypass -File .\experiments\hosts\visualstudio\probe.ps1 -Package $package
```

[検査スクリプト](probe.ps1) はパッケージ内の nuspec から ID と版を読み、`1.0.0-alpha.N` と `1.0.0-beta.N` を受け付ける。一時フィードと空のキャッシュを使い、復元した nupkg の SHA-256 が入力と一致することを確認する。

- CLI は SDK 10.0.405 で4通りをそれぞれビルドし、警告 ID、メッセージ、4行27列の位置を照合する。
- Visual Studio は SDK 9.0.x を指定した別のソリューションを開く。IDE 側のプロジェクトはビルドせず、メモリ上で編集する。テキスト、未保存状態、ディスク上のファイルを照合する。Windows UI Automation でエラー一覧の件数と各診断行を読み取る。ID、メッセージ、重大度、プロジェクト、ファイル、行番号を同じ行で照合し、4回連続で期待した状態になれば次の編集に進む。

エラー一覧の検査からは、エディターの波線の表示位置、コード修正機能、別の IDE や別バージョンでの動作は判断できない。
