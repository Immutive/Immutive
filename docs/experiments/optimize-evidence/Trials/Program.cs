using FactorySimulator;
using System.Globalization;

CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
Console.WriteLine($"BUILD {Plan.Found} {Plan.Diagnostics}");
if (args.Contains("--expect-raw"))
{
    var t=new Trial(Factory.Sample(),Mode.Auto);
    t.Set(new("",0,"Price"),"45");
    if (Plan.Found!=Facts.None || t.Hits!=0 || t.View.Preview.UnitCost!=0.1125m) throw new Exception("Unsafe withdrawal");
    Console.WriteLine("PASS unreviewed source => original");
    return;
}
if (Plan.Found!=Facts.All) throw new Exception("Unexpected evidence");
Cell price=new("",0,"Price"), speed=new("Rates",1,"Speed"), unused=new("Rates",3,"Speed"),
     end=new("Shifts",1,"End"), start=new("Shifts",1,"Start");
var sample=Factory.Sample();
var extended=sample with {
    Products=sample.Products.Add(new(2,"B","Orange")),
    Rates=sample.Rates.Add(new(3,1,"B",65m)) };
(Cell,string)[] mixed=[(price,"31"),(price,"32"),(price,"33"),(speed,"120"),
                       (price,"34"),(price,"35"),(price,"30"),(speed,"100")];
(Cell,string)[] varied=[(price,"40"),(unused,"80"),(end,"1080"),(speed,"120"),
                        (price,"30"),(unused,"65"),(end,"1020"),(speed,"100")];
if (args.Contains("--retained"))
{
    var large=Bench.Large(4096);
    foreach (var mode in new[]{Mode.Plain,Mode.Auto,Mode.Copy,Mode.HandCopy,Mode.Share,Mode.HandShare})
    {
        var t=new Trial(large,mode);
        t.Set(speed,"120");
        for (int i=0;i<80;i++) t.Set(price,i%2==0?"40":"30");
        t.View.CountStorage(mode);
    }
    return;
}
if (args.FirstOrDefault()=="--edit")
{
    Trial[] trials=[new(extended,Mode.Plain), new(extended,Mode.Exact),
        new(extended,Mode.Auto), new(extended,Mode.Hand)];
    foreach (string command in args.Skip(1))
    {
        int before=trials[1].Compared;
        foreach (var t in trials)
        {
            if (command=="undo") t.Other(e=>e.Undo());
            else if (command=="redo") t.Other(e=>e.Redo());
            else if (command.Split('=',2) is [var name,var text])
                t.Set(name switch { "price"=>price, "speed"=>speed, "other"=>unused, "start"=>start,
                    "end"=>end, _=>throw new ArgumentException("price/speed/other/start/end=value or undo/redo") },text);
            else throw new ArgumentException("price/speed/other/start/end=value or undo/redo");
            CheckCases.Equal(trials[0].View,t.View);
        }
        var a=trials[2];
        var p=a.View.Preview;
        Console.WriteLine($"{command,-14} held={a.View.Held,-5} output={p.Output} cost={p.UnitCost:0.######} " +
            $"plan={a.Last} exact-pairs={trials[1].Compared-before} auto-pairs={a.Compared}");
    }
    return;
}
CheckCases.Run(sample,extended);
foreach (var (label,draft,edits) in new[]{("mixed",sample,mixed),("varied",extended,varied)})
{
    foreach (var mode in Enum.GetValues<Mode>())
    {
        var t=new Trial(draft,mode);
        int lost=0;
        for (int i=0;i<32;i++)
        {
            var (key,value)=edits[i%edits.Length];
            var previous=t.View.Valid;
            t.Set(key,value);
            if (key==price && previous.Rates!=t.View.Valid.Rates) lost++;
        }
        Console.WriteLine($"WORK,{label},{mode},{t.Hits},{t.Compared},{t.SkippedChecks},{t.Shares},{t.Lookups},{t.Reslices},{lost}");
        if (label=="mixed" && (mode==Mode.Identity && t.Hits!=12 ||
            mode==Mode.Exact && t.Hits!=24 || mode==Mode.Auto && (t.Hits!=24 || t.Compared!=0)))
            throw new Exception("Mixed sequence changed");
    }
}
for (int k=0;k<32;k++)
{
    var t=new Trial(extended,Mode.Auto,(Facts)k);
    var raw=new Trial(extended,Mode.Plain);
    for (int i=0;i<32;i++)
    {
        var (key,value)=varied[i%varied.Length];
        t.Set(key,value);
        raw.Set(key,value);
        CheckCases.Equal(raw.View,t.View);
    }
    int want=(k&3)!=3 ? 0 : (k&4)==0 ? 8 : k==31 ? 24 : 16;
    if (t.Hits!=want) throw new Exception($"scope {k}: {t.Hits} vs {want}");
    Console.WriteLine($"SCOPE,{k},{t.Hits},{t.Compared},{t.SkippedChecks},{t.Reslices}");
}
Console.WriteLine("PASS factory all 32 evidence subsets");
if (args.Contains("--check")) return;
Bench.Run("mixed",sample,mixed,512);
Bench.Run("varied",extended,varied,512);
Bench.Run("shift",sample,[(end,"1080"),(end,"1020")],512);
Bench.Run("unused",extended,[(unused,"85"),(unused,"65")],512);
Bench.Run("active",sample,[(speed,"120"),(speed,"100")],512);
foreach (int size in new[]{2,256,4096})
{
    var d=Bench.Large(size);
    Bench.Run($"dirty-{size}",d,[(price,"40"),(price,"30")],size==2 ? 512 : size==256 ? 128 : 16,seed:true);
}
