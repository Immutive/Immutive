"""Build a throwaway instrumented copy. Do not change the app or its project."""
from pathlib import Path
from shutil import copy2, copytree

here = Path(__file__).resolve().parent
root = here.parents[2]
app = root / "examples/FactorySimulator"
work = here / "obj"
browser = work / "Browser"
browser.mkdir(parents=True, exist_ok=True)


def change(path, old, new):
    text = path.read_text()
    if text.count(old) != 1:
        raise ValueError(f"{path}: expected one {old!r}")
    path.write_text(text.replace(old, new))


for file in (app / "Browser").glob("*.*"):
    if file.is_file():
        copy2(file, browser)
copytree(app / "Browser/wwwroot", browser / "wwwroot", dirs_exist_ok=True)
for file in ("Model", "Calculation", "Documents", "Editor", "Pending", "GridEdit"):
    copy2(app / (file + ".cs"), work)
for file in ("Probe", "Workload"):
    copy2(here / (file + ".cs"), browser)
probe = browser / "Probe.cs"
probe.write_text(probe.read_text().replace("Trial.", "Factory."))
proj = browser / "FactorySimulator.Browser.csproj"
proj.write_text(proj.read_text().replace("../../../", "../../../../../")
                .replace("../../app.", "../../../../../examples/app."))
page = browser / "Workspace.razor"
change(page, '<div class="factory-editor"', '<div class="factory-editor" data-cost="@Probe.Cost" data-revision="@edit.Revision"')
view = browser / "Workspace.razor.cs"
change(view, 'protected override void OnInitialized() =>', '''protected override void OnInitialized()
    {
        var args = System.Web.HttpUtility.ParseQueryString(new Uri(Navigation.Uri).Query);
        if (args["machines"] is string n)
        {
            var input = Workload.Create(int.Parse(n), int.Parse(args["products"]!));
            var begin = Probe.Start();
            edit = new Editor(input);
            Probe.Initial = Probe.Elapsed(begin);
        }
''')
change(view, '["lang"] == "ja";', '["lang"] == "ja";\n    }')
change(view, 'edit.Set(c, e.Value?.ToString() ?? "");', '''Probe.Reset();
        var begin = Probe.Start();
        edit.Set(c, e.Value?.ToString() ?? "");
        Probe.Edit = Probe.Elapsed(begin);''')
change(work / "Editor.cs", "Factory.Validate(Working)", "Probe.Validate(Working)")
change(work / "Editor.cs", "Factory.Calculate(Valid)", "Probe.Calculate(Valid)")
change(work / "Calculation.cs", "Build(valid)", "Probe.Build(valid)")

# A/B/B/A with the same two edits. Keep the second validation inside Build.
change(view, 'Probe.Reset();', 'Probe.Indexed = edit.Revision % 4 is 1 or 2;\n        Probe.Reset();')
model = work / "Model.cs"
change(model, 'FactoryMachine Machine(MachineRow machine) =>', '''var rates = Probe.Indexed ? draft.Rates.ToLookup(r => r.MachineId) : null;
        FactoryMachine Machine(MachineRow machine) =>''')
change(model, 'draft.Rates.Where(rate => rate.MachineId == machine.Id)',
       '(rates is null ? draft.Rates.Where(rate => rate.MachineId == machine.Id) : rates[machine.Id])')
change(model, 'var machines = draft.Machines.ToDictionary(row => row.Id);',
       '''var machines = draft.Machines.ToDictionary(row => row.Id);
        var rates = Probe.Indexed ? draft.Rates.ToLookup(r => r.MachineId) : null;''')
change(model, '!draft.Rates.Any(rate => rate.MachineId == row.Id && rate.Product == line.Product)',
       '''!(rates is null ? draft.Rates.Any(rate => rate.MachineId == row.Id && rate.Product == line.Product)
                : rates[row.Id].Any(rate => rate.Product == line.Product))''')

checks = work / "Index"
checks.mkdir(exist_ok=True)
copy2(app / "Checks.cs", work)
copy2(app / "Checks/GridChecks.cs", checks)
copy2(probe, checks)
copy2(here / "Index.cs", checks)
copy2(here / "Workload.cs", checks)
project = (app / "Checks/FactorySimulator.Checks.csproj").read_text()
(checks / "Index.csproj").write_text(project.replace("../../../", "../../../../../"))

# Isolate the sealed-source #444 path from the indexed model above.
# Use a fresh session on page load, with the same visible operations in all arms.
auto = work / "Auto"
auto.mkdir(exist_ok=True)
for file in browser.glob("*.*"):
    if file.is_file():
        copy2(file, auto)
copytree(browser / "wwwroot", auto / "wwwroot", dirs_exist_ok=True)
copy2(here / "Probe.cs", auto)
proj = auto / proj.name
text = proj.read_text()
text = text.replace('../Model.cs;../Documents.cs;../Calculation.cs;../Editor.cs;../Pending.cs;../GridEdit.cs',
                    ';'.join(f"$(Ex)/{name}.cs" for name in ("Model", "Documents", "Calculation", "Editor", "Pending", "GridEdit")))
proj.write_text(text)
change(proj, "</PropertyGroup>", """  <Ex>../../../../../examples/FactorySimulator</Ex>
    <InterceptorsNamespaces>$(InterceptorsNamespaces);FactorySimulator</InterceptorsNamespaces>
  </PropertyGroup>""")
change(proj, "</ItemGroup>", """  <Compile Include="../Trials/Trial.cs;../Trials/Controls.cs;../Trials/Plan.cs;../Trials/Copy.cs" />
    <AdditionalFiles Include="$(Ex)/Model.cs;$(Ex)/Calculation.cs;$(Ex)/Editor.cs" />
    <ProjectReference Include="../Compiler/Compiler.csproj;../../../../../products/Purity/src/Immutive.Purity/Immutive.Purity.csproj"
                      OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
  </ItemGroup>""")
view = auto / "Workspace.razor.cs"
change(view, "private Editor edit", "private Trial? trial;\n    private Editor edit")
change(view, "edit = new Editor(input);", """if (Plan.Found != Facts.All) throw new InvalidOperationException(Plan.Diagnostics);
            trial = new Trial(input, args["mode"] switch {
                "derived" => Mode.Auto, "hand" => Mode.Hand, _ => Mode.Plain
            });
            edit = trial.View;""")
change(view, "Probe.Indexed = edit.Revision % 4 is 1 or 2;", "int hits = trial!.Hits;")
change(view, 'edit.Set(c, e.Value?.ToString() ?? "");', '''trial.Set(c, e.Value?.ToString() ?? "");
        Probe.Indexed = trial.Hits != hits;''')
