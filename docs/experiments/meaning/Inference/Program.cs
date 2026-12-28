using static Studio;

var show = new Show(Opening: 3, Talk: 3, Song: 3, Remote: false, Delay: 0, Limit: 10);
var before = Capture(show);
var approved = before.Approve(Node.Sound | Node.Picture);
var edit = show with { Opening = 2, Talk = 4 };
var next = before.Update(edit);
Console.WriteLine($"OP → Talk: ran {next.Ran}, changed {next.Changed}, recheck {approved.Pending(next)}");
Console.WriteLine($"Sound {before.Sound} → {next.Sound}, picture {before.Picture} → {next.Picture}");
var hidden = before.Update(show with { Delay = 5 });
Console.WriteLine($"Delay +5s (local): static {before.UpdateStatic(show with { Delay = 5 }).Ran}, actual {hidden.Ran}");
var on = before.Update(show with { Remote = true });
var late = on.Update(show with { Remote = true, Delay = 5 });
Console.WriteLine($"Remote on: {on.Monitor}s, reads {on.Reads(Node.Monitor)}. Then delay +5s: {late.Monitor}s");
var groups = before.Split(edit with { Delay = 5 }, Node.Sound)!;
Console.WriteLine($"Keep sound in every order: [{string.Join("] [", groups)}]");
Check.Run();
if (args is ["--export" or "--embed", var path]) Export.Write(path, args[0] == "--embed");
