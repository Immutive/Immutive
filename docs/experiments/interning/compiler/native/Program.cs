using Demo;
using Interning;

var context = InterningContext.CreateStrong();
var tag = Tag.CreateInterned(context, " red ", 1);
var source = Theme.Create("blue", 2);
var layout = Layout.Create(context, source, 3);
if (!ReferenceEquals(context.Intern(Tag.Create("red", 1)), tag) ||
    !ReferenceEquals(context.Intern(Stamp.Create(4)), Stamp.CreateInterned(context, 4)) ||
    !ReferenceEquals(layout.Theme, Theme.Create(context, "blue", 2)) ||
    !ReferenceEquals(layout, layout.With(context, width: 4).With(context, width: 3)) ||
    !ReferenceEquals(source, source.With(rank: 3).With(rank: 2)))
    throw new InvalidOperationException();
Console.WriteLine("PASS generated factory, private ctor, typed context and With");
