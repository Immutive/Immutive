# #578 の事前条件

[課題](https://github.com/Immutive/Immutive/issues/578)のうち既定の組み込みキーで重複探索と中間コピーを省く効果を、変更前に定めた対照で調べる。開始時点は main の `1f252841`。欠番の削除には #535 の反例があるため、削除の実装は変えず検索の欠番を独立に測る。利用者定義の比較、異なる順序と等価性、例外と不変性は製品の契約テストで別に検査する。

## 比較するもの

- GitHub Release の Immutive.ValueCollections 1.1.2 の nupkg（SHA-256 `41ec56c71152fee4616507d0e3c9e9470a183ed8a09ddb1811457379e5dec50e`）から取り出した net10.0 の DLL。
- 候補の Release ビルドの net10.0 DLL。測定した DLL の SHA-256 を残し、候補を修正したときは同じ手順で比較する。
- 同じ操作を直接記述した .NET 標準コレクション。ソート順は int は既定、文字列は Ordinal、等価性はともに既定。標準側には値等価性や任意の比較器間の矛盾検査を付けない。相対時間の基準は 1.1.2。

入力は 16 件と 4,096 件。キーは 0 から始まる偶数、欠番は隣の奇数。int と同じ数を表す 4 桁の 16 進大文字列を用意する。文字列は同値の別インスタンスで検索・再登録する。値は添字 + 1。固定 seed で並べ替えた同じキー列を 3 方式に使い、生成・並べ替えは測定外とする。

| 対象 | 測る操作 | 標準側 |
|---|---|---|
| ValueSortedDictionary | TryGetValue の命中・欠番、構築、SetItem で既存値を変更・新規追加 | ImmutableSortedDictionary とその Builder |
| ValueDictionaryBuilder 全 5 形式 | TryGetValue の命中・欠番 | PersistentHash は ImmutableDictionary.Builder、Hash と Frozen は Dictionary、Sorted と SortedArray は ImmutableSortedDictionary.Builder |
| SortedArray の Builder | 既に全件が入った木から Build | 同じ順序で木から容量指定した SortedList へ追加 |
| ValueSortedSet | 全件異なる入力、各値を 2 回含む入力からの構築 | ImmutableSortedSet の Builder から ToImmutable |
| Sorted の ValueSetBuilder | 空を作り全件追加、構築済みへの重複 Add | ImmutableSortedSet.Builder |
| ValueHashDictionary | SetItems で既存 16 件を変更、AddRange で同値 16 件を再登録。両方で 16 件増加、さらに大きな入力は 4,096 件増加も測る | Dictionary を 1 回複製し、入力配列を直接適用。AddRange の異値競合は拒否 |

検索と重複 Add は 1 回、SetItem は同じ初期版からの 1 変更、構築・空からの追加・Build・一括操作は表のまとまり全体を 1 回として報告する。SortedArray と Frozen の標準の検索対照はそれぞれ確定前の木・ハッシュ表を使う。成長時には容量が余る可能性があるので、Hash の最終コピー省略は既存キーだけの候補とする。既存キーしか含まない AddRange も他の対照と同じく全入力を確認する。

## 実行と判定

1. Linux の隔離した作業先で .NET 10 の Release の計測器を公開版に対して一度ビルドする。候補は DLL のみ差し替え、同じ計測器から別プロセスで使う。実行時に読み込んだ DLL を照合する。CPU 1 に固定し、単一論理 CPU を指定、階層コンパイルを無効にする。再実行時の CPU 指定は環境に合わせられるようにする。
2. 計測前に各行の正しさを検査する。全キーの値・件数、欠番と既定値、ソート順と重複、変更後の内容、元の版の維持を確認する。結果を消費し、誤りがあれば失敗する。ウォームアップは計時しない。
3. 公開版、候補、標準の順を毎回循環させ、各 9 プロセス。各プロセスで全ケースを測る。同じ行の繰り返し数は 3 方式共通。Stopwatch の経過時間と GC.GetAllocatedBytesForCurrentThread の差を回数で割る。複数の結果を同時に生かしたときの GC.GetTotalMemory(true) の差を個数で割り、割当と保持を別々に報告する。共有する入力・元の版・参照配列は差の外に置く。検索や既存 Builder の重複 Add のように新しい版を返さない行は保持の対象外。差分はプロセス中の概算であり、ピーク使用量とは区別する。
4. 全行の中央値を残す。時間は候補と 1.1.2 の中央値の差が 5% 以上で、同じ周回の比較でも 9 回中 6 回以上が同方向なら改善・悪化の目安とする。他は判断を保留する。割当や保持が増えた行、特に欠番・小入力・成長時の後退も確認する。対照間の契約差、実際のアプリケーションの処理比率やハッシュのプロセス差を含む測定の限界を明記する。製品の公開用ベンチマークとは別の経路別の比較である。

## 追試条件

初回の経過時間測定中に他のビルドと検査が並行し、特に短い検索で同じ処理の時間が大きく揺れた。最初の結果も全て残し、同一の入力、件数、繰り返し、対照、順序、判定のまま CPU 0 で 9 周を追加する。Linux x86-64 の clock_gettime(CLOCK_THREAD_CPUTIME_ID) に計時部分だけを置き換え、計測スレッドに CPU が割り当てられた時間を測る。他のスレッドでの GC、待機などを含む経過時間とは別の尺度であり、どちらか片方だけが良い場合はそれを示す。追試でも割当・保持と結果を検査する。
