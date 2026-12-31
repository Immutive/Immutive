"""Exercise both source consumers using the repository's existing product checks."""
import subprocess


if __name__ == "__main__":
    subprocess.run(["dotnet", "build", "compiler", "-c", "Release", "-warnaserror",
                    "--disable-build-servers", "-m:1", "-p:UseSharedCompilation=false"], check=True)
    subprocess.run(["dotnet", "compiler/bin/Release/net10.0/Compiler.dll"], check=True)
    for project in ("tests/Tests.csproj", "sample/Sample.csproj"):
        subprocess.run(["dotnet", "build", project, "-c", "Release", "-warnaserror",
                        "--disable-build-servers", "-m:1", "-p:UseSharedCompilation=false"], check=True)
        for framework in ("net10.0", "net11.0"):
            subprocess.run(["dotnet", "run", "--project", project, "-c", "Release",
                            "-f", framework, "--no-build"], check=True)
