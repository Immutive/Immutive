"""Early feedback, same calendar source, separate test assembly; not a serialization test."""
from integrate import *
import integrate
integrate.src=Path('early/src')
integrate.src.mkdir(exist_ok=True,parents=True)
(integrate.src/'Impl/Calendar').mkdir(exist_ok=True,parents=True)
for key in sys.argv[1:]:
    apply(key)
    path=Path('early')/key
    path.mkdir(parents=True)
    flags=';'.join('S'+str(n) for n in range(1,int(key[1])+1))
    (path/'Quick.csproj').write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup>
<TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><ImplicitUsings>enable</ImplicitUsings>
<Nullable>enable</Nullable><NoWarn>CS0436;CS8002</NoWarn><NuGetAudit>false</NuGetAudit>
<AssemblyName>Quartz.Tests.Unit</AssemblyName><SignAssembly>true</SignAssembly>
<AssemblyOriginatorKeyFile>../../up/quartz.net.snk</AssemblyOriginatorKeyFile>
<UseSharedCompilation>false</UseSharedCompilation><DefineConstants>{flags}</DefineConstants></PropertyGroup>
<ItemGroup><Compile Include="../src/**/*.cs"/>
<Reference Include="Quartz"><HintPath>../../selected/bin/Release/net10.0/Quartz.dll</HintPath></Reference>
<PackageReference Condition="'{key[0]}'=='C'" Include="Immutive.ValueCollections" Version="1.1.1" /></ItemGroup></Project>""")
    shutil.copy(lab/'Checks.cs',path)
    (path/'Program.cs').write_text('return Checks.Run();')
    run(['dotnet','build',str(path),'-c','Release','-m:1','--source',str(Path('feed').resolve())],path/'build.log')
    with (path/'checks.txt').open('w') as out:
        p=sp.run(['dotnet',str(path/'bin/Release/net10.0/Quartz.Tests.Unit.dll')],stdout=out,stderr=sp.STDOUT)
    lines=(path/'checks.txt').read_text().splitlines()
    print(key,sum(x.startswith('PASS ') for x in lines),p.returncode,[x for x in lines if not x.startswith('PASS ')][:3],flush=True)
