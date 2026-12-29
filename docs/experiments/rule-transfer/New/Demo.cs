using System.Text.Json;

internal sealed record View(Detail Kind, int Bytes, Question Q, Result R, Invoice[]? Low, Invoice[]? High);

internal static class Demo
{
    public static void Write(string file, Dictionary<(string id,string rule), List<View>> cases, Rule old,
        Func<string,int> oldCount)
    {
        var scenarios = new List<object>();
        Add("batch", "NoFlag", "フラグを外す", "1万円以上で、1日以上超過した件数",
            "旧版ではフラグのない明細を数えませんでした。保存方法を「条件の組合せ」に変えると、新しい件数まで分かります。");
        Add("batch", "Cases", "同名のプロパティ", "1万円以上・2日以上超過・フラグありの件数",
            "呼び出す式は同じです。Late の中だけが Days > 0 から Days > 1 に変わりました。旧版の1件をそのまま使えるでしょうか。");
        Add("batch", "Revised", "金額と日数を変更", "2万円以上で、2日以上超過した件数",
            "フラグを外し、金額と超過日数も変更。旧条件に届かなかった明細の一部は、今回も対象外と分かります。");
        Add("wide", "WithCap", "上限を追加", "旧版の条件を満たし、5万円未満の件数",
            "旧版で該当した2件だけが候補です。5万円ちょうどの明細は新版から外れます。");
        Add("batch", "Rewritten", "同じ意味に書き換え", "フラグあり・1日以上超過・9,999円超の件数",
            "Where を挟んで条件の順序や不等号を変えました。金額も日数も整数です。");
        Add("batch", "AtLeastOne", "1件でもある？", "1万円以上で1日以上超過した明細はある？",
            "旧版で1件でも該当していれば、フラグを外してもその明細は該当します。件数が確定しなくても答えは出ます。");
        if (cases.ContainsKey(("spread","Revised")))
        {
            Add("cluster", "Revised", "100万行・集中", "2万円以上で、2日以上超過した件数",
                "候補4,096行を先頭に集めました。1ページは256行です。次の例と件数も内容も同じです。");
            Add("spread", "Revised", "100万行・分散", "2万円以上で、2日以上超過した件数",
                "同じ4,096行を全3,907ページに散らしました。「ページ別」から「少数派の位置も」に切り替えてみてください。");
        }
        Add("batch", "Revised", "元データを更新", "2万円以上で、2日以上超過した件数",
            "旧記録は v17 のものです。新版が必要とする入力は v18 で、どの行が変わったか分かりません。", true);

        void Add(string id, string rule, string label, string newRule, string description, bool stale = false)
        {
            var plans = cases[(id,rule)].Select(v =>
            {
                var r = v.R;
                string name = v.Kind switch {
                    Detail.Total => "合計件数のみ", Detail.Joint => "条件の組合せ",
                    Detail.Pages => "ページ別", _ => "少数派の位置も"
                };
                string explanation = stale ? "データの版が違うため再利用を中止します。新しい明細での計算が必要です。" :
                    r.Reads == 0 ? r.Min == r.Max ? "どの明細が元だったとしても件数は同じです。明細を開く必要はありません。"
                        : "最小でも必要な件数に届きます。正確な件数を計算せずに、答えが出ました。" :
                    v.Kind switch {
                        Detail.Total => "旧版の件数だけでは、どの行を除外できるか分かりません。",
                        Detail.Joint => "条件の組合せごとの件数は分かりますが、候補がどこにあるかは記録していません。",
                        Detail.Pages => $"答えが変わり得る {r.Pages:N0} ページを読み直しました。",
                        _ => "各ページで最多の組合せ以外が16行以内なら、位置も保存します。この例では、判定が分かれる行だけを読みました。"
                    };
                object[]? Rows(Invoice[]? rows) => rows?.Select(x => (object)new {
                    x.Yen, x.Days, x.Flag, oldHit = old.Hit(old.Code(x)) != 0,
                    newHit = v.Q.Query.Rule.Hit(v.Q.Query.Code(x)) != 0
                }).ToArray();
                return new {
                    label = name, v.Bytes, explanation, status = stale ? "失効" : r.Reads == 0 ? "決定" : "追加読取",
                    min = stale ? (int?)null : r.Min, max = stale ? (int?)null : r.Max,
                    reads = stale ? (int?)null : r.Reads, answer = stale ? "保留" : v.Q.Display(r.Value),
                    low = stale ? null : Rows(v.Low), high = stale ? null : Rows(v.High)
                };
            }).ToArray();
            scenarios.Add(new { label, description, oldRule = "1万円以上・1日以上超過・フラグありの件数",
                newRule, oldCount = oldCount(id), n = id == "batch" || id == "wide" ? 6 : 1_000_000, plans });
        }
        string json = JsonSerializer.Serialize(new { scenarios }, new JsonSerializerOptions {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });
        var template = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Demo.html"));
        File.WriteAllText(file, template.Replace("/*DATA*/null", json));
    }
}
