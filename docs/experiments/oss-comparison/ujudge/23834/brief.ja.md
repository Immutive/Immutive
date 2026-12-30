# SQL コマンドと接続の待ち時間を分離する

Umbraco 19 では、接続確立に許す時間を長くしても、短くしても、SQL コマンドの待ち時間に影響させない。接続文字列の Connect Timeout、Connection Timeout、Timeout は接続にだけ用いる。非推奨だった流用をやめ、流用した旨の起動時の警告とトレースも出さない。

接続文字列の Command Timeout は、指定がなければプロバイダーの既定、指定があれば無制限を含めプロバイダーが解釈した値を維持する。Umbraco 側で上書きしない場合は NPoco の CommandTimeout を 0 に保つ。実効タイムアウトは実際に使われる値を反映する。Umbraco:CMS:Global:DatabaseCommandTimeout 等による明示的な上書きは既存の優先順位を保つ。接続文字列をプロセス全体に保持しない。公開契約と他の DB 動作は変えない。廃止する内部処理のテストは変更後の仕様に合わせてよい。
