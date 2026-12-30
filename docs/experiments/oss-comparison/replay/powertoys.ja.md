# PowerToys の初回と訂正を再生する

[固定表](../pins.csv) の第一親と統合コミットを含む PowerToys のローカルリポジトリを使う。取得元に書き込まず、外部に提出しない。実験専用の新しいコピーを各群・各時点で用意する。Git の属性に従い、Windows の C# が CRLF に展開される場合がある。無関係のファイルを含む開発中の作業コピーは使わない。

```bash
# このディレクトリから。ツリーを読み取って再生した Git blob の内容を検証する
for pr in 49854 50846 51353 51928; do
    for arm in A B A2 B2; do
        if test -f "$pr-$arm.json"; then
            python3 -B replay.py "$POWERTOYS" "$pr" "$arm" || exit 1
        fi
    done
done

# 例。親 e753ec51 の新しい作業コピーで予備 B を再生する
python3 -B replay.py "$DISPOSABLE" 49854 B --apply
git -C "$DISPOSABLE" add -N -- src
git -C "$DISPOSABLE" diff --numstat HEAD
```

A2・B2 は訂正後の最終提出。初回の上に重ねず、必ず同じ第一親に直接適用する。追試は [公開パーサーと計算](../pjudge/portable/README.ja.md)、[設定](../pjudge/model/README.ja.md)、[11月の補助検査](../pjudge/51928/README.ja.md)、[Windows 再開手順](../pjudge/acceptance.ja.md) を参照。

## 保持しているもの

[Umbraco と同じ形式](README.ja.md) で、削除対象は行位置と行数、既存の行・部分文字列は親のファイルの行やバイト範囲から再構成する。B のパッケージ参照先は上流のワークツリーと同じ親ディレクトリにある実験専用 feed。初期導入に使ったパッケージの作り方と版は [導入手順](../adoption.ja.md) と [再現手順](../run-umbraco.ja.md) に従う。

- 上流の原本、マージ後のコード、画像、テスト素材、パッケージ、実行ファイル、TRX はここに含めない。再生後のファイルでは元の権利表示を保持する。新規 C# にも課題元の規約に沿う定型表示を親から参照している。これらは実験用の自作変更で、上流や Microsoft の作成・承認を示すものではない。再配布用の成果物には使用しない。
- 各試行の対象ファイルについて、親ツリーから復元した内容の SHA-256 を照合し、一時コピーで適用して `git diff --binary --abbrev=7 HEAD` と `git diff --numstat HEAD` が提出確定時の記録に一致することを確認した。全 13 回。初回 8 件の延べ 85 ファイル、訂正 5 件の延べ 57 ファイル。Git オブジェクトの同一性を検査しており、作業ファイルの物理的な改行まで同一とは限らない。
- 挿入行に CR が含まれる版では JSON がその CR を保持し、スクリプトが LF を加える。既存の `ImageResizerUI.csproj` では元の CRLF に揃えた追加 1 行を Git の既定空白検査が警告した。上流の改行規約を保ち、検査結果のために提出を編集していない。新しいファイルの追跡には `git add -N` を使った。実際の採点は凍結時の実装コピーで行った。

初回 A・B と訂正を混ぜない。[実装量、試行時間と差分](../power-effort.ja.md) を参照。
